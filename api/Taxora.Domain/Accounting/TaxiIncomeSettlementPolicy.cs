using Taxora.Api.Accounting;
using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

public enum TaxiIncomeEventKind { DirectFare, IntermediaryCollection, DomesticFeeOffset, Payout }
public enum TaxiIncomePreviewState { NeedsEvidence, Conflict, OutsidePilot, PreviewReady }
public sealed record TaxiIncomePeriodEvidence(Guid OrganizationId, Guid FiscalYearId,
    Guid PeriodRevision, int Year, int Month, bool IsOpen);

// Facts must be supplied by a trusted adapter using immutable, event-level
// evidence, not a report total, AI result, client flags or bank description.
// Each event is independent: collection, fee offset and payout can have different dates.
public sealed record TaxiIncomeEventFacts(TaxiIncomeReportOrigin Origin, Guid EventId, Guid EvidenceId,
    TaxiIncomeEventKind Kind, DateOnly OccurredOn, decimal Amount, decimal? Vat,
    string? Account, string? ClearingAccount, bool? CashMethodVerified = null,
    bool? TreatmentVerified = null, bool? NoPriorRecognition = null,
    bool? DistinctEventVerified = null, bool? AccountsVerified = null,
    bool? YearEndTreatmentVerified = null);

public sealed record TaxiIncomePostingPreview(TaxiIncomePreviewState State,
    Guid? EventId = null, DateOnly? AccountingDate = null, Guid? PeriodRevision = null,
    IReadOnlyList<PostingLine>? Lines = null);

// Read-only arithmetic for narrow, verified SEK events. The journal writer
// remains a separate admission boundary; none of these results authorizes posting.
public static class TaxiIncomeSettlementPolicy
{
    public const string RuleVersion = "taxi-income-settlement-v1";

    public static TaxiIncomePostingPreview Preview(TaxiIncomeReport report, TaxiIncomeEventFacts? facts,
        TaxiIncomePeriodEvidence? period)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (facts is null || period is null) return new(TaxiIncomePreviewState.NeedsEvidence);
        if (facts.Origin != report.Origin || facts.EventId == Guid.Empty || facts.EvidenceId == Guid.Empty ||
            period.OrganizationId != report.Origin.OrganizationId || period.FiscalYearId == Guid.Empty ||
            period.PeriodRevision == Guid.Empty || facts.OccurredOn == default ||
            !Enum.IsDefined(facts.Kind) || !Money(facts.Amount) || facts.Amount <= 0m ||
            (facts.Vat is decimal vat && (!Money(vat) || vat >= facts.Amount)))
            return new(TaxiIncomePreviewState.Conflict);
        if (facts.CashMethodVerified == false || facts.TreatmentVerified == false ||
            facts.DistinctEventVerified == false || facts.NoPriorRecognition == false ||
            facts.AccountsVerified == false || !period.IsOpen ||
            period.Year != facts.OccurredOn.Year || period.Month != facts.OccurredOn.Month)
            return new(TaxiIncomePreviewState.OutsidePilot);
        if (facts.CashMethodVerified != true || facts.TreatmentVerified != true ||
            facts.DistinctEventVerified != true || facts.NoPriorRecognition != true ||
            facts.AccountsVerified != true)
            return new(TaxiIncomePreviewState.NeedsEvidence);

        if (facts.OccurredOn.Year != report.Month.Year && facts.YearEndTreatmentVerified != true)
            return new(TaxiIncomePreviewState.OutsidePilot);

