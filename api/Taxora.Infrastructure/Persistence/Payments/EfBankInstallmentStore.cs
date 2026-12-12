using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Accounting;
using Taxora.Api.Data;
using Taxora.Application.Payments;
using Taxora.Infrastructure.Persistence.Banking;

namespace Taxora.Infrastructure.Persistence.Payments;

public sealed class EfBankInstallmentStore(DbContextOptions<TaxoraDb> options) : IBankInstallmentStore
{
    public async Task<ManualPaymentError> ConfirmAsync(BankInstallmentRequest request,DateTimeOffset now,CancellationToken ct)
    {
        await using var db=new TaxoraDb(options);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            if(!await db.OrganizationMembers.AnyAsync(m=>m.OrganizationId==request.OrganizationId &&
                m.UserId==request.ActorId && m.Role=="owner",ct)) return ManualPaymentError.NotAuthorized;
            var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now,"Europe/Stockholm").DateTime);
            var candidates=await new EfBankInstallmentSource(db).ReadAsync(request.OrganizationId,today,ct,request.ExplicitSelection,request.DocumentId);
            var group=candidates.Groups.SingleOrDefault(g=>g.DocumentId==request.DocumentId && g.DocumentRevision==request.DocumentRevision);
            if(!candidates.Available || group is null) return ManualPaymentError.SourceChanged;
            var items=request.Items.ToDictionary(i=>i.TransactionId);
            var selected=group.Rows.Where(r=>items.ContainsKey(r.TransactionId)).ToArray();
            if(selected.Length!=items.Count || (!request.ExplicitSelection && selected.Length!=group.Rows.Count) ||
                selected.Sum(r=>r.Amount)!=group.InvoiceAmount ||
                selected.Select(r=>(r.BookingDate,r.Amount)).Distinct().Count()!=selected.Length ||
                selected.Any(r=>r.ReviewVersion!=items[r.TransactionId].ReviewVersion ||
                    (!request.ExplicitSelection && Math.Abs(r.BookingDate.DayNumber-items[r.TransactionId].PaymentDate.DayNumber)>RecordedPaymentMatching.ReviewWindowDays)))
                return ManualPaymentError.SourceChanged;
            var active=new List<Guid>();
            foreach(var row in selected.OrderBy(r=>r.BookingDate).ThenBy(r=>r.TransactionId))
            {
                var item=items[row.TransactionId];
                var paymentId=Guid.NewGuid();var allocationId=Guid.NewGuid();
                var registration=new RegisterManualPaymentRequest(request.OrganizationId,request.ActorId,
                    request.DocumentId,request.DocumentRevision,paymentId,allocationId,item.PaymentDate,row.Amount,true,
                    ExpectedActiveAllocationIds:active.ToArray());
                var result=await EfManualPaymentStore.MutateInTransactionAsync(db,request.OrganizationId,request.ActorId,
                    request.DocumentId,request.DocumentRevision,null,registration,null,null,now,ct);
                if(result.Error!=ManualPaymentError.None) return result.Error;
                await db.SaveChangesAsync(ct);
                db.BankDocumentLinks.Add(new BankDocumentLink
                {
                    TransactionId=row.TransactionId,DocumentId=request.DocumentId,DocumentRevision=request.DocumentRevision,
                    ReviewVersion=row.ReviewVersion,SupplementalPaymentId=paymentId,ExplicitSelection=request.ExplicitSelection,
                    ConfirmedByUserId=request.ActorId,ConfirmedAt=now
                });
                await db.SaveChangesAsync(ct);
                active.Add(allocationId);
            }
            await tx.CommitAsync(ct);
            return ManualPaymentError.None;
        }
        catch(Exception ex) when(PostgresWriteConflict.IsConflict(ex) ||
            ex is DbUpdateException {InnerException:PostgresException {SqlState:"23514",ConstraintName:"CK_BankDocumentLinks_ManualPaymentGuard"}})
        {return ManualPaymentError.Conflict;}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or OverflowException)
        {return ManualPaymentError.UnsupportedEvidence;}
    }
}
