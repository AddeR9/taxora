using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Application.Payments;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

internal static class AccountingUpgradeChecks
{
    private const string Baseline = "20261212180000_LockedCorrectionWithdrawal";
    private const string JournalFoundation = "20261212235000_JournalPersistenceFoundation";
    private static void Check(bool value,string label)
    { if(!value) throw new Exception("Failed: "+label); }

    // Only the explicit disposable CI connection. A separate generated
    // database prevents downgrading or clearing the existing fixture.
    public static async Task RunAsync(string connection)
    {
        var cs=new NpgsqlConnectionStringBuilder(connection);
        if(cs.Database!="taxora_payments" || cs.Host!="localhost")
            throw new InvalidOperationException("Upgrade checks require the isolated CI payment database.");
        var name="taxora_upgrade_"+Guid.NewGuid().ToString("N");
        await using var control=new NpgsqlConnection(connection);
        await control.OpenAsync();
        await using(var create=new NpgsqlCommand("CREATE DATABASE "+name,control))
            await create.ExecuteNonQueryAsync();
        try
        {
            cs.Database=name;cs.Pooling=false;
            await VerifyAsync(new DbContextOptionsBuilder<TaxoraDb>().UseNpgsql(cs.ConnectionString).Options);
        }
        finally
        {
            // Generated identifier, owned exclusively by this invocation.
            await using var drop=new NpgsqlCommand("DROP DATABASE "+name,control);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task VerifyAsync(DbContextOptions<TaxoraDb> options)
    {
        var ct=CancellationToken.None;
        var clock=TimeProvider.System;
        var date=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(),"Europe/Stockholm").DateTime);
        var org=Guid.NewGuid();var owner=Guid.NewGuid();var year=Guid.NewGuid();
        var docA=Guid.NewGuid();var revA=Guid.NewGuid();var docB=Guid.NewGuid();var revB=Guid.NewGuid();
        var bank=new BankImportAccount{OrganizationId=org,CreatedByUserId=owner,Label="Upgrade bank",
            NormalizedLabel="UPGRADE BANK",Kind="business"};
        async Task Migrate(string? target)
        {
            await using var db=new TaxoraDb(options);
            await db.GetService<IMigrator>().MigrateAsync(target,ct);
        }
        await Migrate(Baseline);
        await using(var seed=new TaxoraDb(options))
        {
            var applied=(await seed.Database.GetAppliedMigrationsAsync(ct)).ToArray();
            Check(applied.Last()==Baseline && !applied.Contains(JournalFoundation),"pre-journal upgrade baseline");
            seed.Organizations.Add(new Organization{Id=org,DisplayName="Synthetic upgrade fixture",LegalForm="sole_proprietorship"});
            seed.Users.Add(new TaxoraUser{Id=owner,Email=owner+"@example.invalid",NormalizedEmail=(owner+"@example.invalid").ToUpperInvariant()});
            seed.OrganizationMembers.Add(new OrganizationMember{OrganizationId=org,UserId=owner,Role="owner"});
            AccountingDocument Doc(Guid id,Guid rev)=>new()
            {
                Id=id,Revision=rev,OrganizationId=org,UploadedByUserId=owner,FileName="invoice.pdf",
                ContentType="application/pdf",ObjectKey="fixture/"+id,Sha256=id.ToString("N").PadRight(64,'0'),
                ByteLength=100,Kind="invoice",AnalysisState="sorted",PostingHintState="done",
                DocumentDate=date,Period=new DateOnly(date.Year,date.Month,1),Supplier="Workshop AB",
                Currency="SEK",GrossAmount=100m,VatAmount=20m,PostingHintsJson=JsonSerializer.Serialize(
                    new PostingHint("vehicle_repair","5613",null,"unknown","test","invoice",false),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
            seed.AccountingDocuments.AddRange(Doc(docA,revA),Doc(docB,revB));
            seed.BankImportAccounts.Add(bank);
            await seed.SaveChangesAsync(ct);
            Check(applied.Contains("20261201090000_SharedMerchantKnowledge"),"historical shared merchant migration recognized");
            await seed.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "SharedMerchantVersions" ("Alias","Category","Version","Active","ActorId")
                VALUES ({"SYNTHETIC UPGRADE MERCHANT"},{"fuel"},1,true,{owner})
                """,ct);
        }
        var workspace=new AccountingWorkspace(new EfAccountingWorkspaceStore(options),clock);
        Check((await workspace.OpenYearAsync(new(org,owner,year,date.Year,true),ct)).Error==
            AccountingWorkspaceError.None,"existing fiscal year");
        var manual=new RegisterManualPayment(new EfManualPaymentStore(options),clock);
        var payA=new RegisterManualPaymentRequest(org,owner,docA,revA,Guid.NewGuid(),Guid.NewGuid(),date,100m,true);
        var payB=payA with {DocumentId=docB,DocumentRevision=revB,PaymentId=Guid.NewGuid(),AllocationId=Guid.NewGuid()};
        Check((await manual.ExecuteAsync(payA,ct)).Error==ManualPaymentError.None &&
            (await manual.ExecuteAsync(payB,ct)).Error==ManualPaymentError.None,"payments exist before journal migrations");
        Guid periodRevision;
        await using(var db=new TaxoraDb(options))
            periodRevision=await db.FiscalPeriods.Where(p=>p.FiscalYearId==year && p.Month==date.Month)
                .Select(p=>p.Revision).SingleAsync(ct);

        // First upgrade creates the journal but must not auto-post the existing payments.
        await Migrate(JournalFoundation);
        await using(var db=new TaxoraDb(options))
            Check(!await db.JournalEntries.AnyAsync(ct),"journal migration does not auto-book old payments");

        var book=new BookCashExpense(new EfCashExpenseBookingStore(options),clock);
        BookCashExpenseRequest Booking(RegisterManualPaymentRequest payment)=>new(
            new RegisterJournalEntryRequest(org,owner,Guid.NewGuid(),Guid.NewGuid(),payment.DocumentRevision,
                periodRevision,Guid.NewGuid(),"Synthetic historical expense","1930",20m,true,true,true,true),
            payment.DocumentId,payment.AllocationId,payment.PaymentId,year,date,100m,"5613");
        var requestA=Booking(payA);var requestB=Booking(payB);
        var first=await book.ExecuteAsync(requestA,ct);
        Check(first.Error==JournalRegistrationError.None && first.RegistrationNumber==1,
            "first journal registration before registry migration");

        // Exercise the populated backfill path, not only an empty journal.
        await Migrate(null);
        await using(var db=new TaxoraDb(options))
        {
            Check(!(await db.Database.GetPendingMigrationsAsync(ct)).Any(),"upgrade completes");
            Check(await db.AccountingDocuments.CountAsync(d=>d.OrganizationId==org,ct)==2 &&
                await db.Payments.CountAsync(p=>p.OrganizationId==org,ct)==2 &&
                await db.PaymentAllocations.CountAsync(a=>a.OrganizationId==org && a.ReleasedAt==null,ct)==2 &&
                await db.ManualPaymentSources.CountAsync(s=>s.OrganizationId==org,ct)==2 &&
                await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==org && m.UserId==owner && m.Role=="owner",ct) &&
                await db.BankImportAccounts.AnyAsync(a=>a.Id==bank.Id && a.Kind=="business",ct),
                "existing documents, active settlements, owner and bank account survive");
            var merchantRows=await db.Database.SqlQuery<int>($"""
                SELECT count(*)::integer AS "Value" FROM "SharedMerchantVersions"
                WHERE "Alias"={"SYNTHETIC UPGRADE MERCHANT"} AND "Category"={"fuel"}
                  AND "Version"=1 AND "Active" AND "ActorId"={owner}
                """).SingleAsync(ct);
            Check(merchantRows==1,"historical shared merchant knowledge survives accounting upgrade");
            Check(!await db.OrganizationAccountingProfiles.AnyAsync(p=>p.OrganizationId==org,ct) &&
                !await db.BankLedgerMappings.AnyAsync(p=>p.OrganizationId==org,ct),
                "upgrade never invents settings");
            Check(await db.JournalEntries.CountAsync(j=>j.OrganizationId==org,ct)==1 &&
                await db.JournalEntryLines.CountAsync(l=>l.JournalEntryId==first.Id,ct)==3,
                "existing journal lines preserved without booking second payment");
        }
        var second=await book.ExecuteAsync(requestB,ct);
        Check(second.Error==JournalRegistrationError.None && second.RegistrationNumber==2,
            "registry backfill preserves next registration number");
        var journal=new GetAccountingJournal(new EfAccountingJournalReader(options));
        var page=await journal.ExecuteAsync(new(org,owner,date.Year,date.Month),ct);
        Check(page.Error==AccountingJournalError.None && page.Page!.Entries.Select(j=>j.RegistrationNumber)
            .SequenceEqual(new long[]{1,2}) && page.Page.Entries.All(j=>j.TotalDebit==100m && j.TotalCredit==100m),
            "upgraded journal reads exact consecutive balanced entries");
        var readiness=new GetExpenseDecisionOverview(new GetCashExpenseReadiness(new EfCashExpenseReadinessReader(options),clock));
        var overview=await readiness.ExecuteAsync(new(org,owner,[docA,docB]),ct);
        Check(overview.Error==CashExpenseReadinessError.None && overview.Overview!.Items.All(i=>i.State==ExpenseDecisionState.Booked),
            "upgraded customer decision read sees immutable history");
        await Migrate(null);
        await using(var db=new TaxoraDb(options))
            Check(await db.JournalEntries.CountAsync(j=>j.OrganizationId==org,ct)==2,
                "re-running migration does not duplicate history");
        await BankIntakePersistenceChecks.RunAsync(options,org,owner,date);
        await TaxiIncomeIdentityPersistenceChecks.RunAsync(options,org,owner,date);
        await TaxiPayoutReservationChecks.RunAsync(options,org,owner,date);
        await TaxiJournalRegistrationChecks.RunAsync(options,date);
        Console.WriteLine("Populated accounting upgrade and journal registry backfill checks passed.");
    }
}
