using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Taxora.Api.Accounting;

internal static class IntegrationBoundaryChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AccountingAI:Enabled"] = "true",
            ["AccountingAI:BankEnabled"] = "true",
            ["AccountingAI:ApiKey"] = "synthetic-ci-only",
            ["AccountingAI:Model"] = "synthetic-model"
        }).Build();

        var transport = new FakeTransport();
        using var http = new HttpClient(transport);
        var factory = new FakeFactory(http);
        IDocumentAnalyzer documents = new AccountingAnalyzer(config, factory);
        IBankTransactionAnalyzer bank = new BankTransactionAnalyzer(config, factory);
        IAccountingObjectStore storage = new S3AccountingObjectStore(config);
        Check(typeof(IDocumentAnalyzer).Assembly.GetName().Name == "Taxora.Application" &&
            typeof(IBankTransactionAnalyzer).Assembly == typeof(IDocumentAnalyzer).Assembly &&
            typeof(IAccountingObjectStore).Assembly == typeof(IDocumentAnalyzer).Assembly &&
            typeof(AccountingAnalyzer).Assembly.GetName().Name == "Taxora.Infrastructure" &&
            typeof(BankTransactionAnalyzer).Assembly == typeof(AccountingAnalyzer).Assembly &&
            typeof(S3AccountingObjectStore).Assembly == typeof(AccountingAnalyzer).Assembly,
            "external service contracts and adapters are in the correct layers");
        Check(!storage.IsConfigured && documents.Enabled && bank.Enabled && documents.Model == "synthetic-model",
            "configuration behavior preserved");

        transport.Output = """{"kind":"receipt","date":"2026-09-10","supplier":"Synthetic","currency":"SEK","gross":100.00,"vat":20.00,"ambiguous":false}""";
        var reading = await documents.ReadAsync([1, 2, 3], "application/pdf", CancellationToken.None);
        Check(reading.Reading.Kind == "receipt" && reading.Reading.Gross == 100m &&
            reading.InputTokens == 12 && reading.OutputTokens == 7, "document response and token usage");
        using (var request = JsonDocument.Parse(transport.LastBody!))
        {
            Check(!request.RootElement.GetProperty("store").GetBoolean() &&
                request.RootElement.GetProperty("model").GetString() == "synthetic-model" &&
                request.RootElement.GetProperty("text").GetProperty("format").GetProperty("name").GetString() == "accounting_document",
                "document request still uses configured model, no storage and strict schema");
        }

        var id = Guid.NewGuid();
        transport.Output = JsonSerializer.Serialize(new { rows = new[] { new { id, queue = "likely_business", category = "car_wash" } } });
        var result = await bank.ClassifyAsync([new(id, "Synthetic wash")], CancellationToken.None);
        Check(result[id] == new BankMerchantSuggestion("likely_business", "car_wash"), "bank suggestion returned");
        using (var request = JsonDocument.Parse(transport.LastBody!))
            Check(!request.RootElement.GetProperty("store").GetBoolean() &&
                request.RootElement.GetProperty("text").GetProperty("format").GetProperty("name").GetString() == "bank_classification",
                "bank request schema and no storage");
        var calls = transport.Calls;
        try { await bank.ClassifyAsync([], CancellationToken.None); throw new Exception("Empty batch accepted"); }
        catch (ArgumentException) { }
        Check(transport.Calls == calls, "invalid batch rejected before external request");
        config["AccountingAI:Enabled"] = "false";
        Check(!documents.Enabled && !bank.Enabled, "disabled analysis respected");
        Console.WriteLine("Integration boundary checks passed.");
    }

    private sealed class FakeFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class FakeTransport : HttpMessageHandler
    {
        public string Output { get; set; } = "";
        public string? LastBody { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    status = "completed",
                    usage = new { input_tokens = 12, output_tokens = 7 },
                    output = new[] { new { content = new[] { new { type = "output_text", text = Output } } } }
                }), Encoding.UTF8, "application/json")
            };
        }
    }
}
