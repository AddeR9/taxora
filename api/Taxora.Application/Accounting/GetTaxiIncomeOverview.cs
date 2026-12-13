using Taxora.Domain.Accounting;

namespace Taxora.Application.Accounting;

public sealed record TaxiIncomeOverviewRequest(Guid OrganizationId, Guid ActorId, DateOnly Month);
public enum TaxiIncomeOverviewError { None, InvalidRequest, NotAuthorized, TooManySources }
public enum TaxiIncomeHistory { None, JournalEntryExists, ReversalExists, ReplacementExists, LegacyOrConflicting }

public sealed record TaxiIncomeSource(Guid ReportId, TaxiIncomeProvider? Provider,
    TaxiIncomeReport? Report, TaxiIncomeHistory History = TaxiIncomeHistory.None);

public sealed record TaxiIncomeSourcesResult(TaxiIncomeOverviewError Error,
    IReadOnlyList<TaxiIncomeSource>? Sources = null);
public interface ITaxiIncomeOverviewSource
{
    Task<TaxiIncomeSourcesResult> ReadAsync(TaxiIncomeOverviewRequest request, CancellationToken ct);
}

public sealed record TaxiIncomeOverviewItem(Guid ReportId, string Provider, string State,
    decimal? ReportedGross);
public sealed record TaxiIncomeOverview(IReadOnlyList<TaxiIncomeOverviewItem> Items, bool PossibleOverlap);
public sealed record TaxiIncomeOverviewResult(TaxiIncomeOverviewError Error, TaxiIncomeOverview? Overview = null);

public sealed class GetTaxiIncomeOverview(ITaxiIncomeOverviewSource source)
{
    public async Task<TaxiIncomeOverviewResult> ExecuteAsync(TaxiIncomeOverviewRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OrganizationId == Guid.Empty || request.ActorId == Guid.Empty ||
            request.Month == default || request.Month.Day != 1)
            return new(TaxiIncomeOverviewError.InvalidRequest);
        var result = await source.ReadAsync(request, ct);
        if (result.Error != TaxiIncomeOverviewError.None) return new(result.Error);
        if (result.Sources is null || result.Sources.Any(s => s.ReportId == Guid.Empty ||
            (s.Report is { } report && (report.Origin.OrganizationId != request.OrganizationId ||
            report.Origin.ReportId != s.ReportId || report.Month != request.Month || report.Provider != s.Provider))))
            return new(TaxiIncomeOverviewError.InvalidRequest);
        return new(TaxiIncomeOverviewError.None, Project(result.Sources));
    }

    // Same-provider duplicates and cross-provider overlaps are equally unresolved
    // without evidence. Never sum them or infer coverage from equal amounts.
    // Even a single monthly report is not an established payment.
    public static TaxiIncomeOverview Project(IReadOnlyList<TaxiIncomeSource> sources)
    {
        var overlap = sources.Count > 1;
        var items = sources.Select(s => new TaxiIncomeOverviewItem(s.ReportId,
            s.Provider switch { TaxiIncomeProvider.Akarnet => "akarnet", TaxiIncomeProvider.Uber => "uber",
                TaxiIncomeProvider.Bolt => "bolt", _ => "unknown" },
            s.History switch
            {
                TaxiIncomeHistory.JournalEntryExists => "journal_history",
                TaxiIncomeHistory.ReversalExists => "reversal_history",
                TaxiIncomeHistory.ReplacementExists => "replacement_history",
                TaxiIncomeHistory.LegacyOrConflicting => "legacy_review",
                _ when s.Report is null => "source_review",
                _ when overlap => "overlap_review",
                _ when s.Provider is TaxiIncomeProvider.Uber or TaxiIncomeProvider.Bolt => "provider_evidence_missing",
                _ => "payment_pending"
            }, s.Report?.Amounts.GrossFare)).ToArray();
        return new(Array.AsReadOnly(items), overlap);
    }
}
