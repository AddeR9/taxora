using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

public enum YearEndError { None, InvalidEvidence, UnsupportedTreatment, AlreadyRecognized, PeriodUnavailable }
public sealed record YearEndInvoiceFacts(Guid OrganizationId, Guid DocumentId, Guid DocumentRevision,
    DateOnly InvoiceDate, PaymentDirection Direction, decimal Gross, decimal Vat,
    string NetAccount, bool ConfirmedOrdinaryDomesticInvoice, bool ConfirmedUnpaidAtYearEnd,
    bool ConfirmedNoPriorRecognition);

// Separate year-end proposal type: never pretend an unpaid invoice is a Payment.
// Persistence must reserve (organization, document, revision) across years and
// register a settlement against the recognized balance, not recognize it again.
public sealed record YearEndRecognition(Guid OrganizationId, Guid DocumentId, Guid DocumentRevision,
    DateOnly AccountingDate, PaymentDirection Direction, decimal Gross, decimal Vat,
    IReadOnlyList<PostingLine> Lines);
public sealed record YearEndResult(YearEndError Error, YearEndRecognition? Proposal = null);
public sealed record YearEndSettlementResult(YearEndError Error, IReadOnlyList<PostingLine>? Lines = null);

public static class CashYearEndPolicy
{
    // Bounded first path: wholly unpaid ordinary domestic invoices only.
    // VAT amount is explicitly approved (deductible input VAT for outgoing).
    public static YearEndResult Propose(FiscalPeriod period, Guid expectedRevision, DateOnly today,
        YearEndInvoiceFacts facts)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(facts);
        if (period.Month != 12 || period.IsLocked || period.Revision != expectedRevision ||
            today < period.End || period.OrganizationId != facts.OrganizationId)
            return new(YearEndError.PeriodUnavailable);
        if (facts.DocumentId == Guid.Empty || facts.DocumentRevision == Guid.Empty ||
            facts.InvoiceDate == default || !period.FiscalYear.Contains(facts.InvoiceDate) ||
            !Enum.IsDefined(facts.Direction) || !Valid(facts.Gross, facts.Vat))
            return new(YearEndError.InvalidEvidence);
        if (!facts.ConfirmedNoPriorRecognition) return new(YearEndError.AlreadyRecognized);
        if (!facts.ConfirmedOrdinaryDomesticInvoice || !facts.ConfirmedUnpaidAtYearEnd)
            return new(YearEndError.UnsupportedTreatment);
        var outgoing = facts.Direction == PaymentDirection.Outgoing;
        if (outgoing ? !Taxora.Api.Accounting.ExpensePostingPolicy.IsExpenseAccount(facts.NetAccount)
            : facts.NetAccount != "3043" || facts.Vat != decimal.Round(facts.Gross * 6m / 106m, 2, MidpointRounding.AwayFromZero))
            return new(YearEndError.UnsupportedTreatment);
        var lines = new List<PostingLine>();
        var recognitionSide = outgoing ? PostingSide.Debit : PostingSide.Credit;
        lines.Add(Line(facts.NetAccount, recognitionSide, facts.Gross - facts.Vat));
        if (facts.Vat > 0m) lines.Add(Line(outgoing ? "2641" : "2631", recognitionSide, facts.Vat));
        lines.Add(Line(outgoing ? "2440" : "1510", outgoing ? PostingSide.Credit : PostingSide.Debit, facts.Gross));
        return new(YearEndError.None, new(facts.OrganizationId, facts.DocumentId, facts.DocumentRevision,
            period.End, facts.Direction, facts.Gross, facts.Vat, lines.AsReadOnly()));
    }

    // Only an already recognized full year-end balance may use these lines.
    // Caller must verify persisted recognition and unique, unconsumed balance.
    public static YearEndSettlementResult Settle(YearEndRecognition recognized, AccountingEvent payment,
        string paymentAccount, bool confirmedOpenBalance)
    {
        ArgumentNullException.ThrowIfNull(recognized);
        ArgumentNullException.ThrowIfNull(payment);
        if (!confirmedOpenBalance) return new(YearEndError.AlreadyRecognized);
        if (!Valid(recognized.Gross, recognized.Vat) || recognized.AccountingDate.Month != 12 ||
            recognized.AccountingDate.Day != 31 || payment.OccurredOn <= recognized.AccountingDate ||
            payment.OrganizationId != recognized.OrganizationId || payment.DocumentId != recognized.DocumentId ||
            payment.DocumentRevision != recognized.DocumentRevision || payment.Direction != recognized.Direction ||
            payment.Amount.Value != recognized.Gross)
            return new(YearEndError.InvalidEvidence);
        if (paymentAccount is not ("1930" or "1910" or "2018") ||
            (payment.Direction == PaymentDirection.Incoming && paymentAccount == "2018"))
            return new(YearEndError.UnsupportedTreatment);
        var outgoing = payment.Direction == PaymentDirection.Outgoing;
        return new(YearEndError.None, Array.AsReadOnly(new[] {
            Line(outgoing ? "2440" : paymentAccount, PostingSide.Debit, recognized.Gross),
            Line(outgoing ? paymentAccount : "1510", PostingSide.Credit, recognized.Gross)
        }));
    }

    private static bool Valid(decimal gross, decimal vat) =>
        gross > 0m && gross <= SekAmount.Maximum && decimal.Round(gross, 2) == gross &&
        vat >= 0m && vat < gross && decimal.Round(vat, 2) == vat;
    private static PostingLine Line(string account, PostingSide side, decimal amount) =>
        new(account, side, new SekAmount(amount));
}
