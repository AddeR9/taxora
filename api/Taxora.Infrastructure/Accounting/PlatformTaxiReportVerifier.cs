using System.Security.Cryptography;
using System.Text.Json;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Accounting;

public enum PlatformReportVerificationState { VerifiedReportOnly, InvalidMetadata, IntegrityMismatch, ParseMismatch, UnsupportedReport }
public sealed record PlatformReportVerificationResult(PlatformReportVerificationState State, TaxiIncomeReport? Report = null);

// Verifies original bytes against the immutable upload metadata and re-parses
// using the real production parser. A valid monthly summary still establishes
// NO payment event, settlement ID, independently verified reference or tax treatment.
public static class PlatformTaxiReportVerifier
{
    public const int MaxBytes = 25 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public static PlatformReportVerificationResult Verify(TaxiIncomeReportOrigin origin, TaxiIncomeProvider provider,
        DateOnly month, byte[] bytes, long expectedLength, string expectedSha256, string cachedJson)
    {
        if(origin is null || origin.OrganizationId==Guid.Empty || origin.ReportId==Guid.Empty || origin.SourceRevision==Guid.Empty ||
            provider is not (TaxiIncomeProvider.Uber or TaxiIncomeProvider.Bolt) || month==default || month.Day!=1 ||
            bytes is null || expectedLength is <=0 or >MaxBytes ||
            expectedSha256 is not {Length:64} || !expectedSha256.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(cachedJson))
            return new(PlatformReportVerificationState.InvalidMetadata);
        if(bytes.LongLength!=expectedLength ||
            !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),expectedSha256,StringComparison.OrdinalIgnoreCase))
            return new(PlatformReportVerificationState.IntegrityMismatch);
        IncomeStatement? cached;
        try
        {
            using var json=JsonDocument.Parse(cachedJson);
            var root=json.RootElement;
            if(root.ValueKind!=JsonValueKind.Object ||
                !new[]{"grossFare","reportedVat","platformFee"}.All(k=>root.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.Number))
                return new(PlatformReportVerificationState.ParseMismatch);
            cached=root.Deserialize<IncomeStatement>(JsonOptions);
        }
        catch(JsonException) { return new(PlatformReportVerificationState.ParseMismatch); }
        var parsed=IncomePdfReader.Read(bytes);
        if(!parsed.Recognized || parsed.Statement is not { } statement || cached!=statement)
            return new(PlatformReportVerificationState.ParseMismatch);
        var result=TaxiIncomeReportPolicy.FromPlatform(origin,statement);
        return result.Report is { } report && report.Provider==provider && report.Month==month
            ? new(PlatformReportVerificationState.VerifiedReportOnly,report)
            : new(PlatformReportVerificationState.UnsupportedReport);
    }
}
