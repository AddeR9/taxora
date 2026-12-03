using Taxora.Api.Accounting;

namespace Taxora.Application.Documents;

// The source is scoped to an authorized organization by the caller and adapter.
// It must signal overflow rather than return a partial snapshot.
public interface IMonthlyCostSource
{
    Task<MonthlyCostSourceResult> ReadAsync(Guid organizationId, DateOnly start,
        DateOnly endExclusive, int maximumDocuments, CancellationToken ct);
}

public sealed record MonthlyCostInput(DateOnly Period, MonthlyCostDocument Document);
public sealed record MonthlyCostSourceResult(bool LimitExceeded, IReadOnlyList<MonthlyCostInput> Documents);
public sealed record MonthlyCostDocumentStamp(Guid Id, Guid Revision, string AnalysisState, string Status);
public sealed record MonthlyCostMonth(string Month, MonthlyCostSummary Summary,
    IReadOnlyList<MonthlyCostDocumentStamp> Documents);
public enum MonthlyCostOverviewError { None, InvalidYear, DocumentSummaryLimit }
public sealed record MonthlyCostOverviewResult(MonthlyCostOverviewError Error, IReadOnlyList<MonthlyCostMonth> Months);

public sealed class MonthlyCostOverview(IMonthlyCostSource source, TimeProvider clock)
{
    public const int MaximumDocuments = 10000;

    public async Task<MonthlyCostOverviewResult> ExecuteAsync(Guid organizationId, int year, CancellationToken ct)
    {
        if (year < 2000 || year > clock.GetUtcNow().Year + 1)
            return new(MonthlyCostOverviewError.InvalidYear, []);

        var start = new DateOnly(year, 1, 1);
        var end = start.AddYears(1);
        var snapshot = await source.ReadAsync(organizationId, start, end, MaximumDocuments, ct);
        if (snapshot.LimitExceeded || snapshot.Documents.Count > MaximumDocuments)
            return new(MonthlyCostOverviewError.DocumentSummaryLimit, []);

        var byMonth = snapshot.Documents.ToLookup(row => row.Period.Month);
        var months = Enumerable.Range(1, 12).Select(month =>
        {
            var documents = byMonth[month].Select(row => row.Document).ToArray();
            return new MonthlyCostMonth(
                $"{year:D4}-{month:D2}",
                MonthlyCostPolicy.Calculate(documents),
                documents.Select(d => new MonthlyCostDocumentStamp(d.Id, d.Revision, d.AnalysisState, d.Status)).ToArray());
        }).ToArray();

        return new(MonthlyCostOverviewError.None, months);
    }
}
