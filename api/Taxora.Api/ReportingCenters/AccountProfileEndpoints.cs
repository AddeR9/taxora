using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.ReportingCenters;

public sealed record AccountProfileUpdate(string? FirstName, string? LastName);
public sealed record ReportingCenterChoice(string? ProviderId);

public sealed record CenterProvider(string Id, string Name, string Description, bool CanPrepareConnection);

public static class ReportingCenterCatalog
{
    // Source catalog for Taxora integrations, NOT a regulatory register.
    // CanPrepareConnection MUST remain false until a verified per-user server auth flow exists.
    // New centers are added here and later given individual connectors.
    public static readonly CenterProvider[] All =
    [
        new("akarnet", "Åkarnet", "Åkarnet-rapporter", false),
        new("novacab", "Novacab", "Planerad integration", false),
    ];

    public static bool Exists(string? id) =>
        All.Any(provider => provider.Id == id);
}

public static class AccountProfileEndpoints
{
    private static Guid? CurrentUser(HttpContext http) =>
        Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.Trim().Length is >= 1 and <= 80 &&
        !name.Any(char.IsControl);

    public static void MapProfileAndCenterEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/account").RequireAuthorization();

        group.MapGet("/profile", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var id = CurrentUser(http);
            if (id is null) return Results.Unauthorized();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id.Value, ct);
            if (user is null) return Results.Unauthorized();
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                user.Email, user.FirstName, user.LastName
            });
        });

        group.MapPut("/profile", async (AccountProfileUpdate input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var id = CurrentUser(http);
            if (id is null) return Results.Unauthorized();

            if (!ValidName(input.FirstName) || !ValidName(input.LastName))
                return Results.BadRequest(new { message = "Ange för- och efternamn (högst 80 tecken vardera)." });

            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id.Value, ct);
            if (user is null) return Results.Unauthorized();
            user.FirstName = input.FirstName!.Trim();
            user.LastName = input.LastName!.Trim();
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { user.Email, user.FirstName, user.LastName });
        }).RequireRateLimiting("profile-update");

        group.MapGet("/reporting-centers", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
        {
            var id = CurrentUser(http);
            if (id is null) return Results.Unauthorized();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id.Value, ct);
            if (user is null) return Results.Unauthorized();

            var legacyAkarnet = await db.AkarnetConnections.AsNoTracking()
                .FirstOrDefaultAsync(c => c.UserId == id.Value, ct);
            // Åkarnet is still backed by its own legacy connection table.
            // Do not infer that a provider has an active login from merely being selected.
            http.Response.Headers.CacheControl = "no-store";
            var providers = ReportingCenterCatalog.All.Select(provider =>
            {
                var isAkarnet = provider.Id == "akarnet";
                var actuallyConnected = isAkarnet && legacyAkarnet?.Status == "connected"
                    && !string.IsNullOrWhiteSpace(legacyAkarnet.ExternalAccountKey);
                var status = isAkarnet ? legacyAkarnet?.Status ?? "not_connected" :
                    // No Novacab connector is implemented; never advertise a connected session.
                    "not_available";
                return new
                {
                    provider.Id, provider.Name, provider.Description,
                    provider.CanPrepareConnection,
                    status,
                    connected = actuallyConnected && isAkarnet
                };
            });
            return Results.Ok(new
            {
                selectedProviderId = user.PreferredReportingCenterId,
                providers
            });
        });

        group.MapPost("/reporting-centers/select", async (ReportingCenterChoice input,
            HttpContext http, IAntiforgery antiforgery, TaxoraDb db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(http))
                return Results.BadRequest(new { message = "Uppdatera sidan och försök igen." });
            var id = CurrentUser(http);
            if (id is null) return Results.Unauthorized();
            if (!ReportingCenterCatalog.Exists(input.ProviderId))
                return Results.BadRequest(new { message = "Välj en tillgänglig redovisningscentral i listan." });

            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id.Value, ct);
            if (user is null) return Results.Unauthorized();

            // Selecting a provider is a UI preference only: does not connect,
            // switch, revoke or overwrite existing accounts/session secrets.
            user.PreferredReportingCenterId = input.ProviderId;
            await db.SaveChangesAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                selectedProviderId = user.PreferredReportingCenterId,
                // Selecting a preferred source is not authentication or success.
                connected = false
            });
        }).RequireRateLimiting("profile-update");
    }
}
