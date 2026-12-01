namespace Taxora.Api.Accounting;

// Preliminary document outlay only, not a journal entry, paid amount or tax deduction.
public sealed record CostAllocationAmounts(decimal BusinessAmount, decimal PrivateAmount);
public sealed record DocumentCostInput(Guid Revision, string Kind, string Status, string AnalysisState,
    string? Currency, decimal? Gross, bool HasIncomeStatement, bool ExpenseCandidate,
    bool HasAllocation, CostAllocationAmounts? Allocation,
    LoanBreakdown? Financing, bool FinancingConfirmed,
    bool HasLease, LeaseBreakdown? Lease, bool LeaseConfirmed);
public sealed record DocumentCostResult(Guid Revision, bool IsCost, bool IsPrivate, bool IsFinancing,
    bool IsLease, CostAllocationAmounts? Allocation, decimal? FinancingCost, decimal? LeaseCost,
    decimal? Amount);

public static class DocumentCostPolicy
{
    // Match the existing browser safe-integer cents range during migration.
    private const decimal MaximumCents = 9007199254740991m;
    private static decimal? Cents(decimal? amount)
    {
        if (amount is not decimal value || Math.Abs(value) > MaximumCents / 100m + 1m) return null;
        var cents = decimal.Floor(value * 100m + 0.5m);
        return Math.Abs(cents) <= MaximumCents ? cents : null;
    }
    private static bool Safe(decimal amount) => Math.Abs(amount) <= MaximumCents;

    public static DocumentCostResult Evaluate(DocumentCostInput d)
    {
        bool eligible = d.Kind is ("receipt" or "invoice") && !d.HasIncomeStatement &&
            d.AnalysisState is not ("queued" or "processing" or "failed" or "manual_akarnet" or "income_review") &&
            d.Status != "excluded";
        bool sortedSek = eligible && d.AnalysisState == "sorted" && d.Currency == "SEK";
        var gross = Cents(d.Gross);
        CostAllocationAmounts? allocation = null;
        if (sortedSek && d.Allocation is { } a && gross is > 0m &&
            Cents(a.BusinessAmount) is decimal business && Cents(a.PrivateAmount) is decimal privatePart &&
            business >= 0m && privatePart >= 0m && Safe(business + privatePart) && business + privatePart == gross)
            allocation = new(business / 100m, privatePart / 100m);

        bool financing = sortedSek && d.Kind == "invoice" && d.Financing is not null;
        decimal? financingCost = null;
        if (financing && d.FinancingConfirmed && d.Financing is { } f &&
            Cents(f.Principal) is decimal principal && Cents(f.Interest) is decimal interest &&
            Cents(f.Fees) is decimal fees && Cents(f.Rounding) is decimal rounding &&
            Cents(f.Total) is decimal total && Cents(f.CostAmount) is decimal cost &&
            principal > 0m && interest >= 0m && fees >= 0m && Math.Abs(rounding) <= 20000m && cost >= 0m &&
            Safe(principal + cost) && Safe(interest + fees + rounding) &&
            principal + cost == total && interest + fees + rounding == cost && total == gross)
            financingCost = cost / 100m;

        bool lease = eligible && d.HasLease;
        decimal? leaseCost = null;
        if (lease && sortedSek && d.Kind == "invoice" && d.LeaseConfirmed && d.Lease is { } l &&
            Cents(l.PeriodicAmount) is decimal periodic && Cents(l.Fees) is decimal leaseFees &&
            Cents(l.Rounding) is decimal leaseRounding && Cents(l.Total) is decimal leaseTotal &&
            periodic > 0m && leaseFees >= 0m && leaseTotal > 0m &&
            Safe(periodic + leaseFees + leaseRounding) && periodic + leaseFees + leaseRounding == leaseTotal && leaseTotal == gross)
            leaseCost = leaseTotal / 100m;

        bool isPrivate = !d.HasLease && d.Financing is null && allocation?.BusinessAmount == 0m;
        bool isCost = eligible && (d.HasLease ? leaseCost is not null :
            d.Financing is not null ? financingCost is not null :
            d.HasAllocation ? allocation?.BusinessAmount > 0m : d.ExpenseCandidate);
        decimal? amount = isCost && d.Currency == "SEK"
            ? Cents(leaseCost ?? financingCost ?? allocation?.BusinessAmount ?? d.Gross) / 100m : null;
        return new(d.Revision, isCost, isPrivate, financing, lease, allocation, financingCost, leaseCost, amount);
    }
}
