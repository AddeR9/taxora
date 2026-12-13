using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class AccountingJournalReadChecks
{
    private static void Check(bool value,string label)
    { if (!value) throw new Exception("Failed: "+label); }

    public static async Task RunAsync(DbContextOptions<TaxoraDb> options,Guid org,Guid owner,Guid viewer,
        Guid yearId,DateOnly today,Guid originalId,Guid reversalId,Guid replacementId)
    {
        var ct=CancellationToken.None;
        var query=new GetAccountingJournal(new EfAccountingJournalReader(options));
        var request=new GetAccountingJournalRequest(org,owner,today.Year);
        Task<AccountingJournalResult> Read(GetAccountingJournalRequest r)=>query.ExecuteAsync(r,ct);
        Check((await Read(request with {Month=13})).Error==AccountingJournalError.InvalidRequest,
            "invalid month");
        Check((await Read(request with {PageSize=201})).Error==AccountingJournalError.InvalidRequest,
            "bounded journal page");
        Check((await Read(request with {AfterRegistrationNumber=-1})).Error==AccountingJournalError.InvalidRequest,
            "invalid journal cursor");
        Check((await Read(request with {OrganizationId=Guid.NewGuid()})).Error==AccountingJournalError.NotAuthorized,
            "foreign organization denied");
        Check((await Read(request with {ActorId=Guid.NewGuid()})).Error==AccountingJournalError.NotAuthorized,
            "nonmember denied");

        var full=await Read(request);
        Check(full.Error==AccountingJournalError.None && full.Page!=null,"journal read");
        var entries=full.Page!.Entries;
        Check(entries.Select(e=>e.RegistrationNumber).SequenceEqual(Enumerable.Range(1,7).Select(n=>(long)n)) &&
            full.Page.NextAfterRegistrationNumber==null,"all seven entries in shared registration order");
        Check(entries.Select(e=>e.Kind).SequenceEqual(new[]{
            JournalEntryKind.Original,JournalEntryKind.Original,JournalEntryKind.Reversal,
            JournalEntryKind.Original,JournalEntryKind.Reversal,JournalEntryKind.Replacement,JournalEntryKind.Reversal}),
            "three journal kinds only, no unbooked or cancelled proposals");
        Check(entries.All(e=>e.FiscalYearId==yearId && e.Month==today.Month &&
            e.Lines.Sum(l=>l.Debit)==e.TotalDebit && e.Lines.Sum(l=>l.Credit)==e.TotalCredit &&
            e.TotalDebit==e.TotalCredit),"balanced line projection and fiscal scope");

        var original=entries.Single(e=>e.Id==originalId);
        var reversal=entries.Single(e=>e.Id==reversalId);
        var replacement=entries.Single(e=>e.Id==replacementId);
        Check(original.ReversalId==reversalId && original.ReplacementId==replacementId &&
            reversal.OriginalEntryId==originalId && replacement.OriginalEntryId==originalId &&
            reversal.OriginalRegistrationNumber==4 && replacement.OriginalRegistrationNumber==4 &&
            replacement.ReversalId==reversalId,"full correction linkage");
        Check(original.DocumentId==reversal.DocumentId && original.DocumentId==replacement.DocumentId &&
            original.DocumentRevision==replacement.DocumentRevision &&
            reversal.CorrectionReason=="Wrong expense category" &&
            replacement.RegisteredBy==owner && replacement.RegisteredAt==reversal.RegisteredAt,
            "source revision and correction audit");
        Check(reversal.Lines.Zip(original.Lines).All(p=>p.First.Account==p.Second.Account &&
            p.First.Debit==p.Second.Credit && p.First.Credit==p.Second.Debit),
            "exact inverse projection");
        Check(replacement.Lines.Count==3 && replacement.Lines[0].Account=="5611" &&
            replacement.Lines[0].Debit==80m && replacement.Lines[1].Account=="2641" &&
            replacement.Lines[1].Debit==20m && replacement.Lines[2].Account=="1930" &&
            replacement.Lines[2].Credit==100m,"deterministic replacement lines");

        var first=await Read(request with {PageSize=3});
        var second=await Read(request with {PageSize=3,AfterRegistrationNumber=first.Page!.NextAfterRegistrationNumber!.Value});
        var last=await Read(request with {PageSize=3,AfterRegistrationNumber=second.Page!.NextAfterRegistrationNumber!.Value});
        Check(first.Page!.NextAfterRegistrationNumber==3 && second.Page!.NextAfterRegistrationNumber==6 &&
            last.Page!.NextAfterRegistrationNumber==null &&
            first.Page.Entries.Concat(second.Page.Entries).Concat(last.Page.Entries).Select(e=>e.Id)
                .SequenceEqual(entries.Select(e=>e.Id)),"keyset pages across all kinds");
        var month=await Read(request with {ActorId=viewer,Month=today.Month});
        Check(month.Error==AccountingJournalError.None && month.Page!.Entries.Select(e=>e.Id)
            .SequenceEqual(entries.Select(e=>e.Id)),"viewer can read authorized organization and month");
        var otherMonth=today.Month==1?2:1;
        Check((await Read(request with {Month=otherMonth})).Page!.Entries.Count==0,"month filter");
        Check((await Read(request with {FiscalYear=today.Year+1})).Page!.Entries.Count==0,"year filter");
        Check((await Read(request with {AfterRegistrationNumber=7})).Page!.Entries.Count==0,"end of journal");
        Console.WriteLine("PostgreSQL unified accounting journal read checks passed.");
    }
}
