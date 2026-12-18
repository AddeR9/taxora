using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Taxora.Api.Accounting;

// Optional OpenAI-hosted ephemeral shell. No Taxora credentials, database,
// local filesystem or network allowlist are given to the sandbox. An inline
// original input_file is mounted by the provider for analysis. No Files API
// upload or reusable container is used. Retention review required before enable.
internal sealed class HostedDocumentSandbox(HttpClient client,string apiKey,string id):IAsyncDisposable
{
    internal object Definition=>new{type="shell",environment=new{type="container_reference",container_id=id}};
    internal static async Task<HostedDocumentSandbox?> CreateAsync(IConfiguration config,IHttpClientFactory clients,CancellationToken ct)
    {
        var client=clients.CreateClient("document-ai");
        var key=config["AccountingAI:ApiKey"]!;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.openai.com/v1/containers");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
            request.Content=JsonContent.Create(new{name="taxora-document-analysis",memory_limit="1g",
                expires_after=new{anchor="last_active_at",minutes=20}});
            using var response=await client.SendAsync(request,budget.Token);
            if(!response.IsSuccessStatusCode){client.Dispose();return null;}
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(budget.Token));
            var id=json.RootElement.GetProperty("id").GetString();
            if(id is null||!Regex.IsMatch(id,@"^cntr_[A-Za-z0-9_-]+$")){client.Dispose();return null;}
            return new(client,key,id);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){client.Dispose();throw;}
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or OperationCanceledException)
        {client.Dispose();return null;}
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var req=new HttpRequestMessage(HttpMethod.Delete,"https://api.openai.com/v1/containers/"+id);
            req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",apiKey);
            using var response=await client.SendAsync(req,budget.Token);
            // Expiration remains a fallback if immediate cleanup is unavailable.
        }
        catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException){}
        finally{client.Dispose();}
    }
}
