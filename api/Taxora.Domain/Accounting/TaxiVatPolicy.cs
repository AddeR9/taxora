using Taxora.Api.Accounting;

namespace Taxora.Domain.Accounting;

public enum TaxiVatCostKind
{
    Unknown, VehicleOperating, OrdinaryBusiness, InsurancePremium, VehicleTax,
    VehicleRental, VehicleAcquisition, ForeignOrReverseCharge, InsuranceOrTaxHint
}
public enum TaxiVatState { NeedsEvidence, Assessed, Conflict, OutsidePilot }
public enum TaxiVatIssue
{
    InvalidAmount, CostNature, SourceDocument, DomesticTreatment, VatEntitlement,
    BusinessUse, VehicleStatus, TaxiRentalUse, SpecialTreatment, UnexpectedVat
}

// These inputs are established tax facts, not an AI classification or an
// authority token. Unknown remains null/Unknown. A future adapter must bind
// them to the exact document revision, vehicle and applicable tax period.
public sealed record TaxiVatFacts(TaxiVatCostKind Kind, decimal Gross, decimal? StatedVat,
    bool? SourceVerified = null, bool? DomesticTreatmentVerified = null,
    bool? VatEntitlementVerified = null, bool? BusinessUseVerified = null,
    bool? VehicleAssetOrRentedForTaxableActivity = null, bool? TaxableTaxiRentalVerified = null);

public sealed record TaxiVatAssessment(TaxiVatState State, IReadOnlyList<TaxiVatIssue> Issues,
    decimal? DeductibleVat = null);

// Read-only VAT assessment. No posting authorization or synthetic tax.
// References: Skatteverket Bilar och moms; Köp varor eller tjänster till
// företaget; Momssatser och undantag från moms. Reviewed 2026-12-13.
public static class TaxiVatPolicy
{
    public const string RuleVersion = "taxi-vat-v1";

    // Account hints are only routing hints. In particular 5612 can contain
    // different types of charges and 5615 is not proof of operating rental.
    public static TaxiVatCostKind FromAccountHint(string? account) => account switch
    {
        "5611" or "5613" => TaxiVatCostKind.VehicleOperating,
        "5612" => TaxiVatCostKind.InsuranceOrTaxHint,
        "5615" => TaxiVatCostKind.VehicleRental,
        "6212" or "6530" => TaxiVatCostKind.OrdinaryBusiness,
        _ => TaxiVatCostKind.Unknown
    };

    public static TaxiVatAssessment Assess(TaxiVatFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!Enum.IsDefined(facts.Kind) || !ExpensePostingPolicy.IsValidMoney(facts.Gross) ||
            facts.Gross <= 0m || facts.StatedVat is decimal amount &&
            (!ExpensePostingPolicy.IsValidMoney(amount) || amount >= facts.Gross))
            return Result(TaxiVatState.Conflict,TaxiVatIssue.InvalidAmount);
        if (facts.Kind is TaxiVatCostKind.VehicleAcquisition or TaxiVatCostKind.ForeignOrReverseCharge ||
            facts.DomesticTreatmentVerified == false)
            return Result(TaxiVatState.OutsidePilot,TaxiVatIssue.SpecialTreatment);
        if (facts.Kind is TaxiVatCostKind.Unknown or TaxiVatCostKind.InsuranceOrTaxHint)
            return Result(TaxiVatState.NeedsEvidence,TaxiVatIssue.CostNature);
        if (facts.StatedVat is decimal vat && vat > 0m &&
            facts.Kind is (TaxiVatCostKind.InsurancePremium or TaxiVatCostKind.VehicleTax))
            return Result(TaxiVatState.Conflict,TaxiVatIssue.UnexpectedVat);

        var missing = new List<TaxiVatIssue>();
        if (facts.SourceVerified != true || facts.StatedVat is null)
            missing.Add(TaxiVatIssue.SourceDocument);
        if (facts.DomesticTreatmentVerified != true)
            missing.Add(TaxiVatIssue.DomesticTreatment);
        if (missing.Count != 0)
            return new(TaxiVatState.NeedsEvidence,missing.AsReadOnly());

        // Zero is a known source amount only when supported by a verified
        // source and domestic treatment. Never calculate VAT from gross.
        // This does not establish that the expense itself is deductible.
        if (facts.StatedVat == 0m)
            return new(TaxiVatState.Assessed,Array.Empty<TaxiVatIssue>(),0m);

        // A VAT registration alone does not establish entitlement for a
        // particular purchase; a negative or unknown fact is not silently
        // converted to zero (special exemptions/adjustments need review).
        if (facts.VatEntitlementVerified != true)
            missing.Add(TaxiVatIssue.VatEntitlement);
        if (facts.BusinessUseVerified != true)
            missing.Add(TaxiVatIssue.BusinessUse);
        if (facts.Kind == TaxiVatCostKind.VehicleOperating &&
            facts.VehicleAssetOrRentedForTaxableActivity != true)
            missing.Add(TaxiVatIssue.VehicleStatus);
        if (facts.Kind == TaxiVatCostKind.VehicleRental && facts.TaxableTaxiRentalVerified != true)
            missing.Add(TaxiVatIssue.TaxiRentalUse);
        if (missing.Count != 0)
            return new(TaxiVatState.NeedsEvidence,missing.AsReadOnly());

        return new(TaxiVatState.Assessed,Array.Empty<TaxiVatIssue>(),facts.StatedVat);
    }

    private static TaxiVatAssessment Result(TaxiVatState state,TaxiVatIssue issue) =>
        new(state,Array.AsReadOnly(new[]{issue}));
}
