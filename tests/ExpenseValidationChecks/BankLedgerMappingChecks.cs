using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class BankLedgerMappingChecks
{
    private static void Check(bool value,string label)
    { if(!value) throw new Exception("Failed: "+label); }

    public static async Task<BankLedgerMapping> RunAsync(DbContextOptions<TaxoraDb> options,
        Guid org,Guid owner,Guid viewer,Guid firstAccount,Guid secondAccount)
    {
        var ct=CancellationToken.None;
        var mappings=new BankLedgerMappings(new EfBankLedgerMappingStore(options),TimeProvider.System);
        var read=new GetBankLedgerMappingRequest(org,owner,firstAccount);
        var empty=await mappings.ReadAsync(read,ct);
        Check(empty.Error==BankLedgerMappingError.None && empty.Mapping==null,"no automatic bank mapping");
        Check((await mappings.ReadAsync(read with {OrganizationId=Guid.NewGuid()},ct)).Error==
            BankLedgerMappingError.NotAuthorized,"foreign mapping read denied");
        Check((await mappings.ReadAsync(read with {BankAccountId=Guid.NewGuid()},ct)).Error==
            BankLedgerMappingError.NotFound,"unknown account denied");
        var request=new AssignBankLedgerMappingRequest(org,owner,firstAccount,Guid.NewGuid(),"1932");
        Task<BankLedgerMappingResult> Assign(AssignBankLedgerMappingRequest r)=>mappings.AssignAsync(r,ct);
        Check((await Assign(request with {ActorId=viewer})).Error==BankLedgerMappingError.NotAuthorized,
            "viewer cannot assign bank ledger account");
        Check((await Assign(request with {LedgerAccount="2018"})).Error==BankLedgerMappingError.InvalidRequest,
            "bank ledger range enforced");
        Check((await Assign(request with {BankAccountId=Guid.NewGuid()})).Error==BankLedgerMappingError.NotFound,
            "assignment requires actual account");
        var saved=await Assign(request);
        Check(saved.Error==BankLedgerMappingError.None && saved.Mapping!.LedgerAccount=="1932" &&
            saved.Mapping.AssignedBy==owner && saved.Mapping.BankAccountId==firstAccount,"explicit mapping retained");
        var duplicate=await Assign(request with {MappingId=Guid.NewGuid()});
        Check(duplicate.Error==BankLedgerMappingError.None && duplicate.Mapping!.Id==request.MappingId,
            "same assignment does not create duplicates");
        Check((await Assign(request with {MappingId=Guid.NewGuid(),LedgerAccount="1933"})).Error==
            BankLedgerMappingError.AlreadyMapped,"cannot silently change historical mapping");
        Check((await Assign(request with {MappingId=Guid.NewGuid(),BankAccountId=secondAccount})).Error==
            BankLedgerMappingError.AccountInUse,"different bank accounts cannot share ledger account");
        var second=await Assign(request with {MappingId=Guid.NewGuid(),BankAccountId=secondAccount,LedgerAccount="1933"});
        Check(second.Error==BankLedgerMappingError.None && second.Mapping!.LedgerAccount=="1933",
            "multiple accounts use distinct ledger accounts");
        var viewerResult=await mappings.ReadAsync(read with {ActorId=viewer},ct);
        Check(viewerResult.Error==BankLedgerMappingError.None && viewerResult.Mapping!.Id==request.MappingId,
            "authorized viewer reads saved mapping");
        await using var db=new TaxoraDb(options);
        Check(await db.BankLedgerMappings.CountAsync(m=>m.OrganizationId==org,ct)==2,
            "one assignment per actual bank account");
        try
        {
            await db.BankLedgerMappings.Where(m=>m.Id==request.MappingId)
                .ExecuteUpdateAsync(set=>set.SetProperty(m=>m.LedgerAccount,"1934"),ct);
            throw new Exception("Expected immutable mapping rejection");
        }
        catch(PostgresException ex) when(ex.SqlState=="23514") { }
        var privateAccount=new BankImportAccount {OrganizationId=org,CreatedByUserId=owner,
            Label="Private mapping fixture",NormalizedLabel="PRIVATE MAPPING FIXTURE",Kind="private"};
        db.BankImportAccounts.Add(privateAccount);
        await db.SaveChangesAsync(ct);
        Check((await Assign(request with {BankAccountId=privateAccount.Id,MappingId=Guid.NewGuid(),LedgerAccount="1934"})).Error==
            BankLedgerMappingError.UnsupportedAccount,"private account cannot be mapped as business bank asset");
        Console.WriteLine("Bank ledger mapping checks passed.");
        return saved.Mapping!;
    }
}
