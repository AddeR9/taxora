using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// One claimed job per import. Interrupted paid work is never retried automatically.
public sealed class BankAiWorker(IServiceScopeFactory scopes,BankTransactionAnalyzer analyzer,
    IConfiguration config,ILogger<BankAiWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if(!analyzer.Enabled || !config.GetValue<bool>("AccountingAI:BankBackgroundEnabled"))return;
        while(!ct.IsCancellationRequested)
        {
            try { await RunOne(ct); }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
            catch(Exception ex){logger.LogWarning("Bank AI worker: {ErrorType}",ex.GetType().Name);}
            await Task.Delay(TimeSpan.FromSeconds(5),ct);
        }
    }

    private async Task RunOne(CancellationToken ct)
    {
        await using var scope=scopes.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "BankAiJobs" SET "State"='failed',"UpdatedAt"=now()
            WHERE "State"='processing' AND "UpdatedAt"<now()-interval '10 minutes'
            """,ct);
        var ids=await db.Database.SqlQueryRaw<Guid>("""
            SELECT "BatchId" AS "Value" FROM "BankAiJobs" WHERE "State"='queued' ORDER BY "UpdatedAt" LIMIT 1
            """).ToListAsync(ct);
        if(ids.Count==0)return;
        var id=ids[0];
        if(await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "BankAiJobs" SET "State"='processing',"UpdatedAt"=now()
            WHERE "BatchId"={id} AND "State"='queued'
            """,ct)!=1)return;
        try
        {
            var org=await (from b in db.BankImportBatches join a in db.BankImportAccounts on b.AccountId equals a.Id
                where b.Id==id select a.OrganizationId).SingleAsync(ct);
            var learned=await BankImportEndpoints.LearnedSuggestions(db,org,ct);
            var shared=await SharedMerchantKnowledge.Active(db,ct);
            var rows=await db.BankImportTransactions.AsNoTracking().Where(t=>t.BatchId==id&&t.Amount<0
                &&!db.BankAiSuggestions.Any(s=>s.TransactionId==t.Id)
                &&!db.BankTransactionReviews.Any(r=>r.TransactionId==t.Id))
                .OrderBy(t=>t.RowNumber).ToListAsync(ct);
            // Do not transmit numeric identifiers or raw account references. Conservative redaction.
            var candidates=rows.Where(t=>!learned.ContainsKey(BankReviewLearning.Key(t.Description))&&BankMerchantRules.Suggest(t.Description,t.Amount).Queue=="review" && BankMerchantRules.SharedSuggestion(t.Description,t.Amount,shared) is null
                &&!string.IsNullOrWhiteSpace(t.Description)&&t.Description.Length<=500&&!t.Description.Any(char.IsControl))
                .Select(t=>new BankAiCandidate(t.Id, BankAiPrivacy.Minimize(t.Description)))
                .Where(t=>t.Description.Length>0)
                .Take(BankTransactionAnalyzer.MaxBatchSize+1).ToArray();
            var batch=candidates.Take(BankTransactionAnalyzer.MaxBatchSize).ToArray();
            // Reserve paid attempts before contacting the provider, including failed attempts.
            // A transaction-scoped advisory lock serializes reservations across replicas.
            if(batch.Length>0)
            {
                await using var budgetTx=await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({org.ToString()}))",ct);
                var day=DateTimeOffset.UtcNow.UtcDateTime.Date;
                var limit=Math.Clamp(config.GetValue<int?>("AccountingAI:BankDailyBatchLimit")??10,1,100);
                var reserved=await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "BankAiDailyBudget" ("OrganizationId","Day","Attempts") VALUES ({org},{DateOnly.FromDateTime(day)},1)
                    ON CONFLICT ("OrganizationId","Day") DO UPDATE SET "Attempts"="BankAiDailyBudget"."Attempts"+1
                    WHERE "BankAiDailyBudget"."Attempts"<{limit}
                    """,ct);
                await budgetTx.CommitAsync(ct);
                if(reserved!=1)
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE "BankAiJobs" SET "State"='failed',"UpdatedAt"=now() WHERE "BatchId"={id} AND "State"='processing'
                        """,ct);
                    return;
                }
            }
            if(batch.Length>0)
            {
                var suggestions=await analyzer.ClassifyAsync(batch,ct);
                foreach(var (key,hint) in suggestions)
                    db.BankAiSuggestions.Add(new BankAiSuggestion {TransactionId=key,Queue=hint.Queue,Category=hint.Category,
                        Model=config["AccountingAI:Model"]??"gpt-6-luna",StrategyVersion=1,AnalyzedAt=DateTimeOffset.UtcNow});
            }
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            var state=candidates.Length>batch.Length?"queued":"done";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "BankAiJobs" SET "State"={state},"UpdatedAt"=now() WHERE "BatchId"={id} AND "State"='processing'
                """,ct);
            await tx.CommitAsync(ct);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)
        {
            logger.LogWarning("Bank AI job failed: {ErrorType}",ex.GetType().Name);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "BankAiJobs" SET "State"='failed',"UpdatedAt"=now() WHERE "BatchId"={id} AND "State"='processing'
                """,ct);
        }
    }
}
