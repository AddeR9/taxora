namespace Taxora.Api.Agencies;

public interface IAgencyInvitationSender
{
    Task SendCustomerAsync(string recipient, string agencyName, CancellationToken ct);
    Task SendAsync(string recipient, string customerEmail, CancellationToken ct);
}
