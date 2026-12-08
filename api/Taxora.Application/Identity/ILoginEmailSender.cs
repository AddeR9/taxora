namespace Taxora.Api.Email;

public interface ILoginEmailSender
{
    Task SendCodeAsync(string to, string code, CancellationToken cancellationToken);
}
