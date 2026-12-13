using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public enum TaxiPayoutReadError { None, InvalidRequest, NotAuthorized, IncompleteBankSnapshot }
public sealed record TaxiPayoutBankRequest(Guid OrganizationId, Guid ActorId,
    DateOnly Earliest, DateOnly Latest, IReadOnlyList<decimal> Amounts);

// Imported bank facts. Description is not independently verified as a payment
// reference; the caller must supply the independently established expectation.
// No matching or reservation in the storage adapter.
public sealed record TaxiPayoutBankRow(Guid OrganizationId, Guid TransactionId, Guid BankAccountId,
    decimal Amount, DateOnly BookingDate, string Description, bool Available, bool BusinessAccount,
    string? LedgerAccount);
public sealed record TaxiPayoutBankResult(TaxiPayoutReadError Error, IReadOnlyList<TaxiPayoutBankRow>? Rows = null);

public interface ITaxiPayoutBankSource
{
    Task<TaxiPayoutBankResult> ReadAsync(TaxiPayoutBankRequest request, CancellationToken ct);
}

public sealed record TaxiPayoutMatchRequest(Guid OrganizationId, Guid ActorId,
    IReadOnlyList<TaxiSettlementCandidate> Candidates);
public sealed record TaxiPayoutMatchResult(TaxiPayoutReadError Error,
    IReadOnlyList<TaxiSettlementMatch>? Matches = null, IReadOnlyList<TaxiBankCredit>? Credits = null);

// Internal read use case. Candidates must be constructed by a trusted
// settlement evidence adapter, never deserialized from a browser request.
// The caller supplies all competing expectations for the bounded search.
// No write or authorization to post follows from the result.
public sealed class FindTaxiPayouts(ITaxiPayoutBankSource source)
{
    public const int MaxCandidates = 100;
    public const int MaxRows = 2000;
    public const int MaxWindowDays = 92;

    public async Task<TaxiPayoutMatchResult> ExecuteAsync(TaxiPayoutMatchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.Candidates is not { Count: > 0 and <= MaxCandidates } ||
            request.Candidates.Any(c => c is null || c.Report is null || c.Expectation is null ||
                c.Report.Origin.OrganizationId != request.OrganizationId ||
                c.Expectation.Origin != c.Report.Origin || !c.Expectation.EvidenceVerified ||
                c.Expectation.SettlementId == Guid.Empty || c.Expectation.Amount <= 0m ||
                !Taxora.Api.Accounting.ExpensePostingPolicy.IsValidMoney(c.Expectation.Amount) ||
                c.Expectation.Earliest == default || c.Expectation.Latest < c.Expectation.Earliest ||
                c.Expectation.Latest.DayNumber - c.Expectation.Earliest.DayNumber > 31 ||
                string.IsNullOrWhiteSpace(c.Expectation.Reference) || c.Expectation.Reference.Length > 500) ||
            request.Candidates.Select(c => c.Expectation.SettlementId).Distinct().Count() != request.Candidates.Count)
            return new(TaxiPayoutReadError.InvalidRequest);
        var earliest = request.Candidates.Min(c => c.Expectation.Earliest);
        var latest = request.Candidates.Max(c => c.Expectation.Latest);
        if (latest.DayNumber - earliest.DayNumber > MaxWindowDays)
            return new(TaxiPayoutReadError.InvalidRequest);
        var amounts = request.Candidates.Select(c => c.Expectation.Amount).Distinct().ToArray();
        var result = await source.ReadAsync(new(request.OrganizationId, request.ActorId, earliest, latest, amounts), ct);
        if (result.Error != TaxiPayoutReadError.None) return new(result.Error);
        if (result.Rows is null || result.Rows.Count > MaxRows ||
            result.Rows.Any(row => row is null || row.OrganizationId != request.OrganizationId ||
                row.TransactionId == Guid.Empty || row.BankAccountId == Guid.Empty ||
                !amounts.Contains(row.Amount) || row.BookingDate < earliest || row.BookingDate > latest) ||
            result.Rows.Select(row => row.TransactionId).Distinct().Count() != result.Rows.Count)
            return new(TaxiPayoutReadError.IncompleteBankSnapshot);

        // Only an exact, case-sensitive entire bank description equal to a
        // separately verified expected reference is eligible. No substring,
        // provider-name, amount-only, date-only or AI-based reference inference.
        var references = request.Candidates.Select(c => c.Expectation.Reference).ToHashSet(StringComparer.Ordinal);
        var credits = result.Rows.Select(row => new TaxiBankCredit(row.OrganizationId, row.TransactionId,
            row.BankAccountId, row.Amount, row.BookingDate,
            references.Contains(row.Description) ? row.Description : null,
            row.Available && TaxiIncomeSettlementPolicy.IsBankLedgerAccount(row.LedgerAccount),
            row.BusinessAccount, row.LedgerAccount)).ToArray();
        return new(TaxiPayoutReadError.None, TaxiPayoutBatchMatching.Find(request.Candidates, credits),
            Array.AsReadOnly(credits));
    }
}
