using System.Text.Json.Serialization;
namespace Taxora.Api.Accounting;

// Extracted evidence, never a verified account or a measured balance.
public sealed record LoanIdentityReading(
    [property:JsonPropertyName("contract_suffix")] string? ContractSuffix,
    [property:JsonPropertyName("vehicle_model")] string? VehicleModel,
    [property:JsonPropertyName("vehicle_registration")] string? VehicleRegistration,
    [property:JsonPropertyName("reported_balance")] decimal? ReportedBalance,
    [property:JsonPropertyName("balance_basis")] string? BalanceBasis);

public sealed record LoanIdentity(string ContractSuffix,string? VehicleModel,string? VehicleRegistration,
    decimal? ReportedBalance,string? BalanceBasis);

public sealed record LoanRegistrationProposal(string Label,string Lender,string ReferenceSuffix,
    string? VehicleModel,string? VehicleRegistration,decimal? ReportedBalance,string? BalanceBasis);

public sealed record LoanMatchCandidate(Guid Id,Guid Revision,string Label,string Lender,string? ReferenceSuffix,
    bool Archived,string? VehicleRegistration,string? VehicleModel);
public sealed record LoanMatchResult(string State,LoanMatchCandidate? Candidate = null);

public static class LoanRegistrationRules
{
    private static string? Clean(string? value,int limit)
    {
        var s=value?.Trim();
        return string.IsNullOrWhiteSpace(s)||s.Length>limit||s.Any(char.IsControl)?null:s;
    }
    public static LoanIdentity? Extract(LoanIdentityReading? reading,InvoiceLineAssessment? lines,decimal? gross)
    {
        if(reading?.ContractSuffix is not {Length:4} suffix||suffix.Any(c=>c is < '0' or > '9')||
            gross is not decimal total||LoanPostingPreview.Breakdown(lines,total) is null)return null;
        var model=Clean(reading.VehicleModel,60);
        var registration=reading.VehicleRegistration?.Trim().Replace(" ","").ToUpperInvariant();
        if(registration is null||!System.Text.RegularExpressions.Regex.IsMatch(registration,@"^[A-Z]{3}[0-9]{2}[0-9A-Z]$"))registration=null;
        var basis=reading.BalanceBasis is "after_payment" or "before_payment" or "unspecified"?reading.BalanceBasis:null;
        var balance=reading.ReportedBalance is decimal b&&b>=0&&b<=9999999999999999m&&decimal.Round(b,2)==b&&basis!=null?reading.ReportedBalance:null;
        return new(suffix,model,registration,balance,balance is null?null:basis);
    }
    // Only propose; the owner must compare the original agreement before binding.
    public static LoanMatchResult Match(LoanRegistrationProposal? proposal,IEnumerable<LoanMatchCandidate> candidates)
    {
        if(proposal is null)return new("unavailable");
        var possible=candidates.Where(c=>string.Equals(c.Lender.Trim(),proposal.Lender.Trim(),StringComparison.OrdinalIgnoreCase) &&
            (c.ReferenceSuffix==proposal.ReferenceSuffix || c.ReferenceSuffix==null)).ToArray();
        if(possible.Length==0)return new("new");
        if(possible.Length!=1)return new("review");
        var match=possible[0];
        if(match.Archived||match.ReferenceSuffix!=proposal.ReferenceSuffix)return new("review");
        if(match.VehicleRegistration!=null&&proposal.VehicleRegistration!=null&&
            !string.Equals(match.VehicleRegistration,proposal.VehicleRegistration,StringComparison.OrdinalIgnoreCase))return new("review");
        if(match.VehicleModel!=null&&proposal.VehicleModel!=null&&
            !string.Equals(match.VehicleModel,proposal.VehicleModel,StringComparison.OrdinalIgnoreCase))return new("review");
        return new("match",match);
    }

    public static LoanRegistrationProposal? Propose(string? lender,LoanIdentity? identity)
    {
        var clean=Clean(lender,160);
        if(clean is null||identity is null||identity.ContractSuffix is not {Length:4} suffix||suffix.Any(c=>c is < '0' or > '9'))return null;
        // A deterministic lender + suffix label protects concurrent registration of the same proposal.
        // A suffix is not unique proof of identity. Never automatically attach a second invoice.
        var prefix=clean.Length>85?clean[..85].TrimEnd():clean;
        var label=prefix+" · "+suffix;
        if(label.ToUpperInvariant().Length>100)return null;
        return new(label,clean,suffix,identity.VehicleModel,identity.VehicleRegistration,identity.ReportedBalance,identity.BalanceBasis);
    }
}
