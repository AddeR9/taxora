using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;

namespace Taxora.Api.Email;

public sealed class ResendEmailSender(HttpClient client, IConfiguration config) : ILoginEmailSender
{
    public async Task SendCodeAsync(string to, string code, CancellationToken cancellationToken)
    {
        var apiKey = config["Resend:ApiKey"] ?? throw new InvalidOperationException("Resend API key saknas.");
        var from = config["Resend:From"] ?? throw new InvalidOperationException("Resend-avsändare saknas.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(new
            {
                from,
                to = new[] { to },
                subject = "Din engångskod till Taxora",
                text = $"Din inloggningskod till Taxora är {code}. Koden gäller i 10 minuter. Har du inte begärt koden kan du ignorera det här meddelandet.",
                html = TaxoraEmailBrand.Render("Din engångskod till Taxora", "Koden gäller i 10 minuter. Har du inte begärt koden kan du ignorera det här meddelandet.", code: code),
                attachments = TaxoraEmailBrand.Attachments
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
