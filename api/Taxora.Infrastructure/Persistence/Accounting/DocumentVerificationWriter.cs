using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Domain.Accounting;

namespace Taxora.Infrastructure.Persistence.Accounting;

// Turns a completed document into a numbered verification, or corrects the active one.
// The database triggers are the final guard for numbering, periods and immutability.
public static class DocumentVerificationWriter
{
    public sealed record Request(Guid OrganizationId, Guid DocumentId, string Kind, DateOnly? DocumentDate,
        string? Supplier, string? Label, IEnumerable<ExpenseDraftLine> Lines, string? PaymentAccount,
        DateOnly? PaymentDate, Guid Actor, Guid? Agency, string Source);
    public enum Result { None, Registered, Corrected, Reversed, Unchanged, WaitingForPayment, PeriodLocked }
    public sealed record Outcome(Result Result, long? Number = null);

    private sealed class ActiveRow
    {
        public Guid Id { get; set; }
        public DateOnly AccountingDate { get; set; }
        public long RegistrationNumber { get; set; }
        public string Description { get; set; } = "";
    }
    private sealed class LineRow
    {
        public string Account { get; set; } = "";
        public int Side { get; set; }
        public decimal Amount { get; set; }
    }
    private sealed class PeriodRow
    {
        public Guid FiscalYearId { get; set; }
        public Guid Revision { get; set; }
        public Guid OpenRevision { get; set; }
        public DateTimeOffset? LockedAt { get; set; }
    }

