using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

internal static class JournalPersistenceChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    private static bool ConstraintFailure(Exception ex) =>
        ex is PostgresException { SqlState: "23514" or "23505" or "40001" or "40P01" } ||
        ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514" or "23505" or "40001" or "40P01" } };

    public static async Task RunAsync(DbContextOptions<TaxoraDb> options, Guid org,
        Guid postingId, Guid owner, Guid viewer)
    {
        var ct = CancellationToken.None;
        await using var read = new TaxoraDb(options);
        var p = await read.PostingProposals.AsNoTracking().SingleAsync(x => x.OrganizationId == org && x.Id == postingId, ct);
        var e = await read.AccountingEvents.AsNoTracking().SingleAsync(x => x.OrganizationId == org && x.Id == p.EventId, ct);
        var y = await read.FiscalYears.AsNoTracking().SingleAsync(x => x.OrganizationId == org && x.Id == p.FiscalYearId, ct);
        var source = await read.PostingProposalLines.AsNoTracking().Where(x => x.OrganizationId == org && x.PostingId == postingId)
            .OrderBy(x => x.LineNumber).ToArrayAsync(ct);
        JournalEntryRecord Header(Guid actor) => new()
        {
            Id = Guid.NewGuid(), OrganizationId = org, FiscalYearId = y.Id, FiscalYear = y.Year,
            Month = p.Month, PeriodRevision = p.PeriodRevision, PostingId = p.Id, EventId = e.Id,
            DocumentId = e.DocumentId, DocumentRevision = e.DocumentRevision, PaymentId = e.PaymentId,
            PaymentEvidenceId = e.PaymentEvidenceId, AllocationId = e.AllocationId, AccountingDate = p.AccountingDate,
            EconomicDate = e.OccurredOn, Description = "Synthetic journal fixture", RuleVersion = p.RuleVersion,
            ConfirmedBy = p.ConfirmedBy, ConfirmedAt = p.ConfirmedAt, RegisteredBy = actor,
            RegisteredAt = DateTimeOffset.UtcNow, TotalDebit = e.Amount, TotalCredit = e.Amount
        };

        async Task<JournalEntryRecord?> Insert(Guid actor, bool complete = true, bool wrongLine = false)
        {
            await using var db = new TaxoraDb(options);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var header = Header(actor);
            try
            {
                db.JournalEntries.Add(header);
                await db.SaveChangesAsync(ct);
                if (complete)
                {
                    db.JournalEntryLines.AddRange(source.Select((line, i) => new JournalEntryLineRecord
                    {
                        OrganizationId = org, JournalEntryId = header.Id, LineNumber = line.LineNumber,
                        Account = wrongLine && i == 0 ? "9999" : line.Account, Side = line.Side, Amount = line.Amount
                    }));
                    await db.SaveChangesAsync(ct);
                }
                await tx.CommitAsync(ct);
                return header;
            }
            catch (Exception ex) when (ConstraintFailure(ex)) { return null; }
        }

        Check(await Insert(viewer) is null, "viewer journal insertion denied");
        Check(await Insert(owner, complete: false) is null, "incomplete entry fails at commit");
        Check(await Insert(owner, wrongLine: true) is null, "line differing from source rejected");
        Check(!await read.JournalEntries.AnyAsync(x => x.OrganizationId == org, ct), "failed inserts leave no journal history");

        var competing = await Task.WhenAll(Insert(owner), Insert(owner));
        Check(competing.Count(x => x is not null) == 1, "concurrent duplicate event only registers once");
        var saved = competing.Single(x => x is not null)!;
        Check(saved.RegistrationNumber == 1, "database-assigned first number without gaps from rollback");
        var actual = await read.JournalEntries.AsNoTracking().SingleAsync(x => x.Id == saved.Id, ct);
        var lines = await read.JournalEntryLines.AsNoTracking().Where(x => x.OrganizationId == org && x.JournalEntryId == saved.Id)
            .OrderBy(x => x.LineNumber).ToArrayAsync(ct);
        Check(actual.DocumentRevision == e.DocumentRevision && actual.PaymentEvidenceId == e.PaymentEvidenceId &&
            actual.TotalDebit == actual.TotalCredit && lines.Length == source.Length &&
            lines.Sum(x => x.Side == 0 ? x.Amount : 0m) == actual.TotalDebit &&
            lines.Sum(x => x.Side == 1 ? x.Amount : 0m) == actual.TotalCredit, "balanced journal round trip");

        async Task RejectMutation(Func<TaxoraDb, Task> action, string label)
        {
            await using var db = new TaxoraDb(options);
            try { await action(db); }
            catch (Exception ex) when (ConstraintFailure(ex)) { return; }
            throw new Exception("Expected rejection: " + label);
        }
        await RejectMutation(async db => { await db.JournalEntries.Where(x => x.Id == saved.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Description, "Changed"), ct); }, "journal header update");
        await RejectMutation(async db => { await db.JournalEntryLines.Where(x => x.JournalEntryId == saved.Id)
            .ExecuteDeleteAsync(ct); }, "journal line deletion");
        await RejectMutation(async db => { await db.JournalEntries.Where(x => x.Id == saved.Id)
            .ExecuteDeleteAsync(ct); }, "journal header deletion");
        Console.WriteLine("PostgreSQL journal persistence checks passed.");
    }
}
