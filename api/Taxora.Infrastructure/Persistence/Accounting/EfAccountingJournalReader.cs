using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

// One consistent snapshot for authorization, all header kinds and lines.
// Read immutable journal data only; never join to mutable expense suggestions.
public sealed class EfAccountingJournalReader(DbContextOptions<TaxoraDb> options) : IAccountingJournalReader
{
    public async Task<AccountingJournalResult> ReadAsync(GetAccountingJournalRequest request, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var org = request.OrganizationId;
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m => m.OrganizationId == org &&
            m.UserId == request.ActorId && (m.Role == "owner" || m.Role == "admin" || m.Role == "viewer"), ct))
            return new(AccountingJournalError.NotAuthorized);

        var year = request.FiscalYear;
        var month = request.Month ?? 0;
        var after = request.AfterRegistrationNumber;
        var limit = request.PageSize + 1;
        var headers = await db.Database.SqlQuery<HeaderRow>($"""
            SELECT * FROM (
                SELECT j."Id", j."FiscalYearId", j."FiscalYear", j."Month", j."RegistrationNumber",
                    0 AS "Kind", j."AccountingDate", j."EconomicDate", j."Description",
                    r."Reason" AS "CorrectionReason", j."RuleVersion", j."DocumentId", j."DocumentRevision",
                    j."RegisteredBy", j."RegisteredAt", NULL::uuid AS "OriginalEntryId",
                    NULL::bigint AS "OriginalRegistrationNumber", r."Id" AS "ReversalId", p."Id" AS "ReplacementId",
                    j."TotalDebit", j."TotalCredit"
                FROM "JournalEntries" j
                LEFT JOIN "JournalReversals" r ON r."OrganizationId" = j."OrganizationId" AND r."OriginalEntryId" = j."Id"
                LEFT JOIN "JournalReplacements" p ON p."OrganizationId" = r."OrganizationId" AND p."ReversalId" = r."Id"
                WHERE j."OrganizationId" = {org} AND j."FiscalYear" = {year}
                UNION ALL
                SELECT r."Id", r."FiscalYearId", r."FiscalYear", r."Month", r."RegistrationNumber",
                    1 AS "Kind", r."AccountingDate", j."EconomicDate", j."Description",
                    r."Reason", 'journal-reversal-v1'::text, j."DocumentId", j."DocumentRevision",
                    r."RegisteredBy", r."RegisteredAt", j."Id", j."RegistrationNumber", r."Id", p."Id",
                    r."TotalDebit", r."TotalCredit"
                FROM "JournalReversals" r
                JOIN "JournalEntries" j ON j."OrganizationId" = r."OrganizationId" AND j."Id" = r."OriginalEntryId"
                LEFT JOIN "JournalReplacements" p ON p."OrganizationId" = r."OrganizationId" AND p."ReversalId" = r."Id"
                WHERE r."OrganizationId" = {org} AND r."FiscalYear" = {year}
                UNION ALL
                SELECT p."Id", p."FiscalYearId", r."FiscalYear", r."Month", p."RegistrationNumber",
                    2 AS "Kind", r."AccountingDate", j."EconomicDate", j."Description",
                    r."Reason", {JournalReplacement.RuleVersion}::text, j."DocumentId", j."DocumentRevision",
                    r."RegisteredBy", r."RegisteredAt", j."Id", j."RegistrationNumber", r."Id", p."Id",
                    j."TotalDebit", j."TotalCredit"
                FROM "JournalReplacements" p
                JOIN "JournalReversals" r ON r."OrganizationId" = p."OrganizationId" AND r."Id" = p."ReversalId"
                JOIN "JournalEntries" j ON j."OrganizationId" = r."OrganizationId" AND j."Id" = r."OriginalEntryId"
                WHERE p."OrganizationId" = {org} AND r."FiscalYear" = {year}
                UNION ALL
                SELECT t."Id",t."FiscalYearId",t."FiscalYear",t."Month",t."RegistrationNumber",
                    0 AS "Kind",t."AccountingDate",t."AccountingDate",t."Description",tr."Reason",
                    'taxi-income-settlement-v1'::text,t."DocumentId",t."DocumentRevision",t."RegisteredBy",t."RegisteredAt",
                    NULL::uuid,NULL::bigint,tr."Id",tp."Id",t."Total",t."Total"
                FROM "TaxiJournalEntries" t LEFT JOIN "TaxiJournalReversalEntries" tr
                    ON tr."OrganizationId"=t."OrganizationId" AND tr."OriginalEntryId"=t."Id"
                LEFT JOIN "TaxiJournalReplacementEntries" tp ON tp."OrganizationId"=t."OrganizationId" AND tp."OriginalEntryId"=t."Id"
                WHERE t."OrganizationId"={org} AND t."FiscalYear"={year}
                UNION ALL
                SELECT tr."Id",tr."FiscalYearId",tr."FiscalYear",tr."Month",tr."RegistrationNumber",
                    1 AS "Kind",tr."AccountingDate",tr."EconomicDate",t."Description",tr."Reason",
                    'taxi-income-reversal-v1'::text,tr."DocumentId",tr."DocumentRevision",tr."RegisteredBy",tr."RegisteredAt",
                    tr."OriginalEntryId",tr."OriginalRegistrationNumber",tr."Id",tp."Id",tr."Total",tr."Total"
                FROM "TaxiJournalReversalEntries" tr JOIN "TaxiJournalEntries" t
                    ON t."OrganizationId"=tr."OrganizationId" AND t."Id"=tr."OriginalEntryId"
                LEFT JOIN "TaxiJournalReplacementEntries" tp ON tp."OrganizationId"=tr."OrganizationId" AND tp."ReversalId"=tr."Id"
                WHERE tr."OrganizationId"={org} AND tr."FiscalYear"={year}
                UNION ALL
                SELECT tp."Id",tp."FiscalYearId",tp."FiscalYear",tp."Month",tp."RegistrationNumber",
                    2 AS "Kind",tp."AccountingDate",tp."EconomicDate",t."Description",tp."Reason",
                    'taxi-income-replacement-v1'::text,tp."DocumentId",tp."DocumentRevision",tp."RegisteredBy",tp."RegisteredAt",
                    tp."OriginalEntryId",tp."OriginalRegistrationNumber",tp."ReversalId",tp."Id",tp."Total",tp."Total"
                FROM "TaxiJournalReplacementEntries" tp JOIN "TaxiJournalEntries" t
                    ON t."OrganizationId"=tp."OrganizationId" AND t."Id"=tp."OriginalEntryId"
                WHERE tp."OrganizationId"={org} AND tp."FiscalYear"={year}
                UNION ALL
                SELECT v."Id",v."FiscalYearId",v."FiscalYear",v."Month",v."RegistrationNumber",
                    v."Kind"::int,v."AccountingDate",v."AccountingDate",v."Description",COALESCE(v."Reason",vr."Reason"),
                    {DocumentVerificationPolicy.RuleVersion}::text,COALESCE(v."DocumentId",v."ReportId"),
                    COALESCE(v."DocumentRevision",v."ReportRevision"),v."RegisteredBy",v."RegisteredAt",
                    v."OriginalId",vo."RegistrationNumber",
                    CASE WHEN v."Kind"=1 THEN v."Id" ELSE vr."Id" END,
                    CASE WHEN v."Kind"=2 THEN v."Id" WHEN v."Kind"=1 THEN vor."Id" ELSE vp."Id" END,
                    v."Total",v."Total"
                FROM "DocumentVerifications" v
                LEFT JOIN "DocumentVerifications" vo ON vo."OrganizationId"=v."OrganizationId" AND vo."Id"=v."OriginalId"
                LEFT JOIN "DocumentVerifications" vr ON vr."OrganizationId"=v."OrganizationId" AND vr."OriginalId"=v."Id" AND vr."Kind"=1
                LEFT JOIN "DocumentVerifications" vp ON vp."OrganizationId"=v."OrganizationId" AND vp."OriginalId"=v."Id" AND vp."Kind"=2
                LEFT JOIN "DocumentVerifications" vor ON vor."OrganizationId"=v."OrganizationId" AND v."Kind"=1
                    AND vor."OriginalId"=v."OriginalId" AND vor."Kind"=2
                WHERE v."OrganizationId"={org} AND v."FiscalYear"={year}
            ) AS entries
            WHERE ({month} = 0 OR entries."Month" = {month})
                AND entries."RegistrationNumber" > {after}
            ORDER BY entries."RegistrationNumber"
            LIMIT {limit}
            """).ToListAsync(ct);

        var hasMore = headers.Count > request.PageSize;
        if (hasMore) headers.RemoveAt(headers.Count - 1);
        if (headers.Count == 0)
        {
            await tx.CommitAsync(ct);
            return new(AccountingJournalError.None, new AccountingJournalPage(
                Array.Empty<AccountingJournalEntry>(), null));
        }

        // All kinds use globally distinct journal IDs. Limit line reads to
        // this bounded page and the authorized organization.
        var ids = headers.Select(h => h.Id).ToArray();
        var rows = await db.Database.SqlQuery<LineRow>($"""
            SELECT "JournalEntryId" AS "EntryId", "LineNumber", "Account", "Side", "Amount"
            FROM "JournalEntryLines"
            WHERE "OrganizationId" = {org} AND "JournalEntryId" = ANY ({ids})
            UNION ALL
            SELECT "JournalReversalId", "LineNumber", "Account", "Side", "Amount"
            FROM "JournalReversalLines"
            WHERE "OrganizationId" = {org} AND "JournalReversalId" = ANY ({ids})
            UNION ALL
            SELECT "JournalReplacementId", "LineNumber", "Account", "Side", "Amount"
            FROM "JournalReplacementLines"
            WHERE "OrganizationId" = {org} AND "JournalReplacementId" = ANY ({ids})
            UNION ALL
            SELECT "EntryId","LineNumber","Account","Side","Amount" FROM "TaxiJournalEntryLines"
            WHERE "OrganizationId"={org} AND "EntryId"=ANY({ids})
            UNION ALL
            SELECT "EntryId","LineNumber","Account","Side","Amount" FROM "TaxiJournalReversalLines"
            WHERE "OrganizationId"={org} AND "EntryId"=ANY({ids})
            UNION ALL
            SELECT "EntryId","LineNumber","Account","Side","Amount" FROM "TaxiJournalReplacementLines"
            WHERE "OrganizationId"={org} AND "EntryId"=ANY({ids})
            UNION ALL
            SELECT "VerificationId","LineNumber","Account","Side","Amount" FROM "DocumentVerificationLines"
            WHERE "OrganizationId"={org} AND "VerificationId"=ANY({ids})
            """).ToListAsync(ct);

        var byEntry = rows.ToLookup(l => l.EntryId);
        var entries = new List<AccountingJournalEntry>(headers.Count);
        var previous = after;
        foreach (var header in headers)
        {
            var lines = byEntry[header.Id].OrderBy(l => l.LineNumber).ToArray();
            if (header.RegistrationNumber <= previous || !Enum.IsDefined((JournalEntryKind)header.Kind) ||
                lines.Length is < 2 or > 1000 ||
                lines.Where((l,i) => l.LineNumber != i+1 || l.Side is not (0 or 1) ||
                    l.Amount <= 0m || decimal.Round(l.Amount,2) != l.Amount).Any())
                return new(AccountingJournalError.InconsistentJournal);
            var viewLines = lines.Select(l => new AccountingJournalLine(l.LineNumber, l.Account,
                l.Side == 0 ? l.Amount : 0m, l.Side == 1 ? l.Amount : 0m)).ToArray();
            if (header.TotalDebit <= 0m || header.TotalDebit != header.TotalCredit ||
                viewLines.Sum(l => l.Debit) != header.TotalDebit ||
                viewLines.Sum(l => l.Credit) != header.TotalCredit)
                return new(AccountingJournalError.InconsistentJournal);
            entries.Add(new AccountingJournalEntry(header.Id,header.FiscalYearId,header.FiscalYear,header.Month,
                header.RegistrationNumber,(JournalEntryKind)header.Kind,header.AccountingDate,header.EconomicDate,
                header.Description,header.CorrectionReason,header.RuleVersion,header.DocumentId,header.DocumentRevision,
                header.RegisteredBy,header.RegisteredAt,header.OriginalEntryId,header.OriginalRegistrationNumber,
                header.ReversalId,header.ReplacementId,header.TotalDebit,header.TotalCredit,Array.AsReadOnly(viewLines)));
            previous = header.RegistrationNumber;
        }
        await tx.CommitAsync(ct);
        return new(AccountingJournalError.None,new AccountingJournalPage(entries.AsReadOnly(),
            hasMore ? previous : null));
    }

    public sealed class HeaderRow
    {
        public Guid Id { get; set; }
        public Guid FiscalYearId { get; set; }
        public int FiscalYear { get; set; }
        public int Month { get; set; }
        public long RegistrationNumber { get; set; }
        public int Kind { get; set; }
        public DateOnly AccountingDate { get; set; }
        public DateOnly EconomicDate { get; set; }
        public string Description { get; set; } = "";
        public string? CorrectionReason { get; set; }
        public string RuleVersion { get; set; } = "";
        public Guid DocumentId { get; set; }
        public Guid DocumentRevision { get; set; }
        public Guid RegisteredBy { get; set; }
        public DateTimeOffset RegisteredAt { get; set; }
        public Guid? OriginalEntryId { get; set; }
        public long? OriginalRegistrationNumber { get; set; }
        public Guid? ReversalId { get; set; }
        public Guid? ReplacementId { get; set; }
        public decimal TotalDebit { get; set; }
        public decimal TotalCredit { get; set; }
    }

    public sealed class LineRow
    {
        public Guid EntryId { get; set; }
        public int LineNumber { get; set; }
        public string Account { get; set; } = "";
        public int Side { get; set; }
        public decimal Amount { get; set; }
    }
}
