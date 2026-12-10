using System.Text.Json;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

internal static class DocumentPaymentProposalChecks
{
    private static void Check(bool condition, string name)
    { if (!condition) throw new Exception("Failed: " + name); }

    public static void Run()
    {
        var today = new DateOnly(2026, 12, 10);
        var receipt = new DocumentReading("receipt", "2026-12-01", "Workshop AB", "SEK",
            100m, 20m, false, "vehicle_repair", "Service", "card",
            CompletedPaymentDate: "2026-12-01", CompletedPaymentAmount: 100m,
            CompletedPaymentBasis: "receipt_completed_payment");
        DocumentPaymentProposal? Extract(DocumentReading r) =>
            DocumentPaymentProposalPolicy.Extract(r.Kind,r.Ambiguous,r.IsTestDocument,r.Currency,r.Date,
                r.Gross,r.PaymentEvidence,r.CompletedPaymentDate,r.CompletedPaymentAmount,r.CompletedPaymentBasis);
        var candidate = Extract(receipt);
        Check(candidate is { ProposedAmount: 100m } && candidate.ProposedPaymentDate == new DateOnly(2026,12,1),
            "explicit completed receipt payment");
        var invoice = receipt with { Kind = "invoice", PaymentEvidence = "unknown",
            CompletedPaymentBasis = "invoice_paid_confirmation", CompletedPaymentDate = "2026-12-05", DueDate = "2026-12-30" };
        Check(Extract(invoice)?.ProposedPaymentDate == new DateOnly(2026,12,5), "explicit paid invoice date not due date");
        foreach (var invalid in new[] {
            receipt with { CompletedPaymentDate = null }, receipt with { CompletedPaymentAmount = null },
            receipt with { CompletedPaymentBasis = null }, receipt with { PaymentEvidence = "unknown" },
            receipt with { PaymentEvidence = "unpaid_invoice" }, receipt with { Ambiguous = true },
            receipt with { IsTestDocument = true }, receipt with { Currency = "EUR" },
            receipt with { CompletedPaymentAmount = 50m }, receipt with { CompletedPaymentAmount = 101m },
            receipt with { Gross = 0m, CompletedPaymentAmount = 0m },
            receipt with { Gross = 1.001m, CompletedPaymentAmount = 1.001m },
            receipt with { CompletedPaymentDate = "2026-12-02" },
            receipt with { CompletedPaymentDate = "2026-11-30" },
            invoice with { PaymentEvidence = "unpaid_invoice" },
            invoice with { CompletedPaymentBasis = "receipt_completed_payment" },
            invoice with { CompletedPaymentDate = null, DueDate = "2026-12-05" },
            invoice with { CompletedPaymentDate = "2026-12" }, invoice with { CompletedPaymentDate = "0001-01-01" }
        })
            Check(Extract(invalid) is null, "incomplete, contradictory or unsupported evidence rejected");

        var doc = new AccountingDocument
        {
            FileName = "receipt.pdf", ContentType = "application/pdf", ObjectKey = "fixture",
            Sha256 = new string('A',64), Kind = "receipt", Currency = "SEK", GrossAmount = 100m, VatAmount = 20m,
            DocumentDate = new DateOnly(2026,12,1), Supplier = "Workshop AB",
            Status = "needs_review", AnalysisState = "sorted", PostingHintState = "done", Revision = Guid.NewGuid(),
            PostingHintsJson = PostingSuggestion.Build(receipt)
        };
        Check(DocumentAssessment.ProposePayment(doc,today) == candidate, "proposal persists in existing hint JSON");
        doc.GrossAmount = 110m;
        Check(DocumentAssessment.ProposePayment(doc,today) is null, "changed gross invalidates candidate");
        doc.GrossAmount = 100m;
        doc.DocumentDate = new DateOnly(2026,12,2);
        Check(DocumentAssessment.ProposePayment(doc,today) is null, "changed source date invalidates candidate");
        doc.DocumentDate = new DateOnly(2026,12,1);
        Check(DocumentAssessment.ProposePayment(doc,today.AddDays(-10)) is null, "future payment not proposed");
        doc.ExcludedAt = DateTimeOffset.UtcNow;
        Check(DocumentAssessment.ProposePayment(doc,today) is null, "excluded source not proposed");
        doc.ExcludedAt = null;
        doc.PostingHintsJson = JsonSerializer.Serialize(new PostingHint("vehicle_repair","5613","Service","card",
            "legacy","receipt",false),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Check(DocumentAssessment.ProposePayment(doc,today) is null, "legacy method alone never establishes payment");
        Console.WriteLine("Document payment proposal checks passed.");
    }
}
