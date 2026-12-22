using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Taxora.Api.Accounting;

// General structured extraction entry point for future document intake adapters.
// It produces a preliminary report only, never imports or posts a transaction.
public sealed class DocumentIntelligenceAnalyzer(IConfiguration config,IHttpClientFactory clients)
{
    public sealed record Result(DocumentUnderstanding.Report? Document,string Status,string? Field=null);
    public bool Enabled=>config.GetValue<bool>("AccountingAI:Enabled")&&config.GetValue<bool>("AccountingAI:DocumentIntelligenceEnabled")&&
        !string.IsNullOrWhiteSpace(config["AccountingAI:ApiKey"])&&!string.IsNullOrWhiteSpace(config["AccountingAI:Model"]);

    public async Task<Result> AnalyzeAsync(byte[] bytes,string extension,CancellationToken ct)
    {
        if(!Enabled)return new(null,"disabled");
        object attachment;
        try{attachment=DocumentAiInput.ByExtension(bytes,extension.ToLowerInvariant());}
        catch(Exception ex) when(ex is InvalidDataException or NotSupportedException)
        {return new(null,"unsupported_document");}
        var decoded=extension.ToLowerInvariant() is ".csv" or ".tsv" or ".xls" or ".xlsx"
            ?TabularDocumentReader.Read(bytes,extension.ToLowerInvariant()):null;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(75));
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/responses");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",config["AccountingAI:ApiKey"]);
            request.Content=JsonContent.Create(new{model=config["AccountingAI:Model"],store=false,
                instructions=DocumentUnderstanding.Instructions+
                    "\nNo local source inspection tools are available in this request. Do not invent decoded spreadsheet coordinates; use null location for tabular facts.",
                input=new[]{new{role="user",content=new object[]{new{type="input_text",text="Identify and extract explicitly visible document facts."},attachment}}},
                text=new{format=new{type="json_schema",name="document_understanding",strict=true,schema=DocumentUnderstanding.Schema}},
                max_output_tokens=2200});
            using var response=await clients.CreateClient("accounting-ai").SendAsync(request,budget.Token);
            if(!response.IsSuccessStatusCode)return new(null,"provider_"+(int)response.StatusCode);
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(budget.Token));
            if(json.RootElement.GetProperty("status").GetString()!="completed")return new(null,"incomplete");
            var parts=json.RootElement.GetProperty("output").EnumerateArray()
                .Where(x=>x.TryGetProperty("type",out var type)&&type.GetString()=="message")
                .SelectMany(x=>x.GetProperty("content").EnumerateArray())
                .Where(x=>x.GetProperty("type").GetString()=="output_text")
                .Select(x=>x.GetProperty("text").GetString()).ToArray();
            if(parts.Length!=1||string.IsNullOrWhiteSpace(parts[0]))return new(null,"no_extraction");
            using var payload=JsonDocument.Parse(parts[0]!);
            var evaluated=DocumentUnderstanding.Validate(payload.RootElement,decoded);
            return new(evaluated.Report,evaluated.Error??"completed",evaluated.Field);
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return new(null,"timeout");}
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException)
        {return new(null,"provider_error");}
    }
}
