using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

public enum CashVatSummaryError { None, InvalidEvidence, DuplicateRecognition, UnsupportedTreatment }
// Explicit VAT recognition components, not raw invoices, payout or gross costs.
public sealed record CashVatComponent(Guid OrganizationId, Guid RecognitionId, Guid DocumentId,
    Guid DocumentRevision, DateOnly RecognitionDate, decimal InputVat, decimal OutputVat,
    bool ConfirmedOrdinaryDomestic, bool AlreadyIncludedInEarlierReturn);
public sealed record CashVatSummary(decimal InputVat, decimal OutputVat)
{
    public decimal NetVat => OutputVat - InputVat;
}
public sealed record CashVatSummaryResult(CashVatSummaryError Error, CashVatSummary? Summary = null);

public static class CashVatSummaryPolicy
{
    // Scope limited to confirmed ordinary full recognition components, including
    // year-end components. Caller supplies complete authorized recognition history
    // for the selected return interval and the actual registered VAT method.
    public static CashVatSummaryResult Calculate(Guid organizationId, DateOnly start, DateOnly end,
        bool confirmedCashVatMethod, IReadOnlyCollection<CashVatComponent> components)
    {
        ArgumentNullException.ThrowIfNull(components);
        if (organizationId == Guid.Empty || start == default || end < start)
            return new(CashVatSummaryError.InvalidEvidence);
        if (!confirmedCashVatMethod) return new(CashVatSummaryError.UnsupportedTreatment);
        var seen = new HashSet<Guid>();
        var documents = new HashSet<Guid>();
        decimal input = 0m, output = 0m;
        foreach (var c in components)
        {
            if (c is null || c.OrganizationId != organizationId || c.RecognitionId == Guid.Empty ||
                c.DocumentId == Guid.Empty || c.DocumentRevision == Guid.Empty ||
                c.RecognitionDate < start || c.RecognitionDate > end ||
                !Valid(c.InputVat) || !Valid(c.OutputVat) || (c.InputVat > 0m && c.OutputVat > 0m))
                return new(CashVatSummaryError.InvalidEvidence);
            if (!c.ConfirmedOrdinaryDomestic) return new(CashVatSummaryError.UnsupportedTreatment);
            if (!seen.Add(c.RecognitionId) || !documents.Add(c.DocumentId) || c.AlreadyIncludedInEarlierReturn)
                return new(CashVatSummaryError.DuplicateRecognition);
            input += c.InputVat;
            output += c.OutputVat;
        }
        return new(CashVatSummaryError.None, new(input, output));
    }
    private static bool Valid(decimal v) => v >= 0m && v <= SekAmount.Maximum && decimal.Round(v,2)==v;
}
