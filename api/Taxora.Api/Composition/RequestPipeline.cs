using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Admin;
using Taxora.Api.Auth;
using Taxora.Api.Data;
using Taxora.Api.ReportingCenters;

namespace Taxora.Api.Composition;

internal static class RequestPipeline
{
    private static bool IsManualPaymentGuard(Exception ex) => ex switch
    {
        PostgresException pg => pg.SqlState == "23514" && pg.ConstraintName is
            ("CK_AccountingDocuments_ManualPaymentGuard" or "CK_BankDocumentLinks_ManualPaymentGuard"),
        DbUpdateException db when db.InnerException is { } inner => IsManualPaymentGuard(inner),
        _ => false
    };

    internal static void UseTaxoraPipeline(this WebApplication app, RuntimeSettings settings)
    {
        var railwayProxy = settings.RailwayProxy;
        if (AdminSession.Enabled(app.Configuration, app.Environment))
        {
            var configuredAccounts = app.Configuration.GetSection("Admin:Accounts").GetChildren()
                .Count(section => Guid.TryParse(section.Key, out var id) && AdminSession.ConfiguredRole(app.Configuration, id) is not null);
            // Count only; never log account IDs, tokens, secrets, or configuration values.
            app.Logger.LogInformation("Admin preview configured account count: {Count}", configuredAccounts);
        }
        // Must run BEFORE HTTPS redirection, HSTS, authentication and antiforgery.
        if (railwayProxy)
            app.UseForwardedHeaders();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }
        app.UseStagingPreviewGate();
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                if (context.File.Name is "sw.js" or "manifest.webmanifest" or "staging.webmanifest" or "install.html" or "index.html")
                    context.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            }
        });
        app.UseRouting();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseAntiforgery();

        // A shared database guard protects payment history across legacy routes.
        // Translate only these specific invariant violations, never unrelated SQL errors.
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (Exception ex) when (!context.Response.HasStarted && IsManualPaymentGuard(ex))
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsJsonAsync(new { code = "payment_history_protected",
                    message = "Ändra eller ångra betalningen först." });
            }
        });

        // Authentication is not sufficient for access to business data. Keep only the
        // login, profile and minimal portal-role discovery endpoints available until complete.
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (context.User.Identity?.IsAuthenticated == true &&
                path.StartsWithSegments("/api") &&
                !path.StartsWithSegments("/api/auth") &&
                !path.StartsWithSegments("/api/admin") && // Admin endpoints enforce their own server-side access.
                !string.Equals(path.Value, "/api/health", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(path.Value, "/api/account/profile", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(path.Value, "/api/agencies/mine", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var profileUserId))
            {
                var db = context.RequestServices.GetRequiredService<TaxoraDb>();
                var profileUser = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == profileUserId, context.RequestAborted);
                if (profileUser is null || !AccountProfileEndpoints.IsComplete(profileUser))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.Headers.CacheControl = "no-store";
                    await context.Response.WriteAsJsonAsync(new { code = "profile_incomplete", message = "Komplettera dina kontouppgifter innan du fortsätter." });
                    return;
                }
            }
            await next(context);
        });
    }
}
