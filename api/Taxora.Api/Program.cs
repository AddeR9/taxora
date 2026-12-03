using Taxora.Api.Admin;
using Taxora.Api.Connections;
using Taxora.Api.Notifications;
using Taxora.Api.Accounting;
using Taxora.Application.Documents;
using Taxora.Application.Banking;
using Taxora.Api.Agencies;
using Taxora.Api.ReportingCenters;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Auth;
using Taxora.Api.Data;
using Taxora.Api.Email;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

const string LocalCookie = "TaxoraCookie";
const string ExternalCookie = "TaxoraExternal";
var migrateOnly = args.Contains("--migrate-only", StringComparer.Ordinal);
var archiveCheck = args.Contains("--archive-check", StringComparer.Ordinal);
var archiveApply = args.Contains("--archive-apply", StringComparer.Ordinal);
var archiveInventory = args.Contains("--archive-inventory", StringComparer.Ordinal);
if ((migrateOnly ? 1 : 0) + (archiveCheck ? 1 : 0) + (archiveApply ? 1 : 0) + (archiveInventory ? 1 : 0) > 1)
    throw new InvalidOperationException("Choose exactly one maintenance mode.");
var builder = WebApplication.CreateBuilder(args.Where(a =>
    a is not ("--migrate-only" or "--archive-check" or "--archive-apply" or "--archive-inventory")).ToArray());