        // Only a verified Swedish passenger fare at 6%, and a verified fully
        // deductible domestic 25% fee are modeled here. The reported VAT is
        // never used to certify treatment; rounding is per individual event.
        // Foreign/reverse-charge fees, mixed receipts, tips and year-end
        // adjustments require distinct rules and are intentionally excluded.
        var lines = new List<PostingLine>();
        void Debit(string account, decimal amount) => lines.Add(new(account, PostingSide.Debit, new SekAmount(amount)));
        void Credit(string account, decimal amount) => lines.Add(new(account, PostingSide.Credit, new SekAmount(amount)));
        switch (facts.Kind)
        {
            case TaxiIncomeEventKind.DirectFare:
            case TaxiIncomeEventKind.IntermediaryCollection:
                if (facts.Vat is not decimal outputVat) return new(TaxiIncomePreviewState.NeedsEvidence);
                if (outputVat != decimal.Round(facts.Amount * 6m / 106m, 2, MidpointRounding.AwayFromZero) ||
                    !AccountIn(facts.Account, '3'))
                    return new(TaxiIncomePreviewState.OutsidePilot);
                var debitAccount = facts.ClearingAccount;
                if (facts.Kind == TaxiIncomeEventKind.DirectFare
                    ? !Liquid(debitAccount) : !Clearing(debitAccount))
                    return new(TaxiIncomePreviewState.OutsidePilot);
                Debit(debitAccount!, facts.Amount);
                Credit(facts.Account!, facts.Amount - outputVat);
                if (outputVat > 0m) Credit("2631", outputVat);
                break;
            case TaxiIncomeEventKind.DomesticFeeOffset:
                if (facts.Vat is not decimal inputVat) return new(TaxiIncomePreviewState.NeedsEvidence);
                if (inputVat != decimal.Round(facts.Amount / 5m, 2, MidpointRounding.AwayFromZero) ||
                    !AccountIn(facts.Account, '4', '5', '6', '7') || !Clearing(facts.ClearingAccount))
                    return new(TaxiIncomePreviewState.OutsidePilot);
                Debit(facts.Account!, facts.Amount - inputVat);
                if (inputVat > 0m) Debit("2641", inputVat);
                Credit(facts.ClearingAccount!, facts.Amount);
                break;
            case TaxiIncomeEventKind.Payout:
                if (facts.Vat != 0m || !Liquid(facts.Account) || !Clearing(facts.ClearingAccount))
                    return new(TaxiIncomePreviewState.OutsidePilot);
                Debit(facts.Account!, facts.Amount);
                Credit(facts.ClearingAccount!, facts.Amount);
                break;
            default:
                return new(TaxiIncomePreviewState.OutsidePilot);
        }
        if (lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit))
            return new(TaxiIncomePreviewState.Conflict);
        return new(TaxiIncomePreviewState.PreviewReady, facts.EventId, facts.OccurredOn,
            period.PeriodRevision, lines.AsReadOnly());
    }

    private static bool Money(decimal amount) => ExpensePostingPolicy.IsValidMoney(amount);
    private static bool AccountIn(string? value, params char[] prefix) =>
        value is { Length: 4 } && prefix.Contains(value[0]) && value.All(c => c is >= '0' and <= '9');
    private static bool Liquid(string? account) => account == "1910" || IsBankLedgerAccount(account);
    public static bool IsBankLedgerAccount(string? account) => account is {Length:4} &&
        account.StartsWith("193", StringComparison.Ordinal) && account[3] is >= '0' and <= '9';
    private static bool Clearing(string? account) => AccountIn(account, '1') &&
        account!.StartsWith("15", StringComparison.Ordinal);
}

public enum TaxiPayoutMatchState { NeedsEvidence, NoMatch, Ambiguous, Suggested, Conflict }

// Exact expected payout comes from an independent verified settlement, not
// gross fare minus reported platform fee. Reference provenance is adapter-owned.
public sealed record TaxiPayoutExpectation(TaxiIncomeReportOrigin Origin, Guid SettlementId,
    decimal Amount, DateOnly Earliest, DateOnly Latest, string Reference, bool EvidenceVerified);
public sealed record TaxiBankCredit(Guid OrganizationId, Guid TransactionId, Guid BankAccountId,
    decimal Amount, DateOnly BookingDate, string? VerifiedReference, bool Available, bool BusinessAccount,
    string? LedgerAccount = null);
public sealed record TaxiPayoutMatch(TaxiPayoutMatchState State, Guid? TransactionId = null);

public static class TaxiPayoutMatching
{
    public static TaxiPayoutMatch Find(TaxiIncomeReport report, TaxiPayoutExpectation? expected,
        IReadOnlyList<TaxiBankCredit> credits)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(credits);
        if (expected is null || !expected.EvidenceVerified) return new(TaxiPayoutMatchState.NeedsEvidence);
        if (expected.Origin != report.Origin || expected.SettlementId == Guid.Empty ||
            expected.Amount <= 0m || !ExpensePostingPolicy.IsValidMoney(expected.Amount) ||
            expected.Earliest == default || expected.Latest < expected.Earliest ||
            expected.Latest.DayNumber - expected.Earliest.DayNumber > 31 ||
            string.IsNullOrWhiteSpace(expected.Reference))
            return new(TaxiPayoutMatchState.Conflict);
        var candidates = credits.Where(c => c.OrganizationId == report.Origin.OrganizationId &&
            c.TransactionId != Guid.Empty && c.BankAccountId != Guid.Empty && c.BusinessAccount &&
            c.Amount == expected.Amount && c.BookingDate >= expected.Earliest &&
            c.BookingDate <= expected.Latest &&
            string.Equals(c.VerifiedReference, expected.Reference, StringComparison.Ordinal)).ToArray();
        // Consumed or duplicate candidates still block the suggestion: do not
        // pick a remaining row by removing inconvenient competing evidence.
        if (candidates.Length > 1) return new(TaxiPayoutMatchState.Ambiguous);
        if (candidates.Length == 0) return new(TaxiPayoutMatchState.NoMatch);
        return candidates[0].Available ? new(TaxiPayoutMatchState.Suggested, candidates[0].TransactionId)
            : new(TaxiPayoutMatchState.Conflict);
    }
}
