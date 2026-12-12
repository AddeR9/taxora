namespace Taxora.Application.Banking;

// Existing preliminary bank review totals, not posted expenses or journal entries.
public sealed record BankMonthCount(int Year, int Month, int Count);
public sealed record BankMonthAmount(int Year, int Month, int Count, decimal Amount);
public sealed record BankSourceMonth(int Year,int Month,string BankSource,int TransactionCount,int ConfirmedCount,
    decimal ConfirmedAmount,int LinkedCount,decimal LinkedAmount);
public sealed record BankSourceSummary(string BankSource,int TransactionCount,int ConfirmedCount,decimal ConfirmedAmount,int LinkedCount,decimal LinkedAmount);
public sealed record BankCostFacts(IReadOnlyList<BankMonthCount> Transactions,
    IReadOnlyList<BankMonthAmount> Confirmed, IReadOnlyList<BankMonthAmount> Linked,
    IReadOnlyList<BankSourceMonth>? Sources = null);
public sealed record BankCostMonth(string Month, int TransactionCount, int ConfirmedCount,
    decimal ConfirmedAmount, int LinkedCount, decimal LinkedAmount,
    IReadOnlyList<BankSourceSummary>? Banks = null);

public interface IBankCostSource
{
    Task<BankCostFacts> ReadAsync(Guid organizationId, CancellationToken ct);
}

public sealed class BankCostOverview(IBankCostSource source)
{
    public async Task<IReadOnlyList<BankCostMonth>> ExecuteAsync(Guid organizationId, CancellationToken ct)
    {
        var facts = await source.ReadAsync(organizationId, ct);
        var confirmed = facts.Confirmed.ToDictionary(x => (x.Year, x.Month));
        var linked = facts.Linked.ToDictionary(x => (x.Year, x.Month));
        var sources=(facts.Sources??[]).ToLookup(x=>(x.Year,x.Month));
        return facts.Transactions.OrderByDescending(x => x.Year).ThenByDescending(x => x.Month)
            .Select(month =>
            {
                var total = confirmed.GetValueOrDefault((month.Year, month.Month));
                var matched = linked.GetValueOrDefault((month.Year, month.Month));
                return new BankCostMonth($"{month.Year:D4}-{month.Month:D2}", month.Count,
                    total?.Count ?? 0, total?.Amount ?? 0m, matched?.Count ?? 0, matched?.Amount ?? 0m,
                    facts.Sources is null ? null : sources[(month.Year,month.Month)].OrderBy(x=>x.BankSource)
                        .Select(x=>new BankSourceSummary(x.BankSource,x.TransactionCount,x.ConfirmedCount,x.ConfirmedAmount,x.LinkedCount,x.LinkedAmount)).ToArray());
            }).ToArray();
    }
}
