using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class TaxiJournalRegistrationChecks
{
    private static void Check(bool value,string label)
    { if(!value) throw new Exception("Failed: "+label); }

    // Only the generated disposable populated-upgrade database.
    public static async Task RunAsync(DbContextOptions<TaxoraDb> options,DateOnly date)
    {
        var ct=CancellationToken.None;var clock=TimeProvider.System;
        var org=Guid.NewGuid();var owner=Guid.NewGuid();var year=Guid.NewGuid();var profile=Guid.NewGuid();
        var origin=new TaxiIncomeReportOrigin(org,Guid.NewGuid(),Guid.NewGuid());
        var month=new DateOnly(date.Year,date.Month,1);
        var account=new BankImportAccount{OrganizationId=org,CreatedByUserId=owner,Kind="business",Label="Taxi journal bank",NormalizedLabel="TAXI JOURNAL BANK"};
        var batch=new BankImportBatch{AccountId=account.Id,CreatedByUserId=owner,PeriodStart=date,PeriodEnd=date,
            Fingerprint=Guid.NewGuid().ToString("N").PadRight(64,'0'),OriginalCsv="synthetic",RowCount=1};
        var credit=new BankImportTransaction{BatchId=batch.Id,RowNumber=1,Amount=810m,BookingDate=date,Description="journal-fixture-ref"};
        await using(var db=new TaxoraDb(options))
        {
            db.Organizations.Add(new(){Id=org,DisplayName="Synthetic taxi journal fixture",LegalForm="sole_proprietorship"});
            db.Users.Add(new(){Id=owner,Email=owner+"@example.invalid",NormalizedEmail=(owner+"@example.invalid").ToUpperInvariant()});
            db.OrganizationMembers.Add(new(){OrganizationId=org,UserId=owner,Role="owner"});
            db.AccountingDocuments.Add(new()
            {
                Id=origin.ReportId,Revision=origin.SourceRevision,OrganizationId=org,UploadedByUserId=owner,
                FileName="synthetic-journal.pdf",ContentType="application/pdf",ObjectKey="fixture/"+origin.ReportId,
                Sha256=origin.ReportId.ToString("N").PadRight(64,'0'),ByteLength=100,
                Kind="other",AnalysisState="income_review",Supplier="Uber",Currency="SEK",IncomeStatementJson="{}",Period=month
            });
            db.BankImportAccounts.Add(account);db.BankImportBatches.Add(batch);db.BankImportTransactions.Add(credit);
            await db.SaveChangesAsync(ct);
        }
        Check((await new AccountingWorkspace(new EfAccountingWorkspaceStore(options),clock)
            .OpenYearAsync(new(org,owner,year,date.Year,true),ct)).Error==AccountingWorkspaceError.None,"open taxi fiscal year");
        Guid revision;
        await using(var db=new TaxoraDb(options))
        {
            db.OrganizationAccountingProfiles.Add(new(){Id=profile,OrganizationId=org,FiscalYearId=year,Version=1,
                Method=1,VatRegistration=1,VatPeriod=1,AttestedBy=owner,AttestedAt=clock.GetUtcNow()});
            db.BankLedgerMappings.Add(new(){Id=Guid.NewGuid(),OrganizationId=org,BankAccountId=account.Id,
                LedgerAccount="1931",AssignedBy=owner,AssignedAt=clock.GetUtcNow()});
            await db.SaveChangesAsync(ct);
            revision=await db.FiscalPeriods.Where(p=>p.FiscalYearId==year && p.Month==date.Month).Select(p=>p.Revision).SingleAsync(ct);
        }
        var report=TaxiIncomeReportPolicy.FromPlatform(origin,new IncomeStatement("uber",month,
            month.AddMonths(1).AddDays(-1),"SEK",1060m,null,null,null,250m,60m,null,null,null,"synthetic")).Report!;
        TaxiIncomeIdentity Identity(TaxiIncomeEventKind kind)=>new(Guid.NewGuid(),origin,
            new(TaxiIncomeProvider.Uber,"fixture-account",kind,Guid.NewGuid().ToString("N")),Guid.NewGuid());
        var collection=Identity(TaxiIncomeEventKind.IntermediaryCollection);
        var fee=Identity(TaxiIncomeEventKind.DomesticFeeOffset);
        var payout=Identity(TaxiIncomeEventKind.Payout);
        Check((await new ReserveTaxiIncomeIdentities(new EfTaxiIncomeIdentityStore(options),clock)
            .ExecuteAsync(new(org,owner,[collection,fee,payout]),ct)).Error==TaxiIncomeIdentityError.None,"reserve event identities");
        var reservation=Guid.NewGuid();
        var reserve=new ReserveTaxiPayout(new EfTaxiPayoutReservationStore(options),clock);
        Check((await reserve.ExecuteAsync(new(org,owner,reservation,payout.Id,
            new(report,new(origin,payout.Id,810m,date,date,credit.Description,true)),credit.Id),ct)).Error==
            TaxiPayoutReservationError.None,"reserve payout");
        TaxiIncomeEventFacts Facts(TaxiIncomeIdentity i,decimal amount,decimal vat,string accountCode)=>
            new(origin,i.Id,i.EvidenceId,i.Key.Kind,date,amount,vat,accountCode,"1580",
                TreatmentVerified:true,NoPriorRecognition:true,DistinctEventVerified:true,AccountsVerified:true);
        var request=new RegisterTaxiJournalRequest(new(org,owner,reservation,report,
            Facts(collection,1060m,60m,"3043"),Facts(fee,250m,50m,"6050"),Facts(payout,810m,0m,"1931")),profile,revision,true);
        var service=new RegisterTaxiJournal(new EfTaxiJournalRegistrationStore(options),clock);
        Check((await service.ExecuteAsync(request with {Confirmed=false},ct)).Error==TaxiJournalRegistrationError.InvalidRequest,"explicit internal admission required");
        Check((await service.ExecuteAsync(request with {ExpectedPeriodRevision=Guid.NewGuid()},ct)).Error==TaxiJournalRegistrationError.Conflict,"stale period blocked");
        Check((await service.ExecuteAsync(request with {ExpectedProfileId=Guid.NewGuid()},ct)).Error==TaxiJournalRegistrationError.Conflict,"stale profile blocked");
        Check((await service.ExecuteAsync(request with {Settlement=request.Settlement with
            {Collection=request.Settlement.Collection with {DistinctEventVerified=null}}},ct)).Error==
            TaxiJournalRegistrationError.NeedsEvidence,"missing evidence blocked");
        var results=await Task.WhenAll(service.ExecuteAsync(request,ct),service.ExecuteAsync(request,ct));
        Check(results.Count(x=>x.Error==TaxiJournalRegistrationError.None)==1,"one concurrent registration succeeds");
        Check(results.Single(x=>x.Error==TaxiJournalRegistrationError.None).RegistrationNumbers!.SequenceEqual(new long[]{1,2,3}),"shared registration sequence");
        var journal=await new GetAccountingJournal(new EfAccountingJournalReader(options)).ExecuteAsync(new(org,owner,date.Year,date.Month),ct);
        Check(journal.Error==AccountingJournalError.None && journal.Page!.Entries.Count==3 &&
            journal.Page.Entries.Select(e=>e.RegistrationNumber).SequenceEqual(new long[]{1,2,3}) &&
            journal.Page.Entries.All(e=>e.TotalDebit==e.TotalCredit),"one journal contains all three balanced events");
        var lines=journal.Page!.Entries.SelectMany(e=>e.Lines).ToArray();
        Check(lines.Where(l=>l.Account=="1580").Sum(l=>l.Debit-l.Credit)==0m &&
            lines.Single(l=>l.Account=="1931").Debit==810m &&
            lines.Single(l=>l.Account=="2631").Credit==60m &&
            lines.Single(l=>l.Account=="2641").Debit==50m,"clearing, bank and VAT exact");
        Check((await reserve.ReleaseAsync(new(org,owner,reservation),ct)).Error==TaxiPayoutReservationError.Conflict,"consumed reservation cannot release");
        Check((await service.ExecuteAsync(request,ct)).Error==TaxiJournalRegistrationError.AlreadyRegistered,"repeat blocked");
        Console.WriteLine("Taxi journal registration and shared reader checks passed.");
    }
}
