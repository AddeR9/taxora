using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Taxora.Api.Composition;

internal static class RateLimitRegistration
{
    internal static int AddTaxoraRateLimits(WebApplicationBuilder builder)
    {
        // Higher test allowance only in the explicitly gated Railway staging environment.
        var stagingEmailLimits = string.Equals(builder.Configuration["RAILWAY_ENVIRONMENT_NAME"], "staging", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(builder.Configuration["Staging:PreviewPassword"]);
        var emailHourlyLimit = stagingEmailLimits ? 20 : 5;
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                if (!string.Equals(context.HttpContext.Request.Path.Value, "/api/auth/email/start", StringComparison.OrdinalIgnoreCase)) return;
                var retry = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay)
                    ? Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds)) : 900;
                context.HttpContext.Response.Headers["Retry-After"] = retry.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                await context.HttpContext.Response.WriteAsJsonAsync(new { sent = false, retryAfterSeconds = retry, message = "För många kodförfrågningar. Ingen ny kod skickades." }, ct);
            };
            options.AddPolicy("admin-mfa", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(5), QueueLimit = 0, AutoReplenishment = true }));
            options.AddPolicy("email-start", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = stagingEmailLimits ? 30 : 10, Window = TimeSpan.FromMinutes(15), QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("bank-review", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit=120, Window=TimeSpan.FromMinutes(1), QueueLimit=0, AutoReplenishment=true }));
            options.AddPolicy("profile-update", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ??
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20, Window = TimeSpan.FromMinutes(15), QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("agency-invite", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5, Window = TimeSpan.FromDays(1), QueueLimit = 0, AutoReplenishment = true
                }));
            options.AddPolicy("email-verify", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30, Window = TimeSpan.FromMinutes(15), QueueLimit = 0,
                    AutoReplenishment = true
                }));
        });
        return emailHourlyLimit;
    }
}
