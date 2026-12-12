using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

// Narrow, fail-closed reader for the Transportstyrelsen passenger-car tax
// payment decision. No customer identifiers are extracted, stored or logged.
// Missing VAT remains unknown; this is a payable notice, not payment proof.
public static class VehicleTaxNoticeReader
{
    public const string Model = "vehicle-tax-notice-v1";

    public static DocumentReading? ParseFirstPage(string text, DateOnly today)
    {
        if (text.Length > 100_000) return null;
        text = text.Normalize().Replace("\r", "").Replace('\u00a0', ' ');
        // Reject unrecognized forms, test documents and multiple decisions.
        const RegexOptions flags = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (Regex.Matches(text, @"^[ \t]*Beslut om fordonsskatt och avgifter[ \t]*$", flags).Count != 1 ||
            !Regex.IsMatch(text, @"^[ \t]*Personbil[ \t]*$", flags) ||
            !Regex.IsMatch(text, @"^[ \t]*Summa att betala[ \t]*$", flags) ||
            Regex.IsMatch(text, @"\b(TESTDATA|FIKTIVT|TESTUNDERLAG|EXEMPELUNDERLAG|EJ BOKFÖRINGSUNDERLAG)\b", flags))
            return null;
        string? Unique(string pattern)
        {
            var matches = Regex.Matches(text, pattern, flags);
            return matches.Count == 1 ? matches[0].Groups[1].Value : null;
        }
        var issued = Unique(@"^[ \t]*(\d{4}-\d{2}-\d{2})[ \t]*$");
        var dueAndTotal = Regex.Matches(text, @"^[ \t]*Beloppet ska vara bokfört på Transportstyrelsens konto för fordonsskatt senast[ \t]+(\d{4}-\d{2}-\d{2})[ \t]+([0-9][0-9 ]{0,12})[ \t]*$", flags);
        if (dueAndTotal.Count != 1 || issued is null ||
            !DateOnly.TryParseExact(issued,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date) ||
            !DateOnly.TryParseExact(dueAndTotal[0].Groups[1].Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var due) ||
            DocumentDatePolicy.ResolveDocumentDate("invoice",false,issued,today) != date ||
            due.DayNumber-date.DayNumber is < 0 or > 120) return null;
        decimal? Money(string? raw) => raw != null &&
            decimal.TryParse(raw.Replace(" ",""),NumberStyles.None,CultureInfo.InvariantCulture,out var amount) &&
            amount > 0m && amount <= 999999999m ? amount : null;
        var tax = Money(Unique(@"^[ \t]*(?:Koldioxidbaserad[ \t]+)?fordonsskatt[ \t]+för[^\n]*?[ \t]+([0-9][0-9 ]{0,12})[ \t]*$"));
        var fee = Money(Unique(@"^[ \t]*Vägtrafikregisteravgift[ \t]+([0-9][0-9 ]{0,12})[ \t]*$"));
        var total = Money(dueAndTotal[0].Groups[2].Value);
        if (tax is null || fee is null || total is null || tax.Value+fee.Value!=total.Value) return null;
        return new DocumentReading("invoice",issued,"Transportstyrelsen","SEK",total,null,false,
            "vehicle_tax_or_fee","Fordonsskatt och vägtrafikregisteravgift","unpaid_invoice",
            InvoiceLines: [new("Fordonsskatt",tax,"expense"),new("Vägtrafikregisteravgift",fee,"fee")],
            DueDate:due.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
    }

    public static async Task<DocumentReading?> ReadAsync(byte[] bytes,DateOnly today,CancellationToken ct)
    {
        if(bytes.Length is <= 0 or > 10 * 1024 * 1024) return null;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var process=new Process {StartInfo=new ProcessStartInfo {
            FileName="pdftotext",UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,CreateNoWindow=true}};
        foreach(var arg in new[]{"-f","1","-l","1","-layout","-enc","UTF-8","-","-"})
            process.StartInfo.ArgumentList.Add(arg);
        var started=false;
        try
        {
            if(!(started=process.Start())) return null;
            var input=Task.Run(async()=>{
                await process.StandardInput.BaseStream.WriteAsync(bytes,timeout.Token);
                process.StandardInput.Close();
            },timeout.Token);
            var errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null,timeout.Token);
            var output=new StringBuilder();var buffer=new char[4096];int count;
            while((count=await process.StandardOutput.ReadAsync(buffer.AsMemory(),timeout.Token))>0)
            {
                if(output.Length+count>100_000)return null;
                output.Append(buffer,0,count);
            }
            await Task.WhenAll(input,errors,process.WaitForExitAsync(timeout.Token));
            return process.ExitCode==0?ParseFirstPage(output.ToString(),today):null;
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){return null;}
        finally
        {
            if(started&&!process.HasExited)
                try{process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}
        }
    }
}
