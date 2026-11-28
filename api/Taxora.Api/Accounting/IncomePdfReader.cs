using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Taxora.Api.Accounting;

public sealed record IncomePdfResult(bool Recognized, IncomeStatement? Statement);

public static class IncomePdfReader
{
    public static IncomePdfResult Read(byte[] bytes)
    {
        if (bytes.Length > 10 * 1024 * 1024) return new(false, null);
        bool recognized = false;
        try
        {
            using var pdf = PdfDocument.Open(bytes);
            if (pdf.NumberOfPages != 1) return new(false, null);
            var text = ContentOrderTextExtractor.GetText(pdf.GetPage(1));
            if (text.Length > 100_000) return new(false, null);
            var normalized = IncomeText.Normalize(text);
            var uber = normalized.Contains("Skattesammanfattning för perioden", StringComparison.OrdinalIgnoreCase);
            var bolt = normalized.Contains("Månadssammanfattning för perioden", StringComparison.OrdinalIgnoreCase);
            recognized = uber || bolt;
            if (uber == bolt) return new(recognized, null);
            IIncomeStatementParser parser = uber ? new UberMonthlySummaryParser() : new BoltMonthlySummaryParser();
            return new(true, parser.Parse(normalized));
        }
        catch (Exception)
        {
            // An identified but unreadable statement stays in manual income review.
            return new(recognized, null);
        }
    }
}
