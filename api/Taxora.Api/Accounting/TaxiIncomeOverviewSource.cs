using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Connections;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

namespace Taxora.Api.Accounting;

// Åkarnet's checksum-verified reader still lives in API. This adapter reuses it
// without pulling API dependencies into Application/Domain. All reads are scoped
// to one organization and are advisory only, never admission facts for a writer.
public sealed class TaxiIncomeOverviewSource(TaxoraDb db, IWebHostEnvironment env,
    LegacyCloudReportReader legacyReader, IAccountingObjectStore store) : ITaxiIncomeOverviewSource
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int MaxSources = 50;

    public async Task<TaxiIncomeSourcesResult> ReadAsync(TaxiIncomeOverviewRequest request, CancellationToken ct)
    {
        var org = request.OrganizationId;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m => m.OrganizationId == org &&
            m.UserId == request.ActorId && (m.Role == "owner" || m.Role == "admin" || m.Role == "viewer"), ct))
            return new(TaxiIncomeOverviewError.NotAuthorized);

        var reports = await db.MonthlyReports.AsNoTracking().Where(r => r.OrganizationId == org &&
            r.Period == request.Month && r.Source == "akarnet").OrderBy(r => r.Id)
            .Take(MaxSources + 1).ToListAsync(ct);
        var docs = await db.AccountingDocuments.AsNoTracking().Where(d => d.OrganizationId == org &&
            d.Period == request.Month && d.ExcludedAt == null && d.Status != "excluded" &&
            (d.AnalysisState == "income_review" || d.IncomeStatementJson != null || d.AnalysisState == "manual_akarnet"))
            .OrderBy(d => d.Id).Take(MaxSources + 1).ToListAsync(ct);
        if (reports.Count + docs.Count > MaxSources) return new(TaxiIncomeOverviewError.TooManySources);
        var ids = reports.Select(r => r.Id).Concat(docs.Select(d => d.Id)).Distinct().ToArray();
        var journal = await db.JournalEntries.AsNoTracking().Where(j => j.OrganizationId == org &&
            ids.Contains(j.DocumentId)).ToListAsync(ct);
        var entryIds = journal.Select(j => j.Id).ToArray();
        var reversals = await db.JournalReversals.AsNoTracking().Where(j => j.OrganizationId == org &&
            entryIds.Contains(j.OriginalEntryId)).ToListAsync(ct);
        var reversalIds = reversals.Select(j => j.Id).ToArray();
        var replacements = await db.JournalReplacements.AsNoTracking().Where(j => j.OrganizationId == org &&
            reversalIds.Contains(j.ReversalId)).ToListAsync(ct);

        var taxiHistory = await db.Database.SqlQuery<Guid>($"""
            SELECT "ReportId" AS "Value" FROM "TaxiJournalSettlements"
            WHERE "OrganizationId"={org} AND "ReportId"=ANY({ids})
            """).ToListAsync(ct);
        var taxiReversals = await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT "DocumentId" AS "Value" FROM "TaxiJournalReversalEntries"
            WHERE "OrganizationId"={org} AND "DocumentId"=ANY({ids})
            """).ToListAsync(ct);
        var taxiReplacements = await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT "DocumentId" AS "Value" FROM "TaxiJournalReplacementEntries"
            WHERE "OrganizationId"={org} AND "DocumentId"=ANY({ids})
            """).ToListAsync(ct);
        TaxiIncomeHistory History(Guid id, bool legacy)
        {
            if(taxiHistory.Contains(id)) return legacy || journal.Any(j=>j.DocumentId==id)
                ? TaxiIncomeHistory.LegacyOrConflicting : taxiReplacements.Contains(id)
                    ? TaxiIncomeHistory.ReplacementExists : taxiReversals.Contains(id)
                    ? TaxiIncomeHistory.ReversalExists : TaxiIncomeHistory.JournalEntryExists;
            var entries = journal.Where(j => j.DocumentId == id).ToArray();
            if (entries.Length > 1) return TaxiIncomeHistory.LegacyOrConflicting;
            if (entries.Length == 0) return legacy ? TaxiIncomeHistory.LegacyOrConflicting : TaxiIncomeHistory.None;
            var corrections = reversals.Where(j => j.OriginalEntryId == entries[0].Id).ToArray();
            if (corrections.Length > 1) return TaxiIncomeHistory.LegacyOrConflicting;
            if (corrections.Length == 0) return TaxiIncomeHistory.JournalEntryExists;
            var count = replacements.Count(j => j.ReversalId == corrections[0].Id);
            return count > 1 ? TaxiIncomeHistory.LegacyOrConflicting :
                count == 1 ? TaxiIncomeHistory.ReplacementExists : TaxiIncomeHistory.ReversalExists;
        }

        var sources = new List<TaxiIncomeSource>();
        foreach (var report in reports)
        {
            // The existing reader verifies source identity, checksum and bytes.
            // A shift-month aggregate remains distinct from collection dates.
            var detail = await ReportReadService.DetailsAsync(db, report, env, legacyReader, store, ct);
            TaxiIncomeReport? normalized = null;
            if (detail.SourceDocumentId is Guid revision && detail.Summary is { } summary &&
                detail.Status is "verified" or "completed_empty")
                normalized = TaxiIncomeReportPolicy.FromAkarnet(new(org, report.Id, revision), request.Month,
                    summary.PaidGross, summary.PaidNet, summary.PaidVat, summary.BomGross).Report;
            sources.Add(new(report.Id, TaxiIncomeProvider.Akarnet, normalized,
                History(report.Id, report.SalesPostingJson != null || report.SalesPostingHistoryJson != null)));
        }
        foreach (var doc in docs)
        {
            TaxiIncomeProvider? provider = doc.Supplier?.ToLowerInvariant() switch
            {
                "uber" => TaxiIncomeProvider.Uber, "bolt" => TaxiIncomeProvider.Bolt, _ => null
            };
            TaxiIncomeReport? normalized = null;
            if (doc.AnalysisState == "manual_akarnet") provider = TaxiIncomeProvider.Akarnet;
            else if (doc.AnalysisState == "income_review" && doc.IncomeStatementJson is { } json)
            {
                try
                {
                    using var parsed = JsonDocument.Parse(json);
                    var root = parsed.RootElement;
                    // Do not accept missing required numeric facts as default zero.
                    if (root.ValueKind == JsonValueKind.Object &&
                        new[] { "grossFare", "reportedVat", "platformFee" }.All(key =>
                            root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number) &&
                        root.Deserialize<IncomeStatement>(JsonOptions) is { } statement)
                    {
                        var result = TaxiIncomeReportPolicy.FromPlatform(new(org, doc.Id, doc.Revision), statement);
                        if (result.Report is { } candidate && candidate.Month == request.Month &&
                            candidate.Provider == provider)
                            normalized = candidate;
                    }
                }
                catch (JsonException) { /* Malformed source remains visible as an exception. */ }
            }
            sources.Add(new(doc.Id, provider, normalized,
                History(doc.Id, doc.PostingJson != null || doc.ReviewedAt != null)));
        }
        // No changes or database writes. Report totals do not establish
        // payment, payout, distinct sales, VAT or prior recognition.
        return new(TaxiIncomeOverviewError.None, sources.AsReadOnly());
    }
}
