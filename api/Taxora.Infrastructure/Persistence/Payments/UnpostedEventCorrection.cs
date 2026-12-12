using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Payments;

internal static class UnpostedEventCorrection
{
    internal sealed record Eligibility(bool CanCorrect, Guid? ProposalId, bool Locked);

    internal static async Task<Eligibility> DescribeAsync(TaxoraDb db, AccountingEventRecord value, DateTimeOffset now, CancellationToken ct)
    {
        if (now < value.RegisteredAt) return new(false,null,false);
        var proposal = await db.PostingProposals.AsNoTracking().SingleOrDefaultAsync(p=>
            p.OrganizationId==value.OrganizationId && p.EventId==value.Id,ct);
        // Definitive journal entries must use a correction voucher, not draft cancellation.
        if (await db.JournalEntries.AnyAsync(j => j.OrganizationId == value.OrganizationId &&
            j.EventId == value.Id, ct))
            return new(false, proposal?.Id, false);
        var eventLocked = await (from y in db.FiscalYears
            join p in db.FiscalPeriods on y.Id equals p.FiscalYearId
            where y.OrganizationId==value.OrganizationId && p.OrganizationId==value.OrganizationId &&
                y.Year==value.OccurredOn.Year && p.Month==value.OccurredOn.Month && p.LockedAt!=null
            select p).AnyAsync(ct);
        var proposalLocked = proposal!=null && await db.FiscalPeriods.AnyAsync(p=>
            p.OrganizationId==value.OrganizationId && p.FiscalYearId==proposal.FiscalYearId &&
            p.Month==proposal.Month && p.LockedAt!=null,ct);
        var locked = eventLocked || proposalLocked;
        return new(!locked && (proposal==null || (proposal.CancelledAt==null && proposal.ConfirmedAt<=now)),proposal?.Id,locked);
    }

    // Only a draft proposal is cancelled; never rewrite or delete its original
    // lines. The caller releases its source allocation in the same transaction.
    internal static async Task<bool> TryCancelAsync(TaxoraDb db, AccountingEventRecord value,
        Guid? expectedProposalId, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        var eligibility=await DescribeAsync(db,value,now,ct);
        if (!eligibility.CanCorrect || eligibility.ProposalId!=expectedProposalId) return false;
        if(expectedProposalId is not Guid id) return true;
        var proposal=await db.PostingProposals.AsNoTracking().SingleAsync(p=>
            p.OrganizationId==value.OrganizationId && p.Id==id,ct);
        var admitted=await db.FiscalPeriods.Where(p=>p.OrganizationId==value.OrganizationId &&
            p.FiscalYearId==proposal.FiscalYearId && p.Month==proposal.Month &&
            p.Revision==proposal.PeriodRevision && p.LockedAt==null)
            .ExecuteUpdateAsync(s=>s.SetProperty(p=>p.Revision,p=>p.Revision),ct);
        if(admitted!=1) return false;
        // Registration and cancellation coordinate on the same period row.
        if (await db.JournalEntries.AnyAsync(j => j.OrganizationId == value.OrganizationId &&
            j.EventId == value.Id, ct)) return false;
        return await db.PostingProposals.Where(p=>p.OrganizationId==value.OrganizationId &&
            p.Id==id && p.CancelledAt==null)
            .ExecuteUpdateAsync(s=>s.SetProperty(p=>p.CancelledAt,(DateTimeOffset?)now)
                .SetProperty(p=>p.CancelledBy,(Guid?)actor),ct)==1;
    }
}
