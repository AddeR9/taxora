using System.Net;

namespace Taxora.Api.Email;

// Shared transactional email layout. The PNG is embedded by Content-ID, not loaded from a tracking URL.
internal static class TaxoraEmailBrand
{
    private const string MarkPng = "iVBORw0KGgoAAAANSUhEUgAAAFYAAABABAMAAABy951CAAAAMFBMVEX///////7+/Pj69+v48dr35rT52oDO09n3zlj2yEX2yESNmKdRYXkwQ18RKEgMI0QXnoL/AAACy0lEQVR42o2Vu2/TUBTGP9uJ8ljqQsXA5KYVc/qQEBVDkoaFiTIiIXWCDUX0H4AVCamUgQmKeOxZmBqoxVC1iCBPdAAqL0AFLTJsbf1gsO/1Pec6Ai+5/vzLucfn8znXALkqrxpjey9XVal0dW5s+MkFYFF0e2G8dvbSn20FvXF5vDY1c+gDhoqawyYAIJr2pXSzDQA4uOfDVNmFFIX1XErTKYqJDghrPhSrC46QukLqOoStN8XKeiqybSFfqexKvjyf/S7m0rzKGsv5upxJ7Vw6pbJ1J19bvXRjRSq1FLahliTNc0qVbIVdIw8AALMjWKupsVZLlZycrdo6a4+IuwLtmqO3ObtE9AAAZqgk2UpTY0tU8iV7Bho7YY+I+4yyLoAOilnTIXq0Chg0hdAVbI2yJ8xgALGsAyvPDjcYGEj2LtGTvpZu4ot+q+yTd45KgPWISOE1EbdMy/NdMxiH0jdm8JC2BAC8luwV+so9AJNU8gTLDI59oNyiBfcFe47utwvgNJU+y+9sjT54ohu8KVhLN9jkBgu2qhvM/v5LfusFBs9T6b1kH1A372gtkXiCZRWLXK0lQsmW6X77AExq8BfZmwUGd6n0QbDqzMsMNqhpsSvYOi3Psa+1RBQItvHPltiQs4QZ3OczD0l20hiwDv6jJbK4NVqen4UtkbG39XQX9SKm7JJu8GRRxQCTG+ypB5VsiZQt6y1hosBgACYzeG+UwQBM5uayPFe0dPkHdRxobBiMYHcAwGEzr5hN+uBx05ZgZ4voYHZFChvwlsjOIG6wxqZu+mzmFbJxT4sbewrrspnH2EjZxLyvPPjIq5TOPMmeKDfrWfg8cLKpskeeVrHQI3NFqe91ud7SrRrQc35XRIluySRFtPANZSMReEtuHQ/SjJMBKbUF/Ig6ALB9UTHraBYANh6DsXgb2tVv79qkF4Lf9tfBC/pp/AVoH82tkoo2kgAAAABJRU5ErkJggg==";

    internal static object[] Attachments => new object[]
    {
        new { filename = "taxora-mark.png", content = MarkPng, content_type = "image/png", content_id = "taxora-mark" }
    };

    internal static string Render(string title, string body, string? link = null, string? code = null)
    {
        var safeTitle = WebUtility.HtmlEncode(title);
        var safeBody = WebUtility.HtmlEncode(body);
        if (link is not null && Uri.TryCreate(link, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            var safeLink = WebUtility.HtmlEncode(link);
            safeBody = safeBody.Replace(safeLink, $"<a href=\"{safeLink}\" style=\"color:#0C2344;text-decoration:underline;overflow-wrap:anywhere\">{safeLink}</a>", StringComparison.Ordinal);
        }
        var codeBlock = code is null ? "" : $"<div style=\"margin:24px 0;padding:18px;background:#F5F6F7;text-align:center;font-size:32px;font-weight:700;letter-spacing:5px;color:#0C2344\">{WebUtility.HtmlEncode(code)}</div>";
        return $"""
            <!doctype html>
            <html lang="sv"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;background:#F5F6F7;font-family:Arial,Helvetica,sans-serif;color:#0C2344">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0"><tr><td align="center" style="padding:24px 12px">
                <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="max-width:560px;background:#FFFFFF;border:1px solid #D7DDE6">
                  <tr><td style="padding:28px;border-bottom:1px solid #D7DDE6">
                    <table role="presentation" cellspacing="0" cellpadding="0"><tr>
                      <td style="padding-right:8px"><img src="cid:taxora-mark" width="36" height="27" alt="" style="display:block;background:#FFFFFF;border:0"></td>
                      <td style="font-size:34px;font-weight:800;letter-spacing:-1px;color:#0C2344;line-height:1">Taxora</td>
                    </tr></table>
                  </td></tr>
                  <tr><td style="padding:28px;font-size:16px;line-height:1.6">
                    <h1 style="margin:0 0 16px;font-size:23px;line-height:1.3;color:#0C2344">{safeTitle}</h1>
                    {codeBlock}
                    <p style="margin:0;color:#33465D">{safeBody}</p>
                  </td></tr>
                  <tr><td style="padding:20px 28px;border-top:1px solid #D7DDE6;color:#526377;font-size:13px">Taxora · Bokföringsunderlag för taxiföretag</td></tr>
                </table>
              </td></tr></table>
            </body></html>
            """;
    }
}
