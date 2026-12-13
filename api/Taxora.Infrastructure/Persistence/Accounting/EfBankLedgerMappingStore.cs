using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

public sealed class EfBankLedgerMappingStore(DbContextOptions<TaxoraDb> options) : IBankLedgerMappingStore
{
    public async Task<BankLedgerMappingResult> ReadAsync(GetBankLedgerMappingRequest request,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m=>m.OrganizationId==request.OrganizationId &&
            m.UserId==request.ActorId && (m.Role=="owner" || m.Role=="admin" || m.Role=="viewer"),ct))
            return new(BankLedgerMappingError.NotAuthorized);
        if (!await db.BankImportAccounts.AnyAsync(a=>a.OrganizationId==request.OrganizationId && a.Id==request.BankAccountId,ct))
            return new(BankLedgerMappingError.NotFound);
        var row=await db.BankLedgerMappings.AsNoTracking().SingleOrDefaultAsync(m=>
            m.OrganizationId==request.OrganizationId && m.BankAccountId==request.BankAccountId,ct);
        await tx.CommitAsync(ct);
        return new(BankLedgerMappingError.None,row is null ? null : ToDomain(row));
    }
    public async Task<BankLedgerMappingResult> AssignAsync(AssignBankLedgerMappingRequest request,DateTimeOffset now,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var org=request.OrganizationId;
        try
        {
            if (!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==org && m.UserId==request.ActorId && m.Role=="owner",ct))
                return new(BankLedgerMappingError.NotAuthorized);
            var account=await db.BankImportAccounts.AsNoTracking().SingleOrDefaultAsync(a=>a.OrganizationId==org &&
                a.Id==request.BankAccountId,ct);
            if(account is null) return new(BankLedgerMappingError.NotFound);
            if(account.Kind!="business") return new(BankLedgerMappingError.UnsupportedAccount);
            var previous=await db.BankLedgerMappings.AsNoTracking().SingleOrDefaultAsync(m=>m.OrganizationId==org &&
                m.BankAccountId==account.Id,ct);
            if(previous is not null)
            {
                if(previous.LedgerAccount!=request.LedgerAccount) return new(BankLedgerMappingError.AlreadyMapped);
                await tx.CommitAsync(ct);
                return new(BankLedgerMappingError.None,ToDomain(previous));
            }
            if(await db.BankLedgerMappings.AnyAsync(m=>m.OrganizationId==org && m.LedgerAccount==request.LedgerAccount,ct))
                return new(BankLedgerMappingError.AccountInUse);
            var row=new BankLedgerMappingRecord {Id=request.MappingId,OrganizationId=org,BankAccountId=account.Id,
                LedgerAccount=request.LedgerAccount,AssignedBy=request.ActorId,AssignedAt=AccountingWorkspaceMapper.UtcMicroseconds(now)};
            db.BankLedgerMappings.Add(row);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(BankLedgerMappingError.None,ToDomain(row));
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex) ||
            ex is PostgresException {SqlState:"23514"} ||
            ex is DbUpdateException {InnerException:PostgresException {SqlState:"23514"}})
        { return new(BankLedgerMappingError.Conflict); }
    }

    internal static BankLedgerMapping ToDomain(BankLedgerMappingRecord row) =>
        new(row.Id,row.OrganizationId,row.BankAccountId,row.LedgerAccount,row.AssignedBy,row.AssignedAt);
}
