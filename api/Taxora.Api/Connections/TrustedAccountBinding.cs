using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Connections;

/// <summary>
/// Only the trusted connector should call this AFTER a real authenticated session
/// has revealed a reliable, stable Åkarnet account identifier. No public endpoint
/// accepts account IDs supplied by customers.
/// </summary>
public sealed class TrustedAccountBinding(TaxoraDb db)
{
    public async Task BindAsync(Guid taxoraUserId, string verifiedExternalAccountKey,
        string encryptedSessionReference, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(verifiedExternalAccountKey) ||
            string.IsNullOrWhiteSpace(encryptedSessionReference))
            throw new InvalidOperationException("Verified account ID and encrypted session reference required.");

        var connection = await db.AkarnetConnections.SingleOrDefaultAsync(
            x => x.UserId == taxoraUserId, ct);
        if (connection is null)
            throw new InvalidOperationException("Missing explicit user connection request.");
        if (connection.ExternalAccountKey is not null &&
            connection.ExternalAccountKey != verifiedExternalAccountKey)
            throw new InvalidOperationException("Åkarnet identity changed: manual re-link required.");

        var otherOwner = await db.AkarnetConnections.AnyAsync(x =>
            x.ExternalAccountKey == verifiedExternalAccountKey && x.UserId != taxoraUserId, ct);
        if (otherOwner)
            throw new InvalidOperationException("Åkarnet identity is already linked to another Taxora account.");

        connection.ExternalAccountKey = verifiedExternalAccountKey;
        connection.SessionSecretReference = encryptedSessionReference;
        connection.LastAuthenticatedAt = DateTimeOffset.UtcNow;
        connection.UpdatedAt = DateTimeOffset.UtcNow;
        connection.SessionVersion++;
        connection.Status = "connected";
        // Unique DB indexes also protect against concurrent duplicate claims.
        await db.SaveChangesAsync(ct);
    }
}
