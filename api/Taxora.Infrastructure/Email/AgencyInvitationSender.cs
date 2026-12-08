using System.Net.Http.Headers;
using System.Net.Http.Json;
using Taxora.Api.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Taxora.Api.Agencies;

// This email only notifies the recipient. It does NOT contain an access-granting token.
// The recipient must authenticate with the same verified email and explicitly accept.
public sealed class AgencyInvitationSender(
    HttpClient client, IConfiguration configuration,
    IHostEnvironment environment, ILogger<AgencyInvitationSender> logger) : IAgencyInvitationSender
{
    // Agency -> taxi company. This is a notification, not an access token.
    public async Task SendCustomerAsync(string recipient, string agencyName, CancellationToken ct)
    {
        var url = (configuration["Frontend:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/') + "/app/foretag";
        var subject = "Din redovisningsbyrå har bjudit in dig till Taxora";
        var body = $"{agencyName} vill ansluta ditt taxiföretag via Taxora. " +
                   $"Logga in eller skapa ett konto med den här e-postadressen och godkänn förfrågan under Redovisningsbyrå: {url}. " +
                   "Inga rapporter delas innan du själv godkänner inbjudan.";
        await DeliverAsync(recipient, subject, body, url, ct);
    }

    public async Task SendAsync(string recipient, string customerEmail, CancellationToken ct)
    {
        var url = (configuration["Frontend:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/') + "/app/byra";
        var subject = "Du har fått en inbjudan till Taxora";
        var body = $"{customerEmail} har bjudit in dig som redovisningsekonom i Taxora. " +
                   $"Logga in med denna e-postadress och skapa eller öppna din byrå för att godkänna förfrågan: {url}. " +
                   "Inga bokföringsunderlag delas innan inbjudan accepterats.";
        await DeliverAsync(recipient, subject, body, url, ct);
    }

    private async Task DeliverAsync(string recipient, string subject, string body, string url, CancellationToken ct)
    {
        var key = configuration["Resend:ApiKey"];
        var from = configuration["Resend:From"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(from))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Resend krävs för inbjudningsmejl i produktion.");
            logger.LogInformation("LOCAL DEVELOPMENT ONLY: Taxora invitation for {Recipient}", recipient);
            return;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(new { from, to = new[] { recipient }, subject, text = body, html = TaxoraEmailBrand.Render(subject, body, link: url), attachments = TaxoraEmailBrand.Attachments })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}
