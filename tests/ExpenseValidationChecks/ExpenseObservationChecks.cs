using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Taxora.Api.Accounting;

internal static class ExpenseObservationChecks
{
    private sealed class Fixture(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class Handler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var schema=json.RootElement.GetProperty("text").GetProperty("format").GetProperty("schema");
            var properties=schema.GetProperty("properties");
            var ids=properties.GetProperty("expense_category").GetProperty("enum").Deserialize<string[]>()!;
            if (!ids.SequenceEqual(ExpenseCategoryPolicy.AnalysisIds) || !ids.Contains("vehicle_wash") ||
                !properties.TryGetProperty("purchase_description",out _)) throw new Exception("schema drift");
            var text=JsonSerializer.Serialize(new {kind="receipt",expense_category="unknown",expense_evidence="Instrumentkontroll,\r\n205/55",
                purchase_description="Instrumentkontroll 205/55",purchase_parent="Underhåll",discovery_state="new_category",
                ambiguous=false,is_test_document=false,payment_evidence="unknown"});
            return new HttpResponseMessage(HttpStatusCode.OK) {
                Content=JsonContent.Create(new {status="completed",output=new[]{new {content=new[]{new {type="output_text",text}}}}})
            };
        }
    }

    internal static async Task Run()
    {
        using var client=new HttpClient(new Handler());
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["AccountingAI:Enabled"]="true",["AccountingAI:ApiKey"]="fixture"
        }).Build();
        var analyzer=new AccountingAnalyzer(config,new Fixture(client));
        var result=await analyzer.ObserveAsync([1],"image/png",default);
        if(result.Observation is not {Description:"Instrumentkontroll",Evidence:"Instrumentkontroll, 205/55",State:"new_category"} ||
            result.Result.Reading.ExpenseCategory!="unknown") throw new Exception("missing open observation");
    }
}
