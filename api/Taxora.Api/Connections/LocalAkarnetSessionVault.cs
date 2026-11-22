using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Taxora.Api.Connections;

/// <summary>
/// Development-only credential vault for Playwright storageState. Each company
/// gets a separate DataProtection purpose and encrypted file. The browser
/// never receives an encryption key, and React never sees any session state.
/// This vault is NOT a production SaaS secret-storage solution.
/// </summary>
public sealed class LocalAkarnetSessionVault(
    IDataProtectionProvider protection, IWebHostEnvironment environment)
{
    private readonly IDataProtectionProvider _protection = protection;

    private string Folder
    {
        get
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("development_only");
            DirectoryInfo? root = new(environment.ContentRootPath);
            while (root is not null &&
                !Directory.Exists(Path.Combine(root.FullName, "integrations", "akarnet")))
                root = root.Parent;
            if (root is null) throw new InvalidOperationException("bridge_path_missing");
            return Path.Combine(root.FullName, ".local", "akarnet", "secure-sessions");
        }
    }

    private string FileFor(Guid organizationId) =>
        Path.Combine(Folder, organizationId.ToString("N") + ".encrypted");

    private IDataProtector Protector(Guid organizationId) =>
        _protection.CreateProtector("Taxora", "LocalAkarnet", "StorageState", "v1",
            organizationId.ToString("N"));

    public bool HasSavedSession(Guid organizationId) =>
        File.Exists(FileFor(organizationId));

    public string? TryLoad(Guid organizationId)
    {
        var file = FileFor(organizationId);
        if (!File.Exists(file)) return null;
        try
        {
            var bytes = Protector(organizationId).Unprotect(File.ReadAllBytes(file));
            var json = Encoding.UTF8.GetString(bytes);
            using var _ = JsonDocument.Parse(json);
            CryptographicOperations.ZeroMemory(bytes);
            return json;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            // Do not reveal or automatically replace a possibly corrupted credential.
            return null;
        }
    }

    public void Save(Guid organizationId, JsonElement rawState)
    {
        if (rawState.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("invalid_storage_state");
        if (!rawState.TryGetProperty("cookies", out var cookies) ||
            cookies.ValueKind != JsonValueKind.Array ||
            !rawState.TryGetProperty("origins", out var origins) ||
            origins.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("invalid_storage_state");

        // The worker already filters to the official origin. Refuse other
        // domains at the server boundary too, to avoid storing third-party cookies.
        foreach (var cookie in cookies.EnumerateArray())
        {
            if (!cookie.TryGetProperty("domain", out var domainProp))
                throw new InvalidOperationException("invalid_storage_state");
            var domain = (domainProp.GetString() ?? "").TrimStart('.').ToLowerInvariant();
            if (domain != "akarnet.se" && !domain.EndsWith(".akarnet.se"))
                throw new InvalidOperationException("invalid_storage_state");
        }
        foreach (var origin in origins.EnumerateArray())
        {
            if (!origin.TryGetProperty("origin", out var value) ||
                !Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" ||
                (uri.Host != "akarnet.se" && !uri.Host.EndsWith(".akarnet.se")))
                throw new InvalidOperationException("invalid_storage_state");
        }

        var state = rawState.GetRawText();
        if (Encoding.UTF8.GetByteCount(state) > 512 * 1024)
            throw new InvalidOperationException("invalid_storage_state");

        Directory.CreateDirectory(Folder);
        var plaintext = Encoding.UTF8.GetBytes(state);
        try
        {
            var ciphertext = Protector(organizationId).Protect(plaintext);
            var file = FileFor(organizationId);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, ciphertext);
                File.Move(temp, file, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                CryptographicOperations.ZeroMemory(ciphertext);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public void Revoke(Guid organizationId)
    {
        var file = FileFor(organizationId);
        if (File.Exists(file)) File.Delete(file);
    }
}
