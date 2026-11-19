using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Taxora.Api.Agencies;

// This email only notifies the recipient. It does NOT contain an access-granting token.
// The recipient must authenticate with the same verified email and explicitly accept.
public sealed class AgencyInvitationSender(
    HttpClient client, IConfiguration configuration,
    IWebHostEnvironment environment, ILogger<AgencyInvitationSender> logger)
{
    public async Task SendAsync(string recipient, string customerEmail, CancellationToken ct)
    {
        var url = (configuration["Frontend:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/') + "/portal";
        var subject = "Du har fått en inbjudan till Taxora";
        var body = $"{customerEmail} har bjudit in dig som redovisningsekonom i Taxora. " +
                   $"Logga in med denna e-postadress och skapa eller öppna din byrå för att godkänna förfrågan: {url}. " +
                   "Inga bokföringsunderlag delas innan inbjudan accepterats.";
        var key = configuration["Resend:ApiKey"];
        var from = configuration["Resend:From"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(from))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Resend krävs för inbjudningsmejl i produktion.");
            logger.LogInformation("LOCAL DEVELOPMENT ONLY: Accounting invitation for {Recipient} from {Customer}. Open {Url}",
                recipient, customerEmail, url);
            return;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(new { from, to = new[] { recipient }, subject, text = body })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}
