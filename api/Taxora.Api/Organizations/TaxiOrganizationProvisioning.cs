using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Organizations;

/// <summary>
/// Transitional onboarding for the v4 single-customer portal.
/// A company is created ONLY when the user acts as a taxi customer;
/// signing in as an accounting-agency employee does not create a taxi company.
/// Do not select an arbitrary company if a user gains more than one membership.
/// </summary>
public static class TaxiOrganizationProvisioning
{
    public static async Task<Guid?> EnsureSingleOrganizationAsync(
        TaxoraDb db, Guid userId, CancellationToken ct)
    {
        var memberships = await db.OrganizationMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => m.OrganizationId)
            .Take(2)
            .ToListAsync(ct);

        if (memberships.Count > 1)
            return null; // Future portal must require an explicit organisation selection.
        if (memberships.Count == 1)
            return memberships[0];

        if (!await db.Users.AnyAsync(u => u.Id == userId, ct))
            return null;

        // Deterministic per-user starter organisation prevents accidental
        // duplication during concurrent first connection requests.
        var org = new Organization { Id = userId };
        var subscription = new OrganizationSubscription { Id = userId, OrganizationId = org.Id };
        db.Organizations.Add(org);
        db.OrganizationMembers.Add(new OrganizationMember
        {
            Id = userId,
            OrganizationId = org.Id,
            UserId = userId,
            Role = "owner"
        });
        db.OrganizationSubscriptions.Add(subscription);
        db.SubscriptionChanges.Add(new SubscriptionChange
        {
            Id = userId,
            SubscriptionId = subscription.Id,
            NewPlanCode = "launch_free",
            Reason = "launch_grant"
        });

        try
        {
            await db.SaveChangesAsync(ct);
            return org.Id;
        }
        catch (DbUpdateException)
        {
            // Another concurrent request may have provisioned the same
            // deterministic starter. Do not return success until confirmed.
            db.ChangeTracker.Clear();
            return await db.OrganizationMembers.AsNoTracking()
                .Where(m => m.UserId == userId && m.OrganizationId == userId)
                .Select(m => (Guid?)m.OrganizationId)
                .FirstOrDefaultAsync(ct);
        }
    }
}