// Read the platform port directly, without shell expansion of the Docker command.
// Explicit --urls / ASPNETCORE_URLS remain authoritative for local and test runs.
if (!migrateOnly && !archiveCheck && !archiveApply && !archiveInventory &&
    string.IsNullOrWhiteSpace(builder.Configuration["urls"]) &&
    builder.Configuration["PORT"] is { Length: > 0 } platformPort)
{
    if (!int.TryParse(platformPort, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        throw new InvalidOperationException("Invalid platform PORT.");
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

if (archiveInventory)
{
    var target = builder.Configuration.GetConnectionString("TaxoraDb")
        ?? throw new InvalidOperationException("Archive database connection missing.");
    var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
    await using var db = new TaxoraDb(options);
    await LegacyReportArchive.InventoryAsync(db, CancellationToken.None);
    return;
}

if (archiveCheck || archiveApply)
{
    var target = builder.Configuration.GetConnectionString("TaxoraDb")
        ?? throw new InvalidOperationException("Archive database connection missing.");
    if (archiveApply && builder.Configuration["LegacyArchive:AllowApply"] != "true")
        throw new InvalidOperationException("Archive writes require LegacyArchive:AllowApply=true after backup and writer shutdown.");
    var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
    await using var db = new TaxoraDb(options);
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    await LegacyReportArchive.RunAsync(db, builder.Environment,
        new LegacyCloudReportReader(http, builder.Configuration),
        new S3AccountingObjectStore(builder.Configuration), archiveApply, CancellationToken.None);
    return;
}

// Explicit one-shot EF migrator for staging maintenance services.
// Never auto-migrates at application startup. Must be run deliberately,
// against a verified database, after backup for non-empty environments.
if (migrateOnly)
{
    var target = builder.Configuration.GetConnectionString("TaxoraDb")
        ?? throw new InvalidOperationException("Migration database connection missing.");
    var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(target).Options;
    await using var migrationDb = new TaxoraDb(options);
    var pendingBefore = (await migrationDb.Database.GetPendingMigrationsAsync()).Count();
    await migrationDb.Database.MigrateAsync();
    var pendingAfter = (await migrationDb.Database.GetPendingMigrationsAsync()).Count();
    Console.WriteLine($"Taxora staging migration check: pending_before={pendingBefore}, pending_after={pendingAfter}");
    if (pendingAfter != 0) throw new InvalidOperationException("Migrations remain pending.");
    return;
}

var frontendBase = (builder.Configuration["Frontend:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
var dbConnection = builder.Configuration.GetConnectionString("TaxoraDb")
    ?? throw new InvalidOperationException("ConnectionStrings:TaxoraDb saknas.");
var googleClient = builder.Configuration["Google:ClientId"];
var googleSecret = builder.Configuration["Google:ClientSecret"];
var googleEnabled = !string.IsNullOrWhiteSpace(googleClient) && !string.IsNullOrWhiteSpace(googleSecret);
var resendEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["Resend:ApiKey"])
    && !string.IsNullOrWhiteSpace(builder.Configuration["Resend:From"]);
var otpSecret = builder.Configuration["Otp:HmacSecret"];
if (Encoding.UTF8.GetByteCount(otpSecret ?? "") < 32)
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Otp:HmacSecret måste innehålla minst 32 byte i produktion.");
    otpSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}
if (!resendEnabled && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Resend:ApiKey och Resend:From måste konfigureras i produktion.");

// Railway terminates public TLS at its ingress and forwards HTTP to Kestrel.
// Without X-Forwarded-Proto the antiforgery middleware treats public HTTPS as HTTP
// and throws when SecurePolicy=Always. Trust only the originating scheme, NOT
// client IP addresses or forwarded host names. Railway ingress proxy IPs rotate.
// This exception is scoped to Railway deployments; configure fixed trusted
// proxies explicitly if this API is moved to another hosting topology.
var railwayProxy = !builder.Environment.IsDevelopment() &&
    !string.IsNullOrWhiteSpace(builder.Configuration["RAILWAY_SERVICE_ID"]);
if (railwayProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

builder.Services.AddSingleton<IAccountingObjectStore, S3AccountingObjectStore>();
builder.Services.AddHttpClient("accounting-ai", client => client.Timeout = TimeSpan.FromSeconds(90));
builder.Services.AddSingleton<AccountingAnalyzer>();
builder.Services.AddSingleton<BankTransactionAnalyzer>();
builder.Services.AddHostedService<AccountingAnalysisWorker>();
builder.Services.AddHostedService<BankAiWorker>();
builder.Services.AddHostedService<AgencyNoticeWorker>();
builder.Services.AddDbContext<TaxoraDb>(options => options.UseNpgsql(dbConnection));
builder.Services.AddScoped<IMonthlyCostSource, EfMonthlyCostSource>();
builder.Services.AddScoped<IBankCostSource, EfBankCostSource>();
builder.Services.AddScoped<BankCostOverview>();
builder.Services.AddScoped(sp => new MonthlyCostOverview(sp.GetRequiredService<IMonthlyCostSource>(), TimeProvider.System));
builder.Services.AddSingleton(new OtpHasher(otpSecret!));
builder.Services.AddHttpClient<ResendEmailSender>();
builder.Services.AddHttpClient<AgencyInvitationSender>();
builder.Services.AddHttpClient<AkarnetCloudBrowserClient>(client =>
    client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddHttpClient<LegacyCloudReportReader>(client =>
    client.Timeout = TimeSpan.FromSeconds(45));
if (resendEnabled)
    builder.Services.AddScoped<ILoginEmailSender>(sp => sp.GetRequiredService<ResendEmailSender>());
else
    builder.Services.AddScoped<ILoginEmailSender, DevelopmentEmailSender>();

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

var app = builder.Build();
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

// Apply tracked migrations automatically only in local Development.
// Production deployments must run migrations explicitly after a database backup.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
    await db.Database.MigrateAsync();
}

// Browser collection is retired. Close abandoned collection attempts without
// deleting report history. Deploy only after legacy collection writers are stopped.
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
    var now = DateTimeOffset.UtcNow;
    await db.SyncRuns.Where(x => x.Provider == "akarnet" &&
        (x.State == "queued" || x.State == "awaiting_login" ||
         x.State == "fetching" || x.State == "validating"))
        .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "failed")
            .SetProperty(x => x.FailureCode, "collection_retired")
            .SetProperty(x => x.UpdatedAt, now)
            .SetProperty(x => x.FinishedAt, (DateTimeOffset?)now));
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/auth/config", () => Results.Ok(new { googleEnabled, emailEnabled = true }));
app.MapGet("/api/auth/csrf", (HttpContext http, IAntiforgery antiforgery) =>
{
    http.Response.Headers.CacheControl = "no-store";
    var tokens = antiforgery.GetAndStoreTokens(http);
    return Results.Ok(new { token = tokens.RequestToken });
});
app.MapGet("/api/auth/me", async (HttpContext http, TaxoraDb db) =>
{
    http.Response.Headers.CacheControl = "no-store";
    if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        return Results.Ok(new { authenticated = false });
    var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
    if (user is null) return Results.Ok(new { authenticated = false });
    return Results.Ok(new { authenticated = true, user = new { id = user.Id, email = user.Email, googleLinked = user.GoogleSubject is not null } });
});

app.MapPost("/api/auth/email/start", async (
    EmailStartRequest input, HttpContext http, IAntiforgery antiforgery,
    TaxoraDb db, OtpHasher hasher, ILoginEmailSender sender, CancellationToken ct) =>
{
    if (!await antiforgery.IsRequestValidAsync(http))
        return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });

    var normalized = LoginSupport.NormalizeEmail(input.Email);
    if (normalized is null)
        return Results.BadRequest(new { message = "Ange en giltig e-postadress." });

    var now = DateTimeOffset.UtcNow;
    var recent = await db.EmailLoginCodes.Where(x => x.NormalizedEmail == normalized && x.CreatedAt > now.AddHours(-1))
        .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    // Same response for registered and unregistered addresses; never query account existence here.
    var nextAllowed = now;
    if (recent.Count > 0 && recent[0].CreatedAt.AddSeconds(60) > nextAllowed)
        nextAllowed = recent[0].CreatedAt.AddSeconds(60);
    if (recent.Count >= emailHourlyLimit && recent[emailHourlyLimit - 1].CreatedAt.AddHours(1) > nextAllowed)
        nextAllowed = recent[emailHourlyLimit - 1].CreatedAt.AddHours(1);
    http.Response.Headers.CacheControl = "no-store";
    if (nextAllowed > now)
    {
        var retry = Math.Max(1, (int)Math.Ceiling((nextAllowed - now).TotalSeconds));
        http.Response.Headers["Retry-After"] = retry.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.Json(new { sent = false, retryAfterSeconds = retry, message = "Ingen ny kod skickades. Du kan använda en tidigare kod om den fortfarande är giltig." }, statusCode: 429);
    }

    // Only the newest challenge should remain valid.
    foreach (var oldCode in recent.Where(x => !x.Consumed)) oldCode.Consumed = true;
    var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    var challenge = new EmailLoginCode
    {
        NormalizedEmail = normalized,
        CodeHash = "",
        ExpiresAt = now.AddMinutes(10)
    };
    challenge.CodeHash = hasher.Hash(normalized, code, challenge.Id);
    db.EmailLoginCodes.Add(challenge);
    await db.SaveChangesAsync(ct);

    try { await sender.SendCodeAsync(normalized, code, ct); }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Could not deliver login email");
        db.EmailLoginCodes.Remove(challenge);
        await db.SaveChangesAsync(ct);
        return Results.Problem("Vi kunde inte skicka koden just nu. Försök igen senare.", statusCode: 503);
    }
    return Results.Ok(new { ok = true, sent = true, retryAfterSeconds = 60, message = "Koden har skickats för leverans." });
}).RequireRateLimiting("email-start");

