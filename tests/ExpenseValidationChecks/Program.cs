using Taxora.Api.Accounting;

var today = new DateOnly(2026, 11, 28);
ExpenseValidationResult Validate(string? kind = "receipt", decimal? gross = 1250m,
    decimal? vat = 250m, string? currency = "SEK", bool ambiguous = false,
    bool test = false, string? supplier = "Example AB", DateOnly? date = null,
    bool missingDate = false) => ExpenseDocumentValidation.Validate(kind,
        missingDate ? null : date ?? today, supplier, currency, gross, vat, ambiguous, test, today);
void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); }
void Reject(ExpenseValidationResult result, string issue) =>
    Check(!result.IsStructurallyValid && result.Issues.Contains(issue), issue);

Check(Validate() is { IsStructurallyValid: true, NetAmount: 1000m }, "ordinary receipt");
Check(Validate(kind: "invoice", vat: 0m) is { IsStructurallyValid: true, NetAmount: 1250m }, "explicit zero VAT");
Reject(Validate(vat: null), "invalid_or_missing_vat");
Reject(Validate(gross: null), "invalid_gross_amount");
Reject(Validate(gross: 0), "invalid_gross_amount");
Reject(Validate(gross: -100), "invalid_gross_amount");
Reject(Validate(gross: 1.001m), "invalid_gross_amount");
Reject(Validate(vat: -1), "invalid_or_missing_vat");
Reject(Validate(vat: 1251), "vat_exceeds_gross");
Check(Validate(vat: 1251).NetAmount is null, "no invalid net");
Reject(Validate(currency: "EUR"), "unsupported_or_missing_currency");
Reject(Validate(currency: null), "unsupported_or_missing_currency");
Reject(Validate(test: true), "test_document");
Reject(Validate(ambiguous: true), "ambiguous_document");
Reject(Validate(kind: "other"), "unsupported_document_kind");
Reject(Validate(missingDate: true), "missing_or_future_date");
Reject(Validate(date: today.AddDays(1)), "missing_or_future_date");
Reject(Validate(supplier: " "), "invalid_supplier");
Check(Validate(gross: decimal.MaxValue).NetAmount is null, "overflow guard");
Console.WriteLine("Expense structural validation checks passed.");
