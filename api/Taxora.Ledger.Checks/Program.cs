using Taxora.Api.Accounting.Ledger;

var receipt = new ConfirmedReceipt(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
    new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 5), 2027, "SEK", "fuel",
    500m, 100m, true, true);

void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
}

void Reject(ConfirmedReceipt input, string error)
{
    var result = ReceiptDraftFactory.Create(input);
    Check(!result.Succeeded && result.Draft is null && result.ErrorCode == error, error);
}

var draft = ReceiptDraftFactory.Create(receipt).Draft ?? throw new Exception("Expected draft");
Check(draft.OrganizationId == receipt.OrganizationId && draft.DocumentId == receipt.DocumentId &&
      draft.DocumentRevision == receipt.DocumentRevision, "Source identity");
Check(draft.PostingDate == receipt.PaidOn && draft.DocumentDate == receipt.DocumentDate, "Payment date");
Check(draft.FiscalYear == 2027 && draft.RuleVersion == "receipt-bank-draft-v1", "Rule version");
Check(draft.Lines.SequenceEqual(new LedgerLine[] { new("5611", 400m, 0), new("2641", 100m, 0), new("1930", 0, 500m) }), "Fuel entries");
Check(draft.Lines.Sum(l => l.Debit) == draft.Lines.Sum(l => l.Credit), "Balanced");
try
{
    ((IList<LedgerLine>)draft.Lines)[0] = new("5611", 1m, 0);
    throw new Exception("Draft lines must not be mutable");
}
catch (NotSupportedException) { }

var insurance = ReceiptDraftFactory.Create(receipt with { Category = "vehicle_insurance", Gross = 800m, DeductibleVat = 0 }).Draft;
Check(insurance is not null && insurance.Lines.SequenceEqual(new LedgerLine[] { new("5612", 800m, 0), new("1930", 0, 800m) }), "Zero VAT");
var partialVat = ReceiptDraftFactory.Create(receipt with { DeductibleVat = 40m }).Draft;
Check(partialVat is not null && partialVat.Lines[0].Debit == 460m, "Explicit deductible portion");
Reject(receipt with { OrganizationId = Guid.Empty }, "missing_source_identity");
Reject(receipt with { DocumentId = Guid.Empty }, "missing_source_identity");
Reject(receipt with { DocumentRevision = Guid.Empty }, "missing_source_identity");
Reject(receipt with { PaidFromBusinessBank = false }, "confirmation_required");
Reject(receipt with { OriginalAndVatConfirmed = false }, "confirmation_required");
Reject(receipt with { FiscalYear = 2026 }, "unsupported_dates");
Reject(receipt with { DocumentDate = new DateOnly(2026, 12, 31) }, "unsupported_dates");
Reject(receipt with { PaidOn = new DateOnly(2027, 1, 3) }, "unsupported_dates");
Reject(receipt with { Currency = "EUR" }, "unsupported_currency");
Reject(receipt with { Gross = 0m }, "invalid_amounts");
Reject(receipt with { Gross = 10000000000000000m }, "invalid_amounts");
Reject(receipt with { Gross = -500m }, "invalid_amounts");
Reject(receipt with { DeductibleVat = -1m }, "invalid_amounts");
Reject(receipt with { DeductibleVat = 500m }, "invalid_amounts");
Reject(receipt with { DeductibleVat = 500.01m }, "invalid_amounts");
Reject(receipt with { Gross = 500.001m }, "invalid_amounts");
Reject(receipt with { DeductibleVat = 100.001m }, "invalid_amounts");
Reject(receipt with { Category = "vehicle_lease" }, "unsupported_category");
Reject(receipt with { Category = "unknown" }, "unsupported_category");
Reject(receipt with { Category = "vehicle_insurance" }, "unsupported_category");
Reject(receipt with { Category = "congestion_tax" }, "unsupported_category");
Console.WriteLine("Receipt draft checks passed.");
