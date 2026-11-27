namespace Taxora.Api.Accounting.Ledger;

// Phase 1: a deterministic, unposted voucher draft. No AI, agency approval, persistence,
// tax determination or permission checks happen here. Callers must verify the inputs.
public sealed record ConfirmedReceipt(
    Guid OrganizationId, Guid DocumentId, Guid DocumentRevision,
    DateOnly DocumentDate, DateOnly PaidOn, int FiscalYear,
    string Currency, string Category, decimal Gross, decimal DeductibleVat,
    bool PaidFromBusinessBank, bool OriginalAndVatConfirmed);

public sealed record LedgerLine(string Account, decimal Debit, decimal Credit);

public sealed class ReceiptVoucherDraft
{
    internal ReceiptVoucherDraft(ConfirmedReceipt receipt, LedgerLine[] lines)
    {
        OrganizationId = receipt.OrganizationId;
        DocumentId = receipt.DocumentId;
        DocumentRevision = receipt.DocumentRevision;
        DocumentDate = receipt.DocumentDate;
        PostingDate = receipt.PaidOn;
        FiscalYear = receipt.FiscalYear;
        Lines = Array.AsReadOnly((LedgerLine[])lines.Clone());
    }

    public Guid OrganizationId { get; }
    public Guid DocumentId { get; }
    public Guid DocumentRevision { get; }
    public DateOnly DocumentDate { get; }
    public DateOnly PostingDate { get; }
    public int FiscalYear { get; }
    public string RuleVersion => "receipt-bank-draft-v1";
    public IReadOnlyList<LedgerLine> Lines { get; }
}

public sealed record ReceiptDraftResult(ReceiptVoucherDraft? Draft, string? ErrorCode)
{
    public bool Succeeded => Draft is not null;
}

public static class ReceiptDraftFactory
{
    private const decimal MaximumAmount = 9999999999999999m;

    public static ReceiptDraftResult Create(ConfirmedReceipt input)
    {
        ArgumentNullException.ThrowIfNull(input);
        static ReceiptDraftResult Reject(string code) => new(null, code);

        if (input.OrganizationId == Guid.Empty || input.DocumentId == Guid.Empty ||
            input.DocumentRevision == Guid.Empty)
            return Reject("missing_source_identity");

        if (!input.OriginalAndVatConfirmed || !input.PaidFromBusinessBank)
            return Reject("confirmation_required");

        // Calendar-year sole proprietor, domestic SEK receipt paid in the same year.
        // Year-end liabilities and other cross-year situations require a separate flow.
        if (input.FiscalYear < 1900 || input.FiscalYear > 9999 ||
            input.PaidOn.Year != input.FiscalYear || input.DocumentDate.Year != input.FiscalYear ||
            input.DocumentDate > input.PaidOn)
            return Reject("unsupported_dates");

        if (!string.Equals(input.Currency, "SEK", StringComparison.Ordinal))
            return Reject("unsupported_currency");

        if (input.Gross <= 0 || input.Gross > MaximumAmount ||
            input.DeductibleVat < 0 || input.DeductibleVat >= input.Gross ||
            decimal.Round(input.Gross, 2) != input.Gross ||
            decimal.Round(input.DeductibleVat, 2) != input.DeductibleVat)
            return Reject("invalid_amounts");

        // Initial narrow mapping reuses existing Taxora BAS example categories.
        // Only confirmed domestic ordinary business expenses; no vehicle purchase,
        // lease, reverse charge, private use, cash, credit notes or unpaid invoices.
        var expenseAccount = input.Category switch
        {
            "fuel" => "5611",
            "vehicle_repair" => "5613",
            "vehicle_insurance" when input.DeductibleVat == 0 => "5612",
            "congestion_tax" when input.DeductibleVat == 0 => "5616",
            _ => null
        };
        if (expenseAccount is null)
            return Reject("unsupported_category");

        var lines = new List<LedgerLine>
        {
            new(expenseAccount, input.Gross - input.DeductibleVat, 0)
        };
        if (input.DeductibleVat > 0)
            lines.Add(new("2641", input.DeductibleVat, 0));
        lines.Add(new("1930", 0, input.Gross));

        if (lines.Any(l => (l.Debit > 0) == (l.Credit > 0)) ||
            lines.Sum(l => l.Debit) != lines.Sum(l => l.Credit))
            return Reject("unbalanced_draft");

        return new(new ReceiptVoucherDraft(input, lines.ToArray()), null);
    }
}
