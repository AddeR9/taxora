namespace Taxora.Api.Email;

// Only registered in local Development when Resend is not configured.
public sealed class DevelopmentEmailSender(ILogger<DevelopmentEmailSender> logger) : ILoginEmailSender
{
    public Task SendCodeAsync(string to, string code, CancellationToken cancellationToken)
    {
        logger.LogWarning("LOCAL DEVELOPMENT ONLY: Taxora verification code for {Address}: {Code}", to, code);
        return Task.CompletedTask;
    }
}
