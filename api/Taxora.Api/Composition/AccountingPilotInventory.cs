using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

namespace Taxora.Api.Composition;

// Deliberate operator-only staging smoke check. No documents, names, email
// addresses, amounts or user identifiers are emitted. Never selects a tenant
// by recency or document count; a candidate is not automatic authorization.
internal static class AccountingPilotInventory
{
    internal static async Task RunAsync(WebApplicationBuilder builder)
    {
        if (builder.Configuration["RAILWAY_ENVIRONMENT_ID"] != "77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe")
            throw new InvalidOperationException("Pilot inventory is staging-only.");
        var target = builder.Configuration.GetConnectionString("TaxoraDb")
            ?? throw new InvalidOperationException("Missing database connection.");
        var cs = new NpgsqlConnectionStringBuilder(target);
        // Enforce read-only transactions even in the downstream reader.
        cs.Options = (cs.Options + " -c default_transaction_read_only=on").Trim();
        var options = new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(cs.ConnectionString).Options;
        await using var db = new TaxoraDb(options);
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
            throw new InvalidOperationException("Database migration required.");
        var ownerRows = await db.OrganizationMembers.AsNoTracking().Where(m => m.Role == "owner")
            .Where(m => db.OrganizationMembers.Count(other => other.UserId == m.UserId) == 1)
            .Select(m => new {m.OrganizationId,m.UserId}).OrderBy(m=>m.OrganizationId).ThenBy(m=>m.UserId).ToListAsync();
        var owners = ownerRows.GroupBy(m=>m.OrganizationId).Select(g=>g.First()).ToArray();
        var documents = db.AccountingDocuments.AsNoTracking().Where(d=>d.ExcludedAt==null &&
            (d.Kind=="invoice" || d.Kind=="receipt") && d.IncomeStatementJson==null && d.AnalysisState!="income_review");
        var counts = await documents.GroupBy(d=>d.OrganizationId)
            .Select(g=>new {OrganizationId=g.Key,Count=g.Count()}).ToDictionaryAsync(g=>g.OrganizationId,g=>g.Count);
        var candidates = owners.Where(o=>counts.ContainsKey(o.OrganizationId)).ToArray();
        Console.WriteLine($"ACCOUNTING_PILOT_INVENTORY candidates={candidates.Length}; eligible_owner_organizations={owners.Length}");
        if(candidates.Length>50) throw new InvalidOperationException("Pilot inventory exceeds bounded smoke check.");
        var overview = new GetExpenseDecisionOverview(new GetCashExpenseReadiness(
            new EfCashExpenseReadinessReader(options),TimeProvider.System));
        var journal = new GetAccountingJournal(new EfAccountingJournalReader(options));
        foreach(var candidate in candidates)
        {
            var ids = await documents.Where(d=>d.OrganizationId==candidate.OrganizationId)
                .OrderBy(d=>d.Id).Select(d=>d.Id).Take(100).ToArrayAsync();
            var result = await overview.ExecuteAsync(new(candidate.OrganizationId,candidate.UserId,ids),CancellationToken.None);
            if(result.Error!=CashExpenseReadinessError.None || result.Overview is null ||
                !result.Overview.Items.Select(i=>i.DocumentId).SequenceEqual(ids))
                throw new InvalidOperationException("Pilot decision smoke check failed.");
            var year = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,"Europe/Stockholm").Year;
            var ledger = await journal.ExecuteAsync(new(candidate.OrganizationId,candidate.UserId,year),CancellationToken.None);
            if(ledger.Error!=AccountingJournalError.None || ledger.Page is null)
                throw new InvalidOperationException("Pilot journal smoke check failed.");
            var outsideId = await documents.Where(d=>d.OrganizationId!=candidate.OrganizationId)
                .Select(d=>d.Id).FirstOrDefaultAsync();
            if(outsideId!=Guid.Empty)
            {
                var outside=await overview.ExecuteAsync(new(candidate.OrganizationId,candidate.UserId,[outsideId]),CancellationToken.None);
                if(outside.Error!=CashExpenseReadinessError.None || outside.Overview?.Items.Single().State!=ExpenseDecisionState.Unavailable)
                    throw new InvalidOperationException("Cross-tenant document smoke check failed.");
            }
            Console.WriteLine($"PILOT_CANDIDATE org={candidate.OrganizationId:D}; documents={counts[candidate.OrganizationId]}; sampled={ids.Length}; states={string.Join(",",result.Overview.Counts.Select(c=>$"{c.State}:{c.Count}"))}; journal_first_page={ledger.Page.Entries.Count}");
        }
        Console.WriteLine("ACCOUNTING_PILOT_SMOKE_COMPLETE");
    }
}