    public static DateOnly Today(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Stockholm").DateTime);

    // Caller owns the transaction and has already completed the document at its current revision.
    public static async Task<Outcome> ApplyAsync(TaxoraDb db, Request r, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Verification requires an explicit transaction.");
        var today = Today(now);
        var newDate = DocumentVerificationPolicy.AccountingDate(r.Kind, r.DocumentDate, r.PaymentAccount, r.PaymentDate, today);
        var newLines = DocumentVerificationPolicy.Lines(r.Lines);
        var active = (await db.Database.SqlQuery<ActiveRow>($"""
            SELECT v."Id",v."AccountingDate",v."RegistrationNumber",v."Description" FROM "DocumentVerifications" v
            WHERE v."OrganizationId"={r.OrganizationId} AND v."DocumentId"={r.DocumentId} AND v."Kind" IN (0,2)
              AND NOT EXISTS (SELECT 1 FROM "DocumentVerifications" x WHERE x."OriginalId"=v."Id" AND x."Kind"=1)
            """).ToListAsync(ct)).SingleOrDefault();
        IReadOnlyList<VerificationLine>? activeLines = null;
        if (active is not null)
            activeLines = (await db.Database.SqlQuery<LineRow>($"""
                SELECT "Account","Side","Amount" FROM "DocumentVerificationLines"
                WHERE "OrganizationId"={r.OrganizationId} AND "VerificationId"={active.Id} ORDER BY "LineNumber"
                """).ToListAsync(ct)).Select(l => new VerificationLine(l.Account, l.Side, l.Amount)).ToArray();
        var plan = DocumentVerificationPolicy.Plan(activeLines, active?.AccountingDate, newLines, newDate);
        switch (plan)
        {
            case VerificationPlan.None: return new(Result.WaitingForPayment);
            case VerificationPlan.Unchanged: return new(Result.Unchanged, active!.RegistrationNumber);
        }
        var revision = await db.AccountingDocuments.Where(d => d.Id == r.DocumentId && d.OrganizationId == r.OrganizationId)
            .Select(d => d.Revision).SingleAsync(ct);
        Guid? reversal = null;
        if (active is not null)
        {
            var date = DocumentVerificationPolicy.ReversalDate(active.AccountingDate, today);
            var period = await OpenPeriod(db, r.OrganizationId, date, ct);
            if (period is null) return new(Result.PeriodLocked);
            reversal = Guid.NewGuid();
            await Insert(db, r, reversal.Value, 1, active.Id, revision, date, period, "Rättelse av verifikation " + active.RegistrationNumber,
                "Kontering ändrad", DocumentVerificationPolicy.Reverse(activeLines!), now, ct);
            if (plan == VerificationPlan.ReverseOnly) return new(Result.Reversed);
        }
        var entryPeriod = await OpenPeriod(db, r.OrganizationId, newDate!.Value, ct);
        if (entryPeriod is null) return new(Result.PeriodLocked);
        var id = Guid.NewGuid();
        var description = Describe(r.Supplier, r.Label);
        var number = await Insert(db, r, id, (short)(active is null ? 0 : 2), active?.Id, revision, newDate.Value, entryPeriod,
            description, null, newLines!, now, ct);
        return new(active is null ? Result.Registered : Result.Corrected, number);
    }

    private static string Describe(string? supplier, string? label)
    {
        var text = string.Join(" – ", new[] { supplier, label }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        text = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (text.Length == 0) text = "Bokföringsunderlag";
        return text.Length > 500 ? text[..500].TrimEnd() : text;
    }

    // Enskild firma: calendar fiscal year. Opened on first use with twelve open months.
    private static async Task<PeriodRow?> OpenPeriod(TaxoraDb db, Guid org, DateOnly date, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "FiscalYears" ("Id","OrganizationId","Year") VALUES ({Guid.NewGuid()},{org},{date.Year})
            ON CONFLICT ("OrganizationId","Year") DO NOTHING
            """, ct);
        var year = await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "FiscalYears" WHERE "OrganizationId"={org} AND "Year"={date.Year}
            """).ToListAsync(ct);
        for (var month = 1; month <= 12; month++)
        {
            var open = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "FiscalPeriods" ("OrganizationId","FiscalYearId","Month","OpenRevision","Revision")
                VALUES ({org},{year.Single()},{month},{open},{open}) ON CONFLICT DO NOTHING
                """, ct);
        }
        var period = (await db.Database.SqlQuery<PeriodRow>($"""
            SELECT "FiscalYearId","Revision","OpenRevision","LockedAt" FROM "FiscalPeriods"
            WHERE "OrganizationId"={org} AND "FiscalYearId"={year.Single()} AND "Month"={date.Month}
            """).ToListAsync(ct)).Single();
        return period.LockedAt is null && period.Revision == period.OpenRevision ? period : null;
    }

    private static async Task<long> Insert(TaxoraDb db, Request r, Guid id, short kind, Guid? original, Guid revision,
        DateOnly date, PeriodRow period, string description, string? reason, IReadOnlyList<VerificationLine> lines,
        DateTimeOffset now, CancellationToken ct)
    {
        var total = DocumentVerificationPolicy.Total(lines);
        var registeredAt = AccountingWorkspaceMapper.UtcMicroseconds(now);
        var number = (await db.Database.SqlQuery<long>($"""
            INSERT INTO "DocumentVerifications" ("Id","OrganizationId","FiscalYearId","FiscalYear","Month","PeriodRevision",
                "Kind","DocumentId","DocumentRevision","OriginalId","AccountingDate","Description","Reason","Source",
                "RegisteredBy","RegisteredByAgencyId","RegisteredAt","Total")
            VALUES ({id},{r.OrganizationId},{period.FiscalYearId},{date.Year},{date.Month},{period.Revision},
                {kind},{r.DocumentId},{revision},{original},{date},{description},{reason},{r.Source},
                {r.Actor},{r.Agency},{registeredAt},{total})
            RETURNING "RegistrationNumber" AS "Value"
            """).ToListAsync(ct)).Single();
        for (var i = 0; i < lines.Count; i++)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "DocumentVerificationLines" ("OrganizationId","VerificationId","LineNumber","Account","Side","Amount")
                VALUES ({r.OrganizationId},{id},{i + 1},{lines[i].Account},{lines[i].Side},{lines[i].Amount})
                """, ct);
        return number;
    }
}
