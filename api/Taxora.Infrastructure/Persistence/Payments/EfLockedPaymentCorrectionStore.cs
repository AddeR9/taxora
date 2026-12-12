using System.Data;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Payments;

namespace Taxora.Infrastructure.Persistence.Payments;

public sealed class EfLockedPaymentCorrectionStore(DbContextOptions<TaxoraDb> options) : ILockedPaymentCorrectionStore,IWithdrawLockedPaymentCorrectionStore
{
    public async Task<LockedPaymentCorrectionError> RequestAsync(LockedPaymentCorrectionRequest request,DateTimeOffset now,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==request.OrganizationId &&
                m.UserId==request.ActorId && m.Role=="owner",ct)) return LockedPaymentCorrectionError.NotAuthorized;
            var doc=await db.AccountingDocuments.AsNoTracking().SingleOrDefaultAsync(d=>d.OrganizationId==request.OrganizationId &&
                d.Id==request.DocumentId,ct);
            var value=await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e=>e.OrganizationId==request.OrganizationId &&
                e.Id==request.EventId && e.DocumentId==request.DocumentId && e.AllocationId==request.AllocationId,ct);
            if(doc is null || value is null) return LockedPaymentCorrectionError.NotFound;
            if(doc.Revision!=request.DocumentRevision || value.DocumentRevision!=doc.Revision ||
                doc.DocumentDate is not DateOnly issue || doc.GrossAmount is not decimal gross ||
                doc.ExcludedAt!=null || doc.Kind is not ("receipt" or "invoice") || doc.Currency!="SEK" ||
                doc.IncomeStatementJson!=null || value.Direction!=0 || value.RegisteredAt>now ||
                !await db.ManualPaymentSources.AnyAsync(s=>s.OrganizationId==request.OrganizationId &&
                    s.PaymentId==value.PaymentId && s.DocumentId==doc.Id && s.DocumentRevision==doc.Revision,ct) ||
                !await db.PaymentAllocations.AnyAsync(p=>p.OrganizationId==request.OrganizationId &&
                    p.Id==value.AllocationId && p.ReleasedAt==null,ct)) return LockedPaymentCorrectionError.SourceChanged;
            if(! (await UnpostedEventCorrection.DescribeAsync(db,value,now,ct)).Locked)
                return LockedPaymentCorrectionError.SourceChanged;
            if(request.ReplacementPaymentDate is DateOnly date && request.ReplacementAmount is decimal amount)
            {
                var other=await db.PaymentAllocations.Where(p=>p.OrganizationId==request.OrganizationId &&
                    p.DocumentId==doc.Id && p.Id!=value.AllocationId && p.ReleasedAt==null)
                    .SumAsync(p=>p.Amount,ct);
                if(date<issue || amount>gross-other || (date==value.OccurredOn && amount==value.Amount))
                    return LockedPaymentCorrectionError.InvalidRequest;
            }
            if(await db.LockedPaymentCorrections.AnyAsync(c=>c.OrganizationId==request.OrganizationId &&
                c.EventId==value.Id && c.WithdrawnAt==null,ct)) return LockedPaymentCorrectionError.AlreadyRequested;
            db.LockedPaymentCorrections.Add(new()
            {
                Id=request.RequestId,OrganizationId=request.OrganizationId,EventId=value.Id,
                RequestedBy=request.ActorId,RequestedAt=now,ReplacementPaymentDate=request.ReplacementPaymentDate,
                ReplacementAmount=request.ReplacementAmount
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return LockedPaymentCorrectionError.None;
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex))
        {return LockedPaymentCorrectionError.Conflict;}
    }

    public async Task<LockedPaymentCorrectionError> WithdrawAsync(WithdrawLockedPaymentCorrectionRequest request,DateTimeOffset now,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==request.OrganizationId &&
                m.UserId==request.ActorId && m.Role=="owner",ct)) return LockedPaymentCorrectionError.NotAuthorized;
            var value=await db.AccountingEvents.AsNoTracking().SingleOrDefaultAsync(e=>e.OrganizationId==request.OrganizationId &&
                e.Id==request.EventId && e.DocumentId==request.DocumentId && e.DocumentRevision==request.DocumentRevision,ct);
            if(value is null) return LockedPaymentCorrectionError.NotFound;
            var updated=await db.LockedPaymentCorrections.Where(c=>c.OrganizationId==request.OrganizationId &&
                c.Id==request.RequestId && c.EventId==value.Id && c.WithdrawnAt==null && c.RequestedAt<=now)
                .ExecuteUpdateAsync(s=>s.SetProperty(c=>c.WithdrawnAt,(DateTimeOffset?)now)
                    .SetProperty(c=>c.WithdrawnBy,(Guid?)request.ActorId),ct);
            if(updated!=1) return LockedPaymentCorrectionError.SourceChanged;
            await tx.CommitAsync(ct);
            return LockedPaymentCorrectionError.None;
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex))
        {return LockedPaymentCorrectionError.Conflict;}
    }
}
