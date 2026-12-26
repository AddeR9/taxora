using Taxora.Domain.Payments;

namespace Taxora.Domain.Accounting;

public enum TaxiSettlementError { None, InvalidEvidence, UnsupportedTreatment, OverlappingCoverage, Unreconciled }
public sealed record TaxiCoverage(Guid OrganizationId, Guid SourceId, string Source, DateOnly Start, DateOnly End);
public sealed record TaxiPaymentFacts(TaxiCoverage Coverage, DateOnly CollectionDate, decimal GrossFare,
    decimal PassengerCash, decimal PlatformCollected, decimal FeeWithheld, decimal Payout,
    decimal ReportedOutputVat, bool ConfirmedSingleCollectionDate, bool ConfirmedDomesticTaxiOnly,
    bool ConfirmedNoOtherAdjustments);
public sealed record TaxiSettlementBreakdown(DateOnly CollectionDate, decimal GrossRevenue, decimal NetRevenue,
    decimal OutputVat, decimal CashCollected, decimal PlatformCollected, decimal FeeWithheld, decimal Payout);
public sealed record TaxiSettlementResult(TaxiSettlementError Error, TaxiSettlementBreakdown? Breakdown = null);

// Arithmetic and coverage admission for an explicitly established collection.
// Not a report parser, payout date inference, fee VAT decision or ledger posting.
public static class TaxiSettlementPolicy
{
    public static TaxiSettlementResult Assess(TaxiPaymentFacts facts, IReadOnlyCollection<TaxiCoverage> recognized)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(recognized);
        var coverage = facts.Coverage;
        if (!ValidCoverage(coverage) || facts.CollectionDate == default ||
            facts.CollectionDate < coverage.Start || facts.CollectionDate > coverage.End ||
            recognized.Any(r => !ValidCoverage(r) || r.OrganizationId != coverage.OrganizationId))
            return new(TaxiSettlementError.InvalidEvidence);
        if (!facts.ConfirmedSingleCollectionDate || !facts.ConfirmedDomesticTaxiOnly ||
            !facts.ConfirmedNoOtherAdjustments || coverage.Start != coverage.End ||
            coverage.Start != facts.CollectionDate)
            return new(TaxiSettlementError.UnsupportedTreatment);
        // Until ride-level or explicitly verified disjoint coverage exists,
        // block ALL overlaps across providers, including Åkarnet vs app reports.
        if (recognized.Any(r => r.SourceId == coverage.SourceId ||
            (r.Start <= coverage.End && coverage.Start <= r.End)))
            return new(TaxiSettlementError.OverlappingCoverage);
        if (new[] { facts.GrossFare, facts.PassengerCash, facts.PlatformCollected, facts.FeeWithheld,
                facts.Payout, facts.ReportedOutputVat }.Any(v => v < 0m || v > SekAmount.Maximum || decimal.Round(v, 2) != v) ||
            facts.GrossFare <= 0m || facts.ReportedOutputVat >= facts.GrossFare)
            return new(TaxiSettlementError.InvalidEvidence);
        if (facts.PassengerCash + facts.PlatformCollected != facts.GrossFare ||
            facts.FeeWithheld + facts.Payout != facts.PlatformCollected)
            return new(TaxiSettlementError.Unreconciled);
        // Strict first path: 6% inclusive VAT on domestic passenger fare only.
        // Differences (including rounding by trip), tips, bonuses, credits or
        // cross-border/fee VAT are not guessed or treated as zero.
        var expectedVat = decimal.Round(facts.GrossFare * 6m / 106m, 2, MidpointRounding.AwayFromZero);
        if (facts.ReportedOutputVat != expectedVat)
            return new(TaxiSettlementError.UnsupportedTreatment);
        return new(TaxiSettlementError.None, new(facts.CollectionDate, facts.GrossFare,
            facts.GrossFare - facts.ReportedOutputVat, facts.ReportedOutputVat,
            facts.PassengerCash, facts.PlatformCollected, facts.FeeWithheld, facts.Payout));
    }

    private static bool ValidCoverage(TaxiCoverage? coverage) =>
        coverage is not null && coverage.OrganizationId != Guid.Empty && coverage.SourceId != Guid.Empty &&
        TaxiIncomeSources.FindKey(coverage.Source) is not null && coverage.Start != default && coverage.End >= coverage.Start;
}
