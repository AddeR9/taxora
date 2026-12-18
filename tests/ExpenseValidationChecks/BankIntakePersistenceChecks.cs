using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;

internal static class BankIntakePersistenceChecks
{
    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    public static async Task RunAsync(DbContextOptions<TaxoraDb> options,Guid org,Guid owner,DateOnly today)
    {
        var account=new BankImportAccount{OrganizationId=org,CreatedByUserId=owner,Label="Intake test",NormalizedLabel="INTAKE TEST",Kind="business"};
        var firstDate=today.AddDays(-3).ToString("yyyy-MM-dd");
        var lastDate=today.AddDays(-2).ToString("yyyy-MM-dd");
        var csv=$"Date;Text;Amount\n{firstDate};Synthetic A;-20\n{lastDate};Synthetic B;30";
        var bytes=Encoding.UTF8.GetBytes(csv);
        var table=BankTableImport.Read(bytes,".csv").Table!;
        var nordea=BankIntakeEndpoints.RegistryTable(table,"Nordea");
        var seb=BankIntakeEndpoints.RegistryTable(table,"SEB");
        Check(nordea.Signature!=seb.Signature&&nordea.Signature!=table.Signature,"bank approvals are independently scoped");
        Check(BankIntakeEndpoints.RegistryTable(table,"Nordea").Signature==nordea.Signature,"bank format key deterministic");
        Check(BankIntakeEndpoints.RegistryTable(table,null).Signature==table.Signature,"unknown institute retains historical key");
        var mapping=BankTableImport.Suggest(table)!;
        var projection=BankTableImport.Project(table,mapping,today);
        Check(projection.Error is null&&projection.Count==2,"intake fixture validates");
        var row=new BankIntakeEndpoints.CaseRow{Id=Guid.NewGuid(),OrganizationId=org,UploadedBy=owner,FileName="synthetic.csv",Extension=".csv",Original=bytes,Sha256=Convert.ToHexString(SHA256.HashData(bytes)),Revision=Guid.NewGuid(),CreatedAt=DateTimeOffset.UtcNow};
        await using(var db=new TaxoraDb(options))
        {
            db.BankImportAccounts.Add(account);
            await db.SaveChangesAsync();
            var json=JsonSerializer.Serialize(mapping,new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankImportFormatVersions" ("Signature","Version","MappingJson","Enabled","ActorId","CreatedAt","InstituteHint")
                VALUES ({table.Signature},1,{json},true,{owner},{row.CreatedAt},'Nordea')
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankIntakeCases" ("Id","OrganizationId","UploadedBy","FileName","Extension","Sha256","Original","Revision","CreatedAt")
                VALUES ({row.Id},{org},{owner},{row.FileName},{row.Extension},{row.Sha256},{bytes},{row.Revision},{row.CreatedAt})
                """);
        }
        async Task Publish(bool commit)
        {
            await using var db=new TaxoraDb(options);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var outcome=await BankIntakeEndpoints.Publish(db,row,account.Id,owner,table,projection,1,"Synthetic approval",true,CancellationToken.None);
            Check(outcome is {Duplicate:false},"valid intake creates batch");
            if(commit)await tx.CommitAsync();else await tx.RollbackAsync();
        }
        await Publish(false);
        await using(var db=new TaxoraDb(options))
        {
            Check(!await db.BankImportBatches.AnyAsync(b=>b.AccountId==account.Id),"rollback leaves no bank batch");
            Check(await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "Id"={row.Id} AND "ResolvedAt" IS NULL""").SingleAsync()==1,"rollback preserves pending case");
            Check(await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "ReviewCompletionPush" WHERE "OrganizationId"={org}""").SingleAsync()==0,"rollback leaves no completion push");
        }
        await Publish(true);
        await using(var db=new TaxoraDb(options))
        {
            Check(await db.Database.SqlQuery<string>($"""SELECT "InstituteHint" AS "Value" FROM "BankImportFormatVersions" WHERE "Signature"={table.Signature} AND "Version"=1""").SingleAsync()=="Nordea","reviewed institute persists with format version");
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "BankImportFormatVersions" SET "InstituteHint"='SEB' WHERE "Signature"={table.Signature} AND "Version"=1""");
                throw new InvalidOperationException("reviewed institute history must be immutable");
            }
            catch(PostgresException e) when(e.SqlState=="23514"){}
            var batch=await db.BankImportBatches.SingleAsync(b=>b.AccountId==account.Id);
            Check(await db.BankImportTransactions.CountAsync(t=>t.BatchId==batch.Id)==2,"all validated rows persisted");
            Check(await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "Id"={row.Id} AND "BatchId"={batch.Id} AND "ResolvedAt" IS NOT NULL""").SingleAsync()==1,"case resolved against persisted batch");
            Check(await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "ReviewCompletionPush" p JOIN "ReportNotices" n ON n."Id"=p."NoticeId" WHERE p."OrganizationId"={org} AND p."UserId"={owner}""").SingleAsync()==1,"one durable inbox and push record");
            Check(await db.JournalEntries.CountAsync(j=>j.OrganizationId==org)==2,"intake does not book journal entries");
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "BankIntakeCases" SET "Revision"={Guid.NewGuid()} WHERE "Id"={row.Id}""");
                throw new InvalidOperationException("resolved case must be immutable");
            }
            catch(PostgresException e) when(e.SqlState=="23514"){}
        }
        // Replay must not infer ownership from an approved format.
        var replayCsv=$"Date;Text;Amount;Bank;Kontonummer;Valuta\n{today.AddDays(-8):yyyy-MM-dd};Synthetic C;-10;Nordea;001234567890;SEK\n{today.AddDays(-7):yyyy-MM-dd};Synthetic D;20;Nordea;001234567890;SEK";
        var replayBytes=Encoding.UTF8.GetBytes(replayCsv);
        var replayTable=BankIntakeEndpoints.RegistryTable(BankTableImport.Read(replayBytes,".csv").Table!,"Nordea");
        var replayMap=BankTableImport.Suggest(replayTable)!;
        var replayRow=new BankIntakeEndpoints.CaseRow{Id=Guid.NewGuid(),OrganizationId=org,UploadedBy=owner,FileName="Nordea synthetic.csv",Extension=".csv",Original=replayBytes,Sha256=Convert.ToHexString(SHA256.HashData(replayBytes)),Revision=Guid.NewGuid(),CreatedAt=DateTimeOffset.UtcNow};
        await using(var db=new TaxoraDb(options))
        {
            var json=JsonSerializer.Serialize(replayMap,new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankImportFormatVersions" ("Signature","Version","MappingJson","Enabled","ActorId","CreatedAt","InstituteHint")
                VALUES ({replayTable.Signature},1,{json},true,{owner},{replayRow.CreatedAt},'Nordea')
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankIntakeCases" ("Id","OrganizationId","UploadedBy","FileName","Extension","Sha256","Original","Revision","CreatedAt")
                VALUES ({replayRow.Id},{org},{owner},{replayRow.FileName},{replayRow.Extension},{replayRow.Sha256},{replayBytes},{replayRow.Revision},{replayRow.CreatedAt})
                """);
            await using(var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                Check(await BankIntakeEndpoints.TryApprovedImport(db,replayRow,owner,true,CancellationToken.None) is null,"approved format alone cannot replay");
                await tx.CommitAsync();
            }
            var key=BankTableImport.VerifiedIdentityKey(replayTable,replayMap,org)!;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "BankIntakeAccountBindings" ("OrganizationId","Signature","Version","IdentityKey","AccountId","ActorId","CreatedAt")
                VALUES ({org},{replayTable.Signature},1,{key},{account.Id},{owner},{replayRow.CreatedAt})
                """);
            await using(var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                Check(await BankIntakeEndpoints.TryApprovedImport(db,replayRow,owner,true,CancellationToken.None,blindTest:true) is null,"blind test blocks replay even with approved format and verified binding");
                Check(await BankIntakeEndpoints.TryApprovedImport(db,replayRow,owner,true,CancellationToken.None) is not null,"approved scoped format and binding replay");
                await tx.CommitAsync();
            }
            Check(await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "BankIntakeCases" WHERE "Id"={replayRow.Id} AND "ResolvedAt" IS NOT NULL""").SingleAsync()==1,"replay resolves original case");
        }
        Console.WriteLine("Bank intake transaction, immutable history and completion notification checks passed.");
    }
}
