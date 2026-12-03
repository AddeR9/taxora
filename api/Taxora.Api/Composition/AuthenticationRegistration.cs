using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Admin;
using Taxora.Api.Data;

namespace Taxora.Api.Composition;

internal static class AuthenticationRegistration
{
    internal const string LocalCookie = "TaxoraCookie";
    internal const string ExternalCookie = "TaxoraExternal";

    internal static void AddTaxoraAuthentication(WebApplicationBuilder builder, bool googleEnabled, string? googleClient, string? googleSecret)
    {
        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-Taxora-CSRF";
            options.Cookie.Name = "taxora.antiforgery";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        var authentication = builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = LocalCookie;
            options.DefaultChallengeScheme = LocalCookie;
            options.DefaultSignInScheme = LocalCookie;
        }).AddCookie(LocalCookie, options =>
        {
            options.Cookie.Name = "taxora.sid";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromDays(14);
            options.SlidingExpiration = true;
            options.Events.OnValidatePrincipal = async context =>
            {
                var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!Guid.TryParse(id, out var userId))
                {
                    context.RejectPrincipal();
                    return;
                }
                var db = context.HttpContext.RequestServices.GetRequiredService<TaxoraDb>();
                if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId))
                    context.RejectPrincipal();
            };
        }).AddCookie(ExternalCookie, options =>
        {
            options.Cookie.Name = "taxora.external";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });

        if (googleEnabled)
        {
            authentication.AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
            {
                options.ClientId = googleClient!;
                options.ClientSecret = googleSecret!;
                options.SignInScheme = ExternalCookie;
                options.CallbackPath = "/signin-google";
                options.SaveTokens = false;
                options.Events.OnCreatingTicket = context =>
                {
                    // Google UserInfo can contain either verified_email or email_verified.
                    var info = context.User;
                    var isVerified = info.ValueKind == JsonValueKind.Object &&
                        ((info.TryGetProperty("verified_email", out var v) && v.ValueKind == JsonValueKind.True) ||
                         (info.TryGetProperty("email_verified", out var e) && e.ValueKind == JsonValueKind.True));
                    if (isVerified)
                        context.Identity?.AddClaim(new Claim("taxora:google_email_verified", "true"));
                    return Task.CompletedTask;
                };
            });
        }

        authentication.AddCookie(AdminSession.Scheme, options =>
        {
            options.Cookie.Name = "taxora.admin.sid";
            options.Cookie.Path = "/api/admin";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(20);
            options.SlidingExpiration = false;
        });
        builder.Services.AddSingleton<AdminMfaGuard>();
        builder.Services.AddAuthorization();
        // For multi-instance hosting, persist and protect ASP.NET Data Protection keys in a shared secure store.
        var keysPath = builder.Configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
            builder.Services.AddDataProtection().SetApplicationName("Taxora")
                .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
    }
}
