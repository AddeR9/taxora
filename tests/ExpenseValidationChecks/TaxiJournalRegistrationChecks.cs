using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Application.Payments;
using Taxora.Infrastructure.Persistence.Payments;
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
        await RunCaseAsync(options,date,false);
        await RunCaseAsync(options,date,true);
    }
    private static async Task RunCaseAsync(DbContextOptions<TaxoraDb> options,DateOnly date,bool atomic)
    {
        var ct=CancellationToken.None;var clock=TimeProvider.System;
        var org=Guid.NewGuid();var owner=Guid.NewGuid();var year=Guid.NewGuid();var profile=Guid.NewGuid();
        var expenseId=Guid.NewGuid();var expenseRevision=Guid.NewGuid();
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
            db.AccountingDocuments.Add(new()
            {
                Id=expenseId,Revision=expenseRevision,OrganizationId=org,UploadedByUserId=owner,FileName="invoice.pdf",
                ContentType="application/pdf",ObjectKey="fixture/"+expenseId,Sha256=expenseId.ToString("N").PadRight(64,'0'),
                ByteLength=100,Kind="invoice",AnalysisState="sorted",PostingHintState="done",DocumentDate=date,Period=month,
                Supplier="Workshop AB",Currency="SEK",GrossAmount=100m,VatAmount=20m,PostingHintsJson=JsonSerializer.Serialize(
                    new PostingHint("vehicle_repair","5613",null,"unknown","test","invoice",false),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))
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
        var payment=new RegisterManualPaymentRequest(org,owner,expenseId,expenseRevision,Guid.NewGuid(),Guid.NewGuid(),date,100m,true);
        Check((await new RegisterManualPayment(new EfManualPaymentStore(options),clock).ExecuteAsync(payment,ct)).Error==
            ManualPaymentError.None,"existing expense payment admitted");
        var expense=new BookCashExpenseRequest(new RegisterJournalEntryRequest(org,owner,Guid.NewGuid(),Guid.NewGuid(),expenseRevision,
                revision,Guid.NewGuid(),"Synthetic historical expense","1930",20m,true,true,true,true),
            expenseId,payment.AllocationId,payment.PaymentId,year,date,100m,"5613");
        var bookedExpense=await new BookCashExpense(new EfCashExpenseBookingStore(options),clock).ExecuteAsync(expense,ct);
        Check(bookedExpense.Error==JournalRegistrationError.None && bookedExpense.RegistrationNumber==1,"expense starts shared sequence");
        var report=TaxiIncomeReportPolicy.FromPlatform(origin,new IncomeStatement("uber",month,
            month.AddMonths(1).AddDays(-1),"SEK",1060m,null,null,null,250m,60m,null,null,null,"synthetic")).Report!;
        TaxiIncomeIdentity Identity(TaxiIncomeEventKind kind)=>new(Guid.NewGuid(),origin,
            new(TaxiIncomeProvider.Uber,"fixture-account",kind,Guid.NewGuid().ToString("N")),Guid.NewGuid());
        var collection=Identity(TaxiIncomeEventKind.IntermediaryCollection);
        var fee=Identity(TaxiIncomeEventKind.DomesticFeeOffset);
        var payout=Identity(TaxiIncomeEventKind.Payout);
        if(!atomic)
            Check((await new ReserveTaxiIncomeIdentities(new EfTaxiIncomeIdentityStore(options),clock)
                .ExecuteAsync(new(org,owner,[collection,fee,payout]),ct)).Error==TaxiIncomeIdentityError.None,"reserve event identities");
        var reservation=Guid.NewGuid();
        var reserve=new ReserveTaxiPayout(new EfTaxiPayoutReservationStore(options),clock);
        if(!atomic)
            Check((await reserve.ExecuteAsync(new(org,owner,reservation,payout.Id,
                new(report,new(origin,payout.Id,810m,date,date,credit.Description,true)),credit.Id),ct)).Error==
                TaxiPayoutReservationError.None,"reserve payout");
        TaxiIncomeEventFacts Facts(TaxiIncomeIdentity i,decimal amount,decimal vat,string accountCode)=>
            new(origin,i.Id,i.EvidenceId,i.Key.Kind,date,amount,vat,accountCode,"1580",
                TreatmentVerified:true,NoPriorRecognition:true,DistinctEventVerified:true,AccountsVerified:true);
        var request=new RegisterTaxiJournalRequest(new(org,owner,reservation,report,
            Facts(collection,1060m,60m,"3043"),Facts(fee,250m,50m,"6050"),Facts(payout,810m,0m,"1931")),profile,revision,true);
        var service=new RegisterTaxiJournal(new EfTaxiJournalRegistrationStore(options),clock);
        var partial=request with {Settlement=request.Settlement with
            {Collection=request.Settlement.Collection with {Amount=530m,Vat=30m},
             Fee=request.Settlement.Fee! with {Amount=125m,Vat=25m},
             Payout=request.Settlement.Payout with {Amount=405m}}};
        Check((await service.ExecuteAsync(partial,ct)).Error==TaxiJournalRegistrationError.OutsidePilot,
            "a balanced partial settlement cannot consume a full monthly report");
        var mixed=TaxiIncomeReportPolicy.FromPlatform(origin,new IncomeStatement("uber",month,
            month.AddMonths(1).AddDays(-1),"SEK",1060m,10m,null,null,250m,60m,null,null,null,"synthetic")).Report!;
        Check(!RegisterTaxiJournal.InPilot(request.Settlement with {Report=mixed}),
            "reported mixed income not silently omitted");
        if(!atomic)
        {
            Check((await service.ExecuteAsync(request with {Confirmed=false},ct)).Error==TaxiJournalRegistrationError.InvalidRequest,"explicit internal admission required");
            Check((await service.ExecuteAsync(request with {ExpectedPeriodRevision=Guid.NewGuid()},ct)).Error==TaxiJournalRegistrationError.Conflict,"stale period blocked");
            Check((await service.ExecuteAsync(request with {ExpectedProfileId=Guid.NewGuid()},ct)).Error==TaxiJournalRegistrationError.Conflict,"stale profile blocked");
            Check((await service.ExecuteAsync(request with {Settlement=request.Settlement with
                {Collection=request.Settlement.Collection with {DistinctEventVerified=null}}},ct)).Error==
                TaxiJournalRegistrationError.NeedsEvidence,"missing evidence blocked");
            var results=await Task.WhenAll(service.ExecuteAsync(request,ct),service.ExecuteAsync(request,ct));
            Check(results.Count(x=>x.Error==TaxiJournalRegistrationError.None)==1,"one concurrent registration succeeds");
            Check(results.Single(x=>x.Error==TaxiJournalRegistrationError.None).RegistrationNumbers!.SequenceEqual(new long[]{2,3,4}),"taxi entries continue expense registration sequence");
        }
        else
        {
            var runRequest=new TaxiIncomeProcessingRequest(org,owner,origin.ReportId,origin.SourceRevision,month);
            var evidence=new VerifiedTaxiIncomeSettlement(request,[collection,fee,payout],
                new(origin,payout.Id,810m,date,date,credit.Description,true));
            var automationStore=new EfTaxiIncomeAutomationStore(options);
            RunTaxiIncomeAccounting Runner(TaxiIncomeEvidenceResult result,bool enabled=true)=>
                new(new FixtureEvidence(result),automationStore,clock,enabled);
            var ready=new TaxiIncomeEvidenceResult(TaxiIncomeDecisionState.EvidenceReady,evidence);
            var monthly=new MonthlyTaxiIncomeEvidenceSource(new FixtureMonthly(new(TaxiIncomeOverviewError.None,
                [new(origin.ReportId,TaxiIncomeProvider.Uber,report)])));
            Check((await new RunTaxiIncomeAccounting(monthly,automationStore,clock,true).ExecuteAsync(runRequest,ct)).State==
                TaxiIncomeDecisionState.ProviderEvidenceMissing,"real monthly adapter never creates event evidence");
            Check((await Runner(ready,false).ExecuteAsync(runRequest,ct)).State==TaxiIncomeDecisionState.AutomationDisabled,
                "automatic registration is disabled by default");
            Check((await Runner(new(TaxiIncomeDecisionState.HumanHold)).ExecuteAsync(runRequest,ct)).State==
                TaxiIncomeDecisionState.HumanHold,"trusted source human hold blocks automation");
            Check((await Runner(ready).ExecuteAsync(runRequest with {ExpectedSourceRevision=Guid.NewGuid()},ct)).State==
                TaxiIncomeDecisionState.Conflict,"stale evidence from adapter blocked");
            await using(var db=new TaxoraDb(options))
                await db.AccountingDocuments.Where(d=>d.Id==origin.ReportId).ExecuteUpdateAsync(set=>set
                    .SetProperty(d=>d.Revision,Guid.NewGuid()),ct);
            Check((await Runner(ready).ExecuteAsync(runRequest,ct)).State==TaxiIncomeDecisionState.HumanHold,
                "existing human edit invalidates old revision inside writer");
            await using(var db=new TaxoraDb(options))
                await db.AccountingDocuments.Where(d=>d.Id==origin.ReportId).ExecuteUpdateAsync(set=>set
                    .SetProperty(d=>d.Revision,origin.SourceRevision),ct);
            var stale=ready with {Evidence=evidence with {Registration=request with {ExpectedProfileId=Guid.NewGuid()}}};
            Check((await Runner(stale).ExecuteAsync(runRequest,ct)).State==TaxiIncomeDecisionState.Conflict,
                "late journal rejection rolls back full transaction");
            await using(var db=new TaxoraDb(options))
            {
                Check(!await db.TaxiIncomeIdentities.AnyAsync(i=>i.OrganizationId==org,ct) &&
                    !await db.TaxiPayoutReservations.AnyAsync(i=>i.OrganizationId==org,ct),"failed path leaves no claims");
                Check(await db.Database.SqlQuery<int>($"""
                    SELECT count(*)::integer AS "Value" FROM "JournalRegistrationNumbers" WHERE "OrganizationId"={org}
                    """).SingleAsync(ct)==1,"failed path leaves no journal numbers");
            }
            var missing=ready with {Evidence=evidence with {PayoutExpectation=evidence.PayoutExpectation with {Reference="unmatched"}}};
            Check((await Runner(missing).ExecuteAsync(runRequest,ct)).State==TaxiIncomeDecisionState.BankMatchMissing,
                "unmatched payout never books");
            var runs=await Task.WhenAll(Runner(ready).ExecuteAsync(runRequest,ct),Runner(ready).ExecuteAsync(runRequest,ct));
            Check(runs.Count(x=>x.State==TaxiIncomeDecisionState.Registered)==1 &&
                runs.Single(x=>x.State==TaxiIncomeDecisionState.Registered).RegistrationNumbers!.SequenceEqual(new long[]{2,3,4}),
                "one atomic source-to-bank-to-journal winner");
            Check((await Runner(ready).ExecuteAsync(runRequest,ct)).State==TaxiIncomeDecisionState.JournalHistory,
                "retry recognizes journal instead of matching bank again");
        }
        var journal=await new GetAccountingJournal(new EfAccountingJournalReader(options)).ExecuteAsync(new(org,owner,date.Year,date.Month),ct);
        Check(journal.Error==AccountingJournalError.None && journal.Page!.Entries.Count==4 &&
            journal.Page.Entries.Select(e=>e.RegistrationNumber).SequenceEqual(new long[]{1,2,3,4}) &&
            journal.Page.Entries.All(e=>e.TotalDebit==e.TotalCredit),"one journal contains all three balanced events");
        var lines=journal.Page!.Entries.Where(e=>e.DocumentId==origin.ReportId).SelectMany(e=>e.Lines).ToArray();
        Check(lines.Where(l=>l.Account=="1580").Sum(l=>l.Debit-l.Credit)==0m &&
            lines.Single(l=>l.Account=="1931").Debit==810m &&
            lines.Single(l=>l.Account=="2631").Credit==60m &&
            lines.Single(l=>l.Account=="2641").Debit==50m,"clearing, bank and VAT exact");
        Check((await reserve.ReleaseAsync(new(org,owner,reservation),ct)).Error==TaxiPayoutReservationError.Conflict,"consumed reservation cannot release");
        Check((await service.ExecuteAsync(request,ct)).Error==TaxiJournalRegistrationError.AlreadyRegistered,"repeat blocked");
        await using(var db=new TaxoraDb(options))
        {
            try
            {
                await db.AccountingDocuments.Where(d=>d.Id==origin.ReportId)
                    .ExecuteUpdateAsync(s=>s.SetProperty(d=>d.Revision,Guid.NewGuid()),ct);
                throw new Exception("Expected posted source guard");
            }
            catch(PostgresException e) when(e.SqlState=="23514") {}
        }
        var correction=new ReverseTaxiJournalRequest(org,owner,reservation,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            revision,date,"Synthetic incorrect registration",true);
        var reverser=new ReverseTaxiJournal(new EfTaxiJournalReversalStore(options),clock);
        Check((await reverser.ExecuteAsync(correction with {Reason=""},ct)).Error==JournalCorrectionError.InvalidRequest,"reason mandatory");
        Check((await reverser.ExecuteAsync(correction with {OrganizationId=Guid.NewGuid()},ct)).Error==JournalCorrectionError.NotAuthorized,"cross tenant reversal rejected");
        Check((await reverser.ExecuteAsync(correction with {ExpectedPeriodRevision=Guid.NewGuid()},ct)).Error==JournalCorrectionError.StaleRevision,"stale reversal period blocked");
        Check((await reverser.ExecuteAsync(correction with {FeeReversalId=null},ct)).Error==JournalCorrectionError.UnsupportedCorrection,"no partial reversal");
        var corrections=await Task.WhenAll(reverser.ExecuteAsync(correction,ct),reverser.ExecuteAsync(correction,ct));
        Check(corrections.Count(x=>x.Error==JournalCorrectionError.None)==1 &&
            corrections.Single(x=>x.Error==JournalCorrectionError.None).RegistrationNumbers!.SequenceEqual(new long[]{5,6,7}),
            "atomic reversal uses next shared numbers once");
        var corrected=await new GetAccountingJournal(new EfAccountingJournalReader(options)).ExecuteAsync(new(org,owner,date.Year,date.Month),ct);
        Check(corrected.Error==AccountingJournalError.None && corrected.Page!.Entries.Count==7,"originals and corrections retained");
        var originalEntries=corrected.Page!.Entries.Where(e=>e.DocumentId==origin.ReportId && e.Kind==JournalEntryKind.Original).ToArray();
        var reversalEntries=corrected.Page.Entries.Where(e=>e.Kind==JournalEntryKind.Reversal).ToArray();
        Check(originalEntries.Length==3 && reversalEntries.Length==3 &&
            reversalEntries.All(e=>originalEntries.Any(o=>o.Id==e.OriginalEntryId && o.ReversalId==e.Id &&
                o.RegistrationNumber==e.OriginalRegistrationNumber && o.Lines.Count==e.Lines.Count &&
                o.Lines.Zip(e.Lines).All(pair=>pair.First.Account==pair.Second.Account &&
                    pair.First.Debit==pair.Second.Credit && pair.First.Credit==pair.Second.Debit))),"exact original line inverses and links");
        Check(corrected.Page.Entries.Where(e=>e.DocumentId==origin.ReportId).SelectMany(e=>e.Lines)
            .GroupBy(l=>l.Account).All(g=>g.Sum(l=>l.Debit-l.Credit)==0m),"reversal zeroes erroneous registration");
        Check((await reserve.ReleaseAsync(new(org,owner,reservation),ct)).Error==TaxiPayoutReservationError.Conflict,"bank evidence stays consumed after reversal");
        Check((await new EfTaxiPayoutEvidenceReader(options).ReadAsync(new(org,owner,reservation),ct)).State==
            TaxiPayoutEvidenceState.Conflict,"consumed evidence not reusable");
        Check((await reverser.ExecuteAsync(correction,ct)).Error==JournalCorrectionError.AlreadyReversed,"repeat correction blocked");
        Check((await new AccountingWorkspace(new EfAccountingWorkspaceStore(options),clock)
            .LockPeriodAsync(new(org,owner,year,date.Month,revision,Guid.NewGuid(),true),ct)).Error==
            AccountingWorkspaceError.Conflict,"unresolved correction prevents period lock");
        var replacement=new ReplaceTaxiJournalRequest(org,owner,reservation,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            revision,date,"3043","6040",true);
        var replacer=new ReplaceTaxiJournal(new EfTaxiJournalReplacementStore(options),clock);
        Check((await replacer.ExecuteAsync(replacement with {ConfirmedAccountsAndUnchangedFacts=false},ct)).Error==
            JournalCorrectionError.InvalidRequest,"replacement needs verified accounts and unchanged facts");
        Check((await replacer.ExecuteAsync(replacement with {OrganizationId=Guid.NewGuid()},ct)).Error==
            JournalCorrectionError.NotAuthorized,"cross tenant replacement blocked");
        Check((await replacer.ExecuteAsync(replacement with {ExpectedPeriodRevision=Guid.NewGuid()},ct)).Error==
            JournalCorrectionError.StaleRevision,"replacement stale period blocked");
        Check((await replacer.ExecuteAsync(replacement with {FeeAccount="6050"},ct)).Error==
            JournalCorrectionError.UnsupportedCorrection,"no-op replacement blocked");
        Check((await replacer.ExecuteAsync(replacement with {FeeAccount="2641"},ct)).Error==
            JournalCorrectionError.InvalidRequest,"VAT account cannot replace fee expense");
        var replacements=await Task.WhenAll(replacer.ExecuteAsync(replacement,ct),replacer.ExecuteAsync(replacement,ct));
        Check(replacements.Count(x=>x.Error==JournalCorrectionError.None)==1 &&
            replacements.Single(x=>x.Error==JournalCorrectionError.None).RegistrationNumbers!.SequenceEqual(new long[]{8,9,10}),
            "atomic replacement continues shared numbering once");
        var replaced=await new GetAccountingJournal(new EfAccountingJournalReader(options)).ExecuteAsync(new(org,owner,date.Year,date.Month),ct);
        Check(replaced.Error==AccountingJournalError.None && replaced.Page!.Entries.Count==10,"replacement and entire history visible");
        var replacementEntries=replaced.Page!.Entries.Where(e=>e.Kind==JournalEntryKind.Replacement).ToArray();
        Check(replacementEntries.Length==3 && replacementEntries.All(e=>replaced.Page.Entries.Any(o=>
            o.Kind==JournalEntryKind.Original && o.Id==e.OriginalEntryId && o.ReplacementId==e.Id && o.ReversalId==e.ReversalId) &&
            replaced.Page.Entries.Any(o=>o.Kind==JournalEntryKind.Reversal && o.Id==e.ReversalId && o.ReplacementId==e.Id)),
            "replacement linked to both original and reversal");
        var net=replaced.Page.Entries.Where(e=>e.DocumentId==origin.ReportId).SelectMany(e=>e.Lines)
            .GroupBy(l=>l.Account).ToDictionary(g=>g.Key,g=>g.Sum(l=>l.Debit-l.Credit));
        Check(net["1580"]==0m && net["1931"]==810m && net["2631"]==-60m && net["2641"]==50m &&
            net["3043"]==-1000m && net["6050"]==0m && net["6040"]==200m,
            "only corrected expense account changes, bank and VAT preserved");
        Check((await reserve.ReleaseAsync(new(org,owner,reservation),ct)).Error==TaxiPayoutReservationError.Conflict,
            "replacement does not release consumed bank evidence");
        Check((await replacer.ExecuteAsync(replacement,ct)).Error==JournalCorrectionError.Conflict,"replacement retry cannot duplicate");
        Check((await new AccountingWorkspace(new EfAccountingWorkspaceStore(options),clock)
            .LockPeriodAsync(new(org,owner,year,date.Month,revision,Guid.NewGuid(),true),ct)).Error==
            AccountingWorkspaceError.None,"resolved correction no longer blocks internal period lock");
        if(atomic)
        {
            var process=new RunTaxiIncomeAccounting(new FixtureEvidence(new(TaxiIncomeDecisionState.EvidenceReady,
                new(request,[collection,fee,payout],new(origin,payout.Id,810m,date,date,credit.Description,true)))),
                new EfTaxiIncomeAutomationStore(options),clock,true);
            Check((await process.ExecuteAsync(new(org,owner,origin.ReportId,origin.SourceRevision,month),ct)).State==
                TaxiIncomeDecisionState.ReplacementHistory,"corrected source cannot auto-book again");
        }
        Console.WriteLine("Taxi journal registration, shared reader, reversal and account replacement checks passed (atomic="+atomic+").");
    }

    private sealed class FixtureEvidence(TaxiIncomeEvidenceResult result):ITaxiIncomeEvidenceSource
    {
        public Task<TaxiIncomeEvidenceResult> ReadAsync(TaxiIncomeProcessingRequest r,CancellationToken ct)=>Task.FromResult(result);
    }
    private sealed class FixtureMonthly(TaxiIncomeSourcesResult result):ITaxiIncomeOverviewSource
    {
        public Task<TaxiIncomeSourcesResult> ReadAsync(TaxiIncomeOverviewRequest r,CancellationToken ct)=>Task.FromResult(result);
    }
}