app.MapPost("/api/auth/email/verify", async (
    EmailVerifyRequest input, HttpContext http, IAntiforgery antiforgery,
    TaxoraDb db, OtpHasher hasher, CancellationToken ct) =>
{
    if (!await antiforgery.IsRequestValidAsync(http))
        return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });
    var normalized = LoginSupport.NormalizeEmail(input.Email);
    if (normalized is null || input.Code is null || input.Code.Length != 6 || !input.Code.All(char.IsDigit))
        return Results.BadRequest(new { message = "Felaktig eller utgången kod." });

    var challenge = await db.EmailLoginCodes
        .Where(x => x.NormalizedEmail == normalized && !x.Consumed)
        .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
    if (challenge is null || challenge.ExpiresAt < DateTimeOffset.UtcNow || challenge.FailedAttempts >= 5)
        return Results.BadRequest(new { message = "Felaktig eller utgången kod. Begär en ny kod." });

    if (!hasher.IsValid(challenge.CodeHash, normalized, input.Code, challenge.Id))
    {
        challenge.FailedAttempts++;
        await db.SaveChangesAsync(ct);
        return Results.BadRequest(new { message = "Felaktig eller utgången kod." });
    }

    challenge.Consumed = true;
    var user = await db.Users.FirstOrDefaultAsync(x => x.NormalizedEmail == normalized, ct);
    if (user is null)
    {
        user = new TaxoraUser { Email = input.Email.Trim(), NormalizedEmail = normalized };
        db.Users.Add(user);
    }
    await db.SaveChangesAsync(ct);
    var principal = LoginSupport.PrincipalFor(user);
    if (principal.Identity is ClaimsIdentity emailIdentity)
    {
        emailIdentity.AddClaim(new Claim(AdminSession.LoginNonce, Guid.NewGuid().ToString()));
        emailIdentity.AddClaim(new Claim(AdminSession.LoginAt, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
    await http.SignOutAsync(AdminSession.Scheme);
    await http.SignInAsync(LocalCookie, principal,
        new AuthenticationProperties { IsPersistent = true });
    return Results.Ok(new { authenticated = true, user = new { id = user.Id, email = user.Email, googleLinked = user.GoogleSubject is not null } });
}).RequireRateLimiting("email-verify");

app.MapPost("/api/auth/logout", async (HttpContext http, IAntiforgery antiforgery) =>
{
    if (!await antiforgery.IsRequestValidAsync(http))
        return Results.BadRequest(new { message = "Sidan behöver uppdateras. Försök igen." });
    await http.SignOutAsync(AdminSession.Scheme);
    await http.SignOutAsync(LocalCookie);
    return Results.Ok(new { ok = true });
});

app.MapGet("/api/auth/google/start", () =>
    googleEnabled
        ? Results.Challenge(new AuthenticationProperties { RedirectUri = "/api/auth/google/complete" },
            authenticationSchemes: new[] { GoogleDefaults.AuthenticationScheme })
        : Results.Redirect($"{frontendBase}/?auth=google-unavailable"));

app.MapGet("/api/auth/google/complete", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
{
    var external = await http.AuthenticateAsync(ExternalCookie);
    if (!external.Succeeded || external.Principal is null)
        return Results.Redirect($"{frontendBase}/?auth=google-failed");

    var email = external.Principal.FindFirstValue(ClaimTypes.Email);
    var normalized = LoginSupport.NormalizeEmail(email);
    var googleSubject = external.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
    var verified = external.Principal.HasClaim("taxora:google_email_verified", "true");
    await http.SignOutAsync(ExternalCookie);
    if (!verified || normalized is null || string.IsNullOrEmpty(googleSubject))
        return Results.Redirect($"{frontendBase}/?auth=google-unverified");

    var user = await db.Users.FirstOrDefaultAsync(x => x.GoogleSubject == googleSubject, ct);
    if (user is null)
    {
        // Do NOT automatically merge by email: it requires explicit proof/account linking.
        if (await db.Users.AnyAsync(x => x.NormalizedEmail == normalized, ct))
            return Results.Redirect($"{frontendBase}/?auth=google-link-required");
        user = new TaxoraUser
        {
            Email = email!.Trim(),
            NormalizedEmail = normalized,
            GoogleSubject = googleSubject
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
    }
    await http.SignInAsync(LocalCookie, LoginSupport.PrincipalFor(user),
        new AuthenticationProperties { IsPersistent = true });
    return Results.Redirect($"{frontendBase}/portal");
});


// A user who first signed in by email can explicitly connect Google later.
app.MapGet("/api/auth/google/link", (HttpContext http) =>
{
    if (!googleEnabled) return Results.Redirect($"{frontendBase}/portal?link=unavailable");
    if (http.User.Identity?.IsAuthenticated != true)
        return Results.Redirect($"{frontendBase}/?auth=login-required");
    return Results.Challenge(
        new AuthenticationProperties { RedirectUri = "/api/auth/google/link-complete" },
        authenticationSchemes: new[] { GoogleDefaults.AuthenticationScheme });
});

app.MapGet("/api/auth/google/link-complete", async (HttpContext http, TaxoraDb db, CancellationToken ct) =>
{
    var external = await http.AuthenticateAsync(ExternalCookie);
    await http.SignOutAsync(ExternalCookie);
    if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
        !external.Succeeded || external.Principal is null)
        return Results.Redirect($"{frontendBase}/portal?link=expired");

    var normalized = LoginSupport.NormalizeEmail(external.Principal.FindFirstValue(ClaimTypes.Email));
    var googleSubject = external.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
    if (normalized is null || string.IsNullOrWhiteSpace(googleSubject) ||
        !external.Principal.HasClaim("taxora:google_email_verified", "true"))
        return Results.Redirect($"{frontendBase}/portal?link=unverified");

    var user = await db.Users.FindAsync(new object[] { userId }, ct);
    if (user is null || user.NormalizedEmail != normalized ||
        await db.Users.AnyAsync(x => x.GoogleSubject == googleSubject && x.Id != userId, ct))
        return Results.Redirect($"{frontendBase}/portal?link=email-mismatch");

    user.GoogleSubject = googleSubject;
    await db.SaveChangesAsync(ct);
    return Results.Redirect($"{frontendBase}/portal?link=success");
});

app.MapConnectionEndpoints();
app.MapAgencyEndpoints();
app.MapPushEndpoints();
app.MapAgencyNoticeEndpoints();
app.MapAgencyDocumentEndpoints();
app.MapProfileAndCenterEndpoints();
app.MapAccountingDocumentEndpoints();
app.MapBusinessLoanEndpoints();
app.MapBusinessVehicleEndpoints();
app.MapBankImportEndpoints();
app.MapAdminSession();
app.MapAdminEndpoints();

app.MapFallbackToFile("index.html");

app.Run();
