using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class TaxiIncomeIdentityPersistenceChecks
{
    private static void Check(bool ok,string label)
    { if(!ok) throw new Exception("Failed: "+label); }

    // Only the generated disposable populated-upgrade database.
    public static async Task RunAsync(DbContextOptions<TaxoraDb> options,Guid org,Guid owner,DateOnly date)
    {
        var ct=CancellationToken.None;
        var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var viewer=Guid.NewGuid();
        await using(var db=new TaxoraDb(options))
        {
            Check(!await db.TaxiIncomeIdentities.AnyAsync(ct),"migration creates no identities");
            db.Users.Add(new TaxoraUser{Id=viewer,Email=viewer+"@example.invalid",
                NormalizedEmail=(viewer+"@example.invalid").ToUpperInvariant()});
            db.OrganizationMembers.Add(new OrganizationMember{OrganizationId=org,UserId=viewer,Role="viewer"});
            db.AccountingDocuments.Add(new AccountingDocument
            {
                Id=origin.ReportId,Revision=origin.SourceRevision,OrganizationId=org,UploadedByUserId=owner,
                FileName="synthetic-income.pdf",ContentType="application/pdf",ObjectKey="fixture/"+origin.ReportId,
                Sha256=origin.ReportId.ToString("N").PadRight(64,'0'),ByteLength=100,
                Kind="other",AnalysisState="income_review",Supplier="Uber",Currency="SEK",
                IncomeStatementJson="{}",Period=new(date.Year,date.Month,1)
            });
            await db.SaveChangesAsync(ct);
        }
        var service=new ReserveTaxiIncomeIdentities(new EfTaxiIncomeIdentityStore(options),TimeProvider.System);
        TaxiIncomeIdentity Identity(string key)=>new(Guid.NewGuid(),origin,
            new(TaxiIncomeProvider.Uber,"synthetic-account",TaxiIncomeEventKind.IntermediaryCollection,key),Guid.NewGuid());
        var first=Identity("event-1");
        Task<TaxiIncomeIdentityResult> Reserve(params TaxiIncomeIdentity[] identities)=>
            service.ExecuteAsync(new(org,owner,identities),ct);

        Check((await service.ExecuteAsync(new(org,viewer,[first]),ct)).Error==TaxiIncomeIdentityError.NotAuthorized,
            "viewer cannot reserve identity");
        Check((await Reserve(first with {Origin=origin with {SourceRevision=Guid.NewGuid()}})).Error==
            TaxiIncomeIdentityError.StaleSource,"stale revision rejected");
        Check((await Reserve(first with {Key=first.Key with {ExternalEventKey=" "}})).Error==
            TaxiIncomeIdentityError.InvalidRequest,"blank external key rejected");
        Check((await Reserve(first with {Origin=origin with {OrganizationId=Guid.NewGuid()}})).Error==
            TaxiIncomeIdentityError.InvalidRequest,"foreign identity rejected");
        var retry=first with {Id=Guid.NewGuid()};
        var race=await Task.WhenAll(Reserve(first),Reserve(retry));
        Check(race.Any(r=>r.Error==TaxiIncomeIdentityError.None),"at least one concurrent reservation succeeds");
        var stored=(await Reserve(first)).IdentityIds?.Single();
        Check(stored.HasValue && (await Reserve(retry)).IdentityIds?.Single()==stored,
            "same evidence retry returns stable identity");
        Check((await Reserve(Identity("event-2"),first with {Id=Guid.NewGuid(),EvidenceId=Guid.NewGuid()}))
            .Error==TaxiIncomeIdentityError.Conflict,"conflicting evidence rejects entire batch");
        await using(var db=new TaxoraDb(options))
        {
            Check(await db.TaxiIncomeIdentities.CountAsync(ct)==1,"one stable identity and no partial batch");
            Check(await db.JournalEntries.CountAsync(j=>j.OrganizationId==org,ct)==2,
                "identity reservation does not register journal entries");
            try
            {
                await db.TaxiIncomeIdentities.Where(i=>i.Id==stored!.Value)
                    .ExecuteUpdateAsync(s=>s.SetProperty(i=>i.ExternalEventKey,"changed"),ct);
                throw new Exception("Expected immutable identity update rejection");
            }
            catch(PostgresException e) when(e.SqlState=="23514") {}
        }
        var newRevision=Guid.NewGuid();
        await using(var db=new TaxoraDb(options))
            await db.AccountingDocuments.Where(d=>d.Id==origin.ReportId)
                .ExecuteUpdateAsync(s=>s.SetProperty(d=>d.Revision,newRevision),ct);
        Check((await Reserve(first with {Id=Guid.NewGuid(),Origin=origin with {SourceRevision=newRevision}}))
            .Error==TaxiIncomeIdentityError.Conflict,"reimported source cannot get a new identity for same event");
        Console.WriteLine("Taxi income identity persistence and atomicity checks passed.");
    }
}
