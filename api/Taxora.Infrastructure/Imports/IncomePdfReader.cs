using System.Text.RegularExpressions;
using System.Diagnostics;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Taxora.Api.Accounting;

public sealed record IncomePdfResult(bool Recognized, IncomeStatement? Statement, bool Conflicting = false);

public static class IncomePdfReader
{
    public static IncomePdfResult Read(byte[] bytes)
    {
        if (bytes.Length > 10 * 1024 * 1024) return new(false, null);
        var first = ReadPdfPig(bytes);
        if (first.Statement is not null || first.Conflicting) return first;
        var layout = ReadPoppler(bytes);
        return new(first.Recognized || layout.Recognized, layout.Statement);
    }

    private static IncomePdfResult ReadPdfPig(byte[] bytes)
    {
        if (bytes.Length > 10 * 1024 * 1024) return new(false, null);
        bool recognized = false;
        try
        {
            using var pdf = PdfDocument.Open(bytes);
            if (pdf.NumberOfPages is < 1 or > 5) return new(false, null);
            var pages = Enumerable.Range(1, pdf.NumberOfPages).Select(pdf.GetPage).ToArray();
            var candidates = new List<string> {
                string.Join("\n", pages.Select(p => ContentOrderTextExtractor.GetText(p))),
                string.Join("\n", pages.Select(p => p.Text))
            };
            // Reconstruct visual rows from word coordinates rather than PDF drawing order.
            foreach (var columnOrder in new[] { false, true })
            {
                var lines = new List<string>();
                foreach (var page in pages)
                {
                    var words = page.GetWords().ToArray();
                    var groups = columnOrder
                        ? new[] { words.Where(w => w.BoundingBox.Left < page.Width / 2), words.Where(w => w.BoundingBox.Left >= page.Width / 2) }
                        : new[] { words.AsEnumerable() };
                    foreach (var group in groups)
                    {
                        var rows = new List<List<UglyToad.PdfPig.Content.Word>>();
                        foreach (var word in group.OrderByDescending(w => w.BoundingBox.Bottom))
                        {
                            var row = rows.LastOrDefault();
                            if (row == null || Math.Abs(row[0].BoundingBox.Bottom - word.BoundingBox.Bottom) > 3)
                            {
                                row = new(); rows.Add(row);
                            }
                            row.Add(word);
                        }
                        lines.AddRange(rows.Select(row => string.Join(" ", row.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text))));
                    }
                }
                candidates.Add(string.Join("\n", lines));
            }
            var successful = new List<IncomeStatement>();
            foreach (var raw in candidates.Where(t => t.Length <= 100_000))
            {
                var normalized = IncomeText.Normalize(raw);
                var flattened = Regex.Replace(normalized, @"\s+", " ");
                var uber = flattened.Contains("Skattesammanfattning för perioden", StringComparison.OrdinalIgnoreCase);
                var bolt = flattened.Contains("Månadssammanfattning för perioden", StringComparison.OrdinalIgnoreCase);
                recognized |= uber || bolt;
                if (uber == bolt) continue;
                IIncomeStatementParser parser = uber ? new UberMonthlySummaryParser() : new BoltMonthlySummaryParser();
                foreach (var text in new[] { normalized, flattened })
                {
                    var statement = parser.Parse(text);
                    if (statement is not null) successful.Add(statement);
                }
            }
            // Never select arbitrarily between conflicting interpretations.
            var unique = successful.Distinct().ToArray();
            return new(recognized, unique.Length == 1 ? unique[0] : null, unique.Length > 1);
        }
        catch (Exception)
        {
            return new(recognized, null);
        }
    }

    // Independent, local PDF engine. No customer data leaves the service.
    internal static IncomePdfResult ReadPoppler(byte[] bytes)
    {
        try { return ReadPopplerAsync(bytes).GetAwaiter().GetResult(); }
        catch (Exception) { return new(false, null); }
    }

    private static async Task<IncomePdfResult> ReadPopplerAsync(byte[] bytes)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var process = new Process { StartInfo = new ProcessStartInfo {
            FileName = "pdftotext", UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        } };
        foreach (var arg in new[] { "-f", "1", "-l", "5", "-layout", "-enc", "UTF-8", "-", "-" })
            process.StartInfo.ArgumentList.Add(arg);
        if (!process.Start()) return new(false, null);
        try
        {
            var input = Task.Run(async () => {
                await process.StandardInput.BaseStream.WriteAsync(bytes, timeout.Token);
                process.StandardInput.Close();
            }, timeout.Token);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            var output = new System.Text.StringBuilder();
            var buffer = new char[4096];
            int count;
            while ((count = await process.StandardOutput.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
            {
                if (output.Length + count > 100_000) return new(false, null);
                output.Append(buffer, 0, count);
            }
            await Task.WhenAll(input, errors, process.WaitForExitAsync(timeout.Token));
            if (process.ExitCode != 0) return new(false, null);
            var text = IncomeText.Normalize(output.ToString());
            var flat = Regex.Replace(text, @"\s+", " ");
            var uber = flat.Contains("Skattesammanfattning för perioden", StringComparison.OrdinalIgnoreCase);
            var bolt = flat.Contains("Månadssammanfattning för perioden", StringComparison.OrdinalIgnoreCase);
            if (uber == bolt) return new(uber || bolt, null);
            IIncomeStatementParser parser = uber ? new UberMonthlySummaryParser() : new BoltMonthlySummaryParser();
            return new(true, parser.Parse(text) ?? parser.Parse(flat));
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        }
    }
}
