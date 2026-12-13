using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;

internal static class OrganizationAccountingProfileChecks
{
    private static void Check(bool value,string label)
    { if (!value) throw new Exception("Failed: "+label); }

    public static async Task<OrganizationAccountingProfile> RunAsync(DbContextOptions<TaxoraDb> options,
        Guid org,Guid owner,Guid viewer,Guid yearId,int year)
    {
        var ct=CancellationToken.None;
        var profiles=new OrganizationAccountingProfiles(new EfOrganizationAccountingProfileStore(options),TimeProvider.System);
        var read=new GetAccountingProfileRequest(org,owner,yearId);
        var empty=await profiles.ReadAsync(read,ct);
        Check(empty.Error==AccountingProfileError.None && empty.Profile==null,"no default accounting profile");
        Check((await profiles.ReadAsync(read with {OrganizationId=Guid.NewGuid()},ct)).Error==
            AccountingProfileError.NotAuthorized,"cross tenant profile read denied");
        Check((await profiles.ReadAsync(read with {FiscalYearId=Guid.NewGuid()},ct)).Error==
            AccountingProfileError.NotFound,"unknown year rejected");

        var firstSettings=new OrganizationAccountingSettings(AccountingMethod.Unknown,VatRegistration.Unknown,VatReportingPeriod.Unknown);
        var first=new SaveAccountingProfileRequest(org,owner,yearId,Guid.NewGuid(),null,firstSettings,true);
        Task<AccountingProfileResult> Save(SaveAccountingProfileRequest r)=>profiles.SaveAsync(r,ct);
        Check((await Save(first with {Attested=false})).Error==AccountingProfileError.InvalidRequest,
            "settings require actual owner attestation, not automatic defaults");
        Check((await Save(first with {ActorId=viewer})).Error==AccountingProfileError.NotAuthorized,"viewer cannot write profile");
        Check((await Save(first with {Settings=firstSettings with {VatPeriod=VatReportingPeriod.Quarterly}})).Error==
            AccountingProfileError.InvalidRequest,"unknown VAT registration cannot imply reporting frequency");
        Check((await Save(first with {Settings=firstSettings with {Method=(AccountingMethod)99}})).Error==
            AccountingProfileError.InvalidRequest,"unsupported method value rejected");
        var saved=await Save(first);
        Check(saved.Error==AccountingProfileError.None && saved.Profile!.Version==1 &&
            saved.Profile.FiscalYear==year && saved.Profile.AttestedBy==owner,"first profile revision");
        var next=first with {ProfileId=Guid.NewGuid(),ExpectedProfileId=first.ProfileId,
            Settings=new(AccountingMethod.Cash,VatRegistration.Registered,VatReportingPeriod.Quarterly)};
        var updated=await Save(next);
        Check(updated.Error==AccountingProfileError.None && updated.Profile!.Version==2 &&
            updated.Profile.Settings==next.Settings,"explicit profile revision");
        Check((await Save(first with {ProfileId=Guid.NewGuid()})).Error==AccountingProfileError.StaleRevision,
            "stale version cannot overwrite profile");
        var duplicate=await Save(next with {ProfileId=Guid.NewGuid(),ExpectedProfileId=next.ProfileId});
        Check(duplicate.Error==AccountingProfileError.None && duplicate.Profile!.Id==next.ProfileId,
            "unchanged settings do not create more history");
        var viewerRead=await profiles.ReadAsync(read with {ActorId=viewer},ct);
        Check(viewerRead.Error==AccountingProfileError.None && viewerRead.Profile!.Id==next.ProfileId,
            "member reads current revision");
        await using var db=new TaxoraDb(options);
        Check(await db.OrganizationAccountingProfiles.CountAsync(p=>p.OrganizationId==org && p.FiscalYearId==yearId,ct)==2,
            "exact revision history preserved");
        Check(await db.OrganizationAccountingProfiles.AnyAsync(p=>p.Id==first.ProfileId && p.Method==0,ct),
            "old unknown method not overwritten");

        // Test actual database immutability independently from the application.
        try
        {
            await db.OrganizationAccountingProfiles.Where(p=>p.Id==first.ProfileId)
                .ExecuteUpdateAsync(set=>set.SetProperty(p=>p.Method,1),ct);
            throw new Exception("Expected immutable profile rejection");
        }
        catch(PostgresException ex) when(ex.SqlState=="23514") { }

        var ctx=new CashExpenseTreatmentContext(org,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            yearId,Guid.NewGuid(),new DateOnly(year,1,1),100m,20m,"5613");
        var current=updated.Profile!;
        var evidence=current.MethodEvidence(ctx);
        Check(evidence?.CashMethod==true && evidence.PaymentAccount==null && evidence.DeductibleVat==null,
            "company profile resolves method only, not payment or VAT treatment");
        Check(current.MethodEvidence(ctx with {FiscalYearId=Guid.NewGuid()})==null &&
            current.MethodEvidence(ctx with {OrganizationId=Guid.NewGuid()})==null &&
            saved.Profile!.MethodEvidence(ctx)==null,"no cross-year, tenant or unknown method reuse");
        Console.WriteLine("Organization accounting profile checks passed.");
        return current;
    }
}
