using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

public sealed class EfOrganizationAccountingProfileStore(DbContextOptions<TaxoraDb> options) : IOrganizationAccountingProfileStore
{
    public async Task<AccountingProfileResult> ReadAsync(GetAccountingProfileRequest request, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m => m.OrganizationId == request.OrganizationId &&
            m.UserId == request.ActorId && (m.Role == "owner" || m.Role == "admin" || m.Role == "viewer"),ct))
            return new(AccountingProfileError.NotAuthorized);
        var year = await db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y => y.OrganizationId == request.OrganizationId &&
            y.Id == request.FiscalYearId,ct);
        if (year is null) return new(AccountingProfileError.NotFound);
        var row = await Latest(db,request.OrganizationId,request.FiscalYearId).FirstOrDefaultAsync(ct);
        await tx.CommitAsync(ct);
        return new(AccountingProfileError.None,row is null ? null : ToDomain(row,year.Year));
    }

    public async Task<AccountingProfileResult> SaveAsync(SaveAccountingProfileRequest request, DateTimeOffset now, CancellationToken ct)
    {
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var org=request.OrganizationId;
        var yearId=request.FiscalYearId;
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m => m.OrganizationId == org &&
                m.UserId == request.ActorId && m.Role == "owner",ct))
                return new(AccountingProfileError.NotAuthorized);
            var year = await db.FiscalYears.AsNoTracking().SingleOrDefaultAsync(y =>
                y.OrganizationId == org && y.Id == yearId,ct);
            if (year is null) return new(AccountingProfileError.NotFound);
            // Serialize admission with the same year row used by the journal.
            var changed = await db.FiscalYears.Where(y=>y.OrganizationId==org && y.Id==yearId)
                .ExecuteUpdateAsync(set=>set.SetProperty(y=>y.Year,y=>y.Year),ct);
            if (changed!=1) return new(AccountingProfileError.Conflict);
            var previous = await Latest(db,org,yearId).FirstOrDefaultAsync(ct);
            if (previous?.Id != request.ExpectedProfileId) return new(AccountingProfileError.StaleRevision);
            if (previous is not null && ToDomain(previous,year.Year).Settings == request.Settings)
            {
                await tx.CommitAsync(ct);
                return new(AccountingProfileError.None,ToDomain(previous,year.Year));
            }
            if (await db.FiscalPeriods.AnyAsync(p=>p.OrganizationId==org && p.FiscalYearId==yearId && p.LockedAt!=null,ct) ||
                await db.JournalEntries.AnyAsync(j=>j.OrganizationId==org && j.FiscalYearId==yearId,ct) ||
                await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS(SELECT 1 FROM "TaxiJournalSettlements" WHERE "OrganizationId"={org} AND "FiscalYearId"={yearId}) AS "Value"
                    """).SingleAsync(ct))
                return new(AccountingProfileError.PeriodUnavailable);
            var at=AccountingWorkspaceMapper.UtcMicroseconds(now);
            if (previous is not null && previous.AttestedAt>at) return new(AccountingProfileError.Conflict);
            var row=new OrganizationAccountingProfileRecord
            {
                Id=request.ProfileId,OrganizationId=org,FiscalYearId=yearId,Version=checked((previous?.Version??0)+1),
                Method=(int)request.Settings.Method,VatRegistration=(int)request.Settings.VatRegistration,
                VatPeriod=(int)request.Settings.VatPeriod,AttestedBy=request.ActorId,AttestedAt=at
            };
            db.OrganizationAccountingProfiles.Add(row);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(AccountingProfileError.None,ToDomain(row,year.Year));
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex))
        { return new(AccountingProfileError.Conflict); }
        catch (Exception ex) when (ex is PostgresException { SqlState: "23514" } ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514" } } || ex is OverflowException)
        { return new(AccountingProfileError.Conflict); }
    }

    private static IOrderedQueryable<OrganizationAccountingProfileRecord> Latest(TaxoraDb db,Guid org,Guid yearId) =>
        db.OrganizationAccountingProfiles.AsNoTracking().Where(p=>p.OrganizationId==org && p.FiscalYearId==yearId)
            .OrderByDescending(p=>p.Version);

    internal static OrganizationAccountingProfile ToDomain(OrganizationAccountingProfileRecord row,int year) =>
        new(row.Id,row.OrganizationId,row.FiscalYearId,year,row.Version,
            new((AccountingMethod)row.Method,(VatRegistration)row.VatRegistration,(VatReportingPeriod)row.VatPeriod),
            row.AttestedBy,row.AttestedAt);
}
