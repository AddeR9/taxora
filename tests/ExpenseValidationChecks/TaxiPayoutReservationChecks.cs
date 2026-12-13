using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class TaxiPayoutReservationChecks
{
    private static void Check(bool ok,string label)
    { if(!ok) throw new Exception("Failed: "+label); }

    public static async Task RunAsync(DbContextOptions<TaxoraDb> options,Guid org,Guid owner,DateOnly date)
    {
        var ct=CancellationToken.None;
        var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var account=new BankImportAccount{OrganizationId=org,CreatedByUserId=owner,Kind="business",Label="Taxi payout fixture",NormalizedLabel="TAXI PAYOUT FIXTURE"};
        var batch=new BankImportBatch{AccountId=account.Id,CreatedByUserId=owner,PeriodStart=date,PeriodEnd=date,
            Fingerprint=Guid.NewGuid().ToString("N").PadRight(64,'0'),OriginalCsv="synthetic",RowCount=1};
        var credit=new BankImportTransaction{BatchId=batch.Id,RowNumber=1,Amount=810m,BookingDate=date,Description="synthetic-payout-ref"};
        await using(var db=new TaxoraDb(options))
        {
            Check(!await db.TaxiPayoutReservations.AnyAsync(ct),"migration creates no payout claims");
            db.AccountingDocuments.Add(new AccountingDocument
            {
                Id=origin.ReportId,Revision=origin.SourceRevision,OrganizationId=org,UploadedByUserId=owner,
                FileName="synthetic-payout.pdf",ContentType="application/pdf",ObjectKey="fixture/"+origin.ReportId,
                Sha256=origin.ReportId.ToString("N").PadRight(64,'0'),ByteLength=100,
                Kind="other",AnalysisState="income_review",Supplier="Uber",Currency="SEK",
                IncomeStatementJson="{}",Period=new(date.Year,date.Month,1)
            });
            db.BankImportAccounts.Add(account);db.BankImportBatches.Add(batch);db.BankImportTransactions.Add(credit);
            await db.SaveChangesAsync(ct);
            db.BankLedgerMappings.Add(new(){Id=Guid.NewGuid(),OrganizationId=org,BankAccountId=account.Id,
                LedgerAccount="1931",AssignedBy=owner,AssignedAt=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync(ct);
        }
        var month=new DateOnly(date.Year,date.Month,1);
        var report=TaxiIncomeReportPolicy.FromPlatform(origin,new IncomeStatement("uber",month,
            month.AddMonths(1).AddDays(-1),"SEK",1060m,null,null,null,250m,60m,null,null,null,"synthetic")).Report!;
        var ids=new ReserveTaxiIncomeIdentities(new EfTaxiIncomeIdentityStore(options),TimeProvider.System);
        TaxiIncomeIdentity Identity(string key)=>new(Guid.NewGuid(),origin,
            new(TaxiIncomeProvider.Uber,"fixture-account",TaxiIncomeEventKind.Payout,key),Guid.NewGuid());
        var first=Identity("payout-1");var second=Identity("payout-2");
        Check((await ids.ExecuteAsync(new(org,owner,[first,second]),ct)).Error==TaxiIncomeIdentityError.None,
            "synthetic independent payout identities reserved");
        ReserveTaxiPayoutRequest Request(TaxiIncomeIdentity i)=>new(org,owner,Guid.NewGuid(),i.Id,
            new(report,new(origin,i.Id,810m,date,date,"synthetic-payout-ref",true)),credit.Id);
        var a=Request(first);var b=Request(second);
        var service=new ReserveTaxiPayout(new EfTaxiPayoutReservationStore(options),TimeProvider.System);
        var wrong=a with {Candidate=a.Candidate with {Expectation=a.Candidate.Expectation with {Reference="not-the-bank-reference"}}};
        Check((await service.ExecuteAsync(wrong,ct)).Error==TaxiPayoutReservationError.Conflict,"bank evidence rechecked");
        var race=await Task.WhenAll(service.ExecuteAsync(a,ct),service.ExecuteAsync(b,ct));
        Check(race.Count(x=>x.Error==TaxiPayoutReservationError.None)==1,"one active claim for competing payouts");
        var winner=race[0].Error==TaxiPayoutReservationError.None?a:b;
        var loser=winner==a?b:a;
        Check((await service.ExecuteAsync(winner,ct)).ReservationId==winner.ReservationId,"same request is idempotent");
        var evidenceReader=new EfTaxiPayoutEvidenceReader(options);
        var bankEvidence=await evidenceReader.ReadAsync(new(org,owner,winner.ReservationId),ct);
        Check(bankEvidence.State==TaxiPayoutEvidenceState.BankEvidenceComplete &&
            bankEvidence.Snapshot?.Credit.TransactionId==credit.Id &&
            bankEvidence.Snapshot.Credit.LedgerAccount=="1931" && !bankEvidence.Snapshot.Credit.Available,
            "actual reserved bank movement and mapping revalidated");
        Check((await evidenceReader.ReadAsync(new(Guid.NewGuid(),owner,winner.ReservationId),ct)).State==
            TaxiPayoutEvidenceState.NotAuthorized,"evidence reader enforces tenant membership");
        var search=new FindTaxiPayouts(new EfTaxiPayoutBankSource(options));
        var match=await search.ExecuteAsync(new(org,owner,[winner.Candidate]),ct);
        Check(match.Matches?.Single().Match.State==TaxiPayoutMatchState.Conflict,"active bank claim hidden from suggestions");
        await using(var db=new TaxoraDb(options))
        {
            db.BankTransactionReviews.Add(new(){TransactionId=credit.Id,Version=1,Decision="other",ReviewedByUserId=owner});
            try {await db.SaveChangesAsync(ct);throw new Exception("Expected bank guard");}
            catch(DbUpdateException e) when(e.InnerException is PostgresException {SqlState:"23514"}) {}
        }
        Check((await service.ReleaseAsync(new(org,owner,winner.ReservationId),ct)).Error==TaxiPayoutReservationError.None,
            "audited release before posting");
        Check((await evidenceReader.ReadAsync(new(org,owner,winner.ReservationId),ct)).State==
            TaxiPayoutEvidenceState.Released,"released evidence is never usable");
        Check((await service.ExecuteAsync(loser,ct)).Error==TaxiPayoutReservationError.None,"released bank credit can be reserved again");
        // Later imported duplicates must invalidate the read evidence.
        var duplicateBatch=new BankImportBatch{AccountId=account.Id,CreatedByUserId=owner,PeriodStart=date,PeriodEnd=date,
            Fingerprint=Guid.NewGuid().ToString("N").PadRight(64,'0'),OriginalCsv="synthetic overlap",RowCount=1};
        await using(var db=new TaxoraDb(options))
        {
            db.BankImportBatches.Add(duplicateBatch);
            db.BankImportTransactions.Add(new(){BatchId=duplicateBatch.Id,RowNumber=1,Amount=810m,BookingDate=date,
                Description=credit.Description});
            await db.SaveChangesAsync(ct);
        }
        Check((await evidenceReader.ReadAsync(new(org,owner,loser.ReservationId),ct)).State==
            TaxiPayoutEvidenceState.Conflict,"later duplicate invalidates reserved bank evidence");
        Check((await service.ExecuteAsync(loser,ct)).Error==TaxiPayoutReservationError.Conflict,
            "retry cannot hide new ambiguity");
        await using(var db=new TaxoraDb(options))
        {
            Check(await db.TaxiPayoutReservations.CountAsync(ct)==2 &&
                await db.TaxiPayoutReservations.CountAsync(x=>x.ReleasedAt==null,ct)==1,"release history retained");
            Check(await db.JournalEntries.CountAsync(x=>x.OrganizationId==org,ct)==2,"reservation never posts");
        }
        Console.WriteLine("Taxi payout reservation persistence checks passed.");
    }
}
