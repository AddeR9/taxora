using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;

internal static class JournalReversalPersistenceChecks
{
    private static void Check(bool value, string name)
    { if (!value) throw new Exception("Failed: " + name); }

    private static bool Rejected(Exception ex) =>
        ex is PostgresException { SqlState: "23514" or "23505" or "40001" or "40P01" } ||
        ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514" or "23505" or "40001" or "40P01" } };

    public static async Task RunAsync(DbContextOptions<TaxoraDb> options, JournalEntryRecord original,
        FiscalPeriodRecord target, Guid owner, Guid viewer, long expectedNumber)
    {
        var ct = CancellationToken.None;
        var org = original.OrganizationId;
        await using var read = new TaxoraDb(options);
        var source = await read.JournalEntryLines.AsNoTracking().Where(l =>
            l.OrganizationId == org && l.JournalEntryId == original.Id).OrderBy(l => l.LineNumber).ToArrayAsync(ct);
        var targetDate = target.Month == original.Month ? original.AccountingDate :
            new DateOnly(original.FiscalYear, target.Month, 1);

        JournalReversalRecord Header(Guid actor) => new()
        {
            Id = Guid.NewGuid(), OrganizationId = org, OriginalEntryId = original.Id,
            OriginalFiscalYearId = original.FiscalYearId, OriginalRegistrationNumber = original.RegistrationNumber,
            FiscalYearId = target.FiscalYearId, FiscalYear = original.FiscalYear, Month = target.Month,
            PeriodRevision = target.Revision, AccountingDate = targetDate, Reason = "Synthetic correction",
            RegisteredBy = actor, RegisteredAt = DateTimeOffset.UtcNow,
            TotalDebit = original.TotalCredit, TotalCredit = original.TotalDebit
        };

        async Task<JournalReversalRecord?> Insert(Guid actor, bool complete = true, bool wrongSide = false,
            bool stale = false, bool wrongOriginalNumber = false, bool missingReplacement = false)
        {
            await using var db = new TaxoraDb(options);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var row = Header(actor);
            row.ReplacementRequired = missingReplacement;
            if (stale) row.PeriodRevision = Guid.NewGuid();
            if (wrongOriginalNumber) row.OriginalRegistrationNumber++;
            try
            {
                db.JournalReversals.Add(row);
                await db.SaveChangesAsync(ct);
                if (complete)
                {
                    db.JournalReversalLines.AddRange(source.Select((line, i) => new JournalReversalLineRecord
                    {
                        OrganizationId = org, JournalReversalId = row.Id, LineNumber = line.LineNumber,
                        Account = line.Account, Side = wrongSide && i == 0 ? line.Side : 1 - line.Side, Amount = line.Amount
                    }));
                    await db.SaveChangesAsync(ct);
                }
                await tx.CommitAsync(ct);
                return row;
            }
            catch (Exception ex) when (Rejected(ex)) { return null; }
        }

        Check(await Insert(viewer) is null, "viewer cannot register reversal");
        Check(await Insert(owner, stale: true) is null, "stale reversal revision rejected");
        Check(await Insert(owner, wrongOriginalNumber: true) is null, "wrong original number rejected");
        Check(await Insert(owner, complete: false) is null, "incomplete reversal rolls back");
        Check(await Insert(owner, wrongSide: true) is null, "reversal must mirror original lines");
        Check(await Insert(owner, missingReplacement: true) is null, "paired reversal without replacement fails at commit");
        Check(!await read.JournalReversals.AnyAsync(r => r.OrganizationId == org &&
            r.OriginalEntryId == original.Id, ct), "failed reversals leave no history");
        var competing = await Task.WhenAll(Insert(owner), Insert(owner));
        Check(competing.Count(r => r != null) == 1, "concurrent duplicate reversal only registers once");
        var saved = competing.Single(r => r != null)!;
        Check(saved.RegistrationNumber == expectedNumber, "shared numbering with rollback");
        var actual = await read.JournalReversals.AsNoTracking().SingleAsync(r => r.Id == saved.Id, ct);
        var lines = await read.JournalReversalLines.AsNoTracking().Where(l =>
            l.OrganizationId == org && l.JournalReversalId == actual.Id).OrderBy(l => l.LineNumber).ToArrayAsync(ct);
        Check(actual.OriginalEntryId == original.Id && actual.OriginalRegistrationNumber == original.RegistrationNumber &&
            actual.AccountingDate == targetDate && actual.RegisteredBy == owner &&
            actual.TotalDebit == original.TotalCredit && actual.TotalCredit == original.TotalDebit &&
            lines.Length == source.Length && lines.Zip(source).All(pair =>
                pair.First.Account == pair.Second.Account && pair.First.Side == 1 - pair.Second.Side &&
                pair.First.Amount == pair.Second.Amount), "stored reversal retains exact audit and inverse lines");

        async Task RejectMutation(Func<TaxoraDb, Task> action, string label)
        {
            await using var db = new TaxoraDb(options);
            try { await action(db); }
            catch (Exception ex) when (Rejected(ex)) { return; }
            throw new Exception("Expected rejection: " + label);
        }
        await RejectMutation(async db => { await db.JournalReversals.Where(r => r.Id == saved.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Reason, "Changed"), ct); }, "reversal header update");
        await RejectMutation(async db => { await db.JournalReversalLines.Where(l => l.JournalReversalId == saved.Id)
            .ExecuteDeleteAsync(ct); }, "reversal lines deletion");
        await RejectMutation(async db => { await db.JournalReversals.Where(r => r.Id == saved.Id)
            .ExecuteDeleteAsync(ct); }, "reversal deletion");
        Check(await read.JournalEntries.AsNoTracking().AnyAsync(j => j.Id == original.Id &&
            j.RegistrationNumber == original.RegistrationNumber && j.TotalDebit == original.TotalDebit, ct),
            "original remains unchanged after reversal");
        Console.WriteLine("PostgreSQL journal reversal persistence checks passed.");
    }
}
