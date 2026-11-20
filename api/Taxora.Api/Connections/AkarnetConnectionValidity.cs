using Taxora.Api.Data;

namespace Taxora.Api.Connections;

/// <summary>
/// A source is connected only if a trusted server connector previously
/// verified and bound an external identity AND stored a secure session reference.
/// A client-side provider choice or a legacy pending_auth record is never proof.
/// Session expiry must still be checked by the real connector, which is not live.
/// </summary>
public static class AkarnetConnectionValidity
{
    public static bool IsVerified(AkarnetConnection? connection) =>
        connection is { Status: "connected", LastAuthenticatedAt: not null } &&
        !string.IsNullOrWhiteSpace(connection.ExternalAccountKey) &&
        !string.IsNullOrWhiteSpace(connection.SessionSecretReference);
}
