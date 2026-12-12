using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Payments;

internal static class UnpostedEventCorrection
{
    internal static async Task<bool> CanCorrectAsync(TaxoraDb db, AccountingEventRecord value, DateTimeOffset now, CancellationToken ct)
    {
        if (now < value.RegisteredAt || await db.PostingProposals.AnyAsync(p=>p.OrganizationId==value.OrganizationId &&
            p.EventId==value.Id,ct)) return false;
        // An internal event is not a ledger entry; do not cancel it if the
        // accounting period has already been locked.
        return !await (from y in db.FiscalYears
            join p in db.FiscalPeriods on y.Id equals p.FiscalYearId
            where y.OrganizationId==value.OrganizationId && p.OrganizationId==value.OrganizationId &&
                y.Year==value.OccurredOn.Year && p.Month==value.OccurredOn.Month && p.LockedAt!=null
            select p).AnyAsync(ct);
    }
}
