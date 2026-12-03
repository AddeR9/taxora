using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Taxora.Api.Accounting;
using Taxora.Api.Agencies;
using Taxora.Api.Email;
using Taxora.Api.Connections;

internal static class IntegrationBoundaryChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static async Task RunAsync()
    {
        var application = typeof(IAccountingAnalyzer).Assembly;
        var infrastructure = typeof(AccountingAnalyzer).Assembly;
        Check(application.GetName().Name == "Taxora.Application" &&
            new[] { typeof(IBankTransactionAnalyzer), typeof(DocumentReading), typeof(BankAiCandidate),
                typeof(IAccountingObjectStore), typeof(ILoginEmailSender), typeof(IAgencyInvitationSender) }
                .All(t => t.Assembly == application), "integration contracts live in application");
        Check(infrastructure.GetName().Name == "Taxora.Infrastructure" &&
            new[] { typeof(BankTransactionAnalyzer), typeof(S3AccountingObjectStore), typeof(ResendEmailSender),
                typeof(AgencyInvitationSender), typeof(LegacyCloudReportReader) }
                .All(t => t.Assembly == infrastructure), "external adapters live in infrastructure");
        Check(!application.GetReferencedAssemblies().Any(a => a.Name is "Taxora.Infrastructure" or "Taxora.Api") &&
            !infrastructure.GetReferencedAssemblies().Any(a => a.Name == "Taxora.Api"),
            "integration dependencies point inward");

        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AccountingAI:Enabled"] = "true",
            ["AccountingAI:BankEnabled"] = "true",
            ["AccountingAI:ApiKey"] = "synthetic-ci-value",
            ["AccountingAI:Model"] = "synthetic-model"
        }).Build();
        var id = Guid.NewGuid();
        var responseText = JsonSerializer.Serialize(new
        {
            status = "completed",
            output = new[] { new { content = new[] { new { type = "output_text", text = JsonSerializer.Serialize(new
            {
                rows = new[] { new { id, queue = "likely_business", category = "car_wash" } }
            }) } } } }
        });
        using var handler = new StubHandler(responseText);
        using var client = new HttpClient(handler);
        IBankTransactionAnalyzer bank = new BankTransactionAnalyzer(settings, new StubFactory(client));
        var result = await bank.ClassifyAsync([new(id, "Synthetic wash")], CancellationToken.None);
        Check(result.Count == 1 && result[id] == new BankMerchantSuggestion("likely_business", "car_wash"),
            "bank adapter maps synthetic AI response to suggestion, not a posting");
        Check(handler.Calls == 1 && handler.StoreDisabled, "external request preserves store=false");

        using var docHandler = new StubHandler(JsonSerializer.Serialize(new
        {
            status = "completed",
            usage = new { input_tokens = 20, output_tokens = 10 },
            output = new[] { new { content = new[] { new { type = "output_text",
                text = "{\"kind\":\"receipt\",\"date\":\"2026-10-01\",\"gross\":410,\"vat\":82,\"ambiguous\":false}" } } } }
        }));
        using var docClient = new HttpClient(docHandler);
        IAccountingAnalyzer documents = new AccountingAnalyzer(settings, new StubFactory(docClient));
        var document = await documents.ReadAsync([1, 2, 3], "application/pdf", CancellationToken.None);
        Check(document.Reading.Kind == "receipt" && document.Reading.Gross == 410m &&
            document.InputTokens == 20 && document.OutputTokens == 10 && docHandler.StoreDisabled,
            "document adapter preserves extracted facts and token counts");
        Console.WriteLine("Integration boundary checks passed (synthetic HTTP only).");
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHandler(string responseText) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool StoreDisabled { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            StoreDisabled = json.RootElement.GetProperty("store").ValueKind == JsonValueKind.False;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responseText) };
        }
    }
}
