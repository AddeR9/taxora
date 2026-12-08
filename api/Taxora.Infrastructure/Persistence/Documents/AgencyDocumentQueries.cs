using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Infrastructure.Persistence.Documents;

public static class AgencyDocumentQueries
{
    // The active link and membership are checked inside every document query, including the conditional review write.
    public static IQueryable<AccountingDocument> Visible(TaxoraDb db, Guid uid, Guid org, bool write = false) =>
        db.AccountingDocuments.Where(d => d.OrganizationId == org && d.ExcludedAt == null &&
            db.AgencyClientLinks.Any(l => l.OrganizationId == d.OrganizationId && l.Status == "active" &&
                db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid &&
                    (!write || m.Role == "owner" || m.Role == "admin"))));

    public static Task<Guid?> WriterAgency(TaxoraDb db, Guid uid, Guid org, CancellationToken ct) =>
        db.AgencyClientLinks.Where(l => l.OrganizationId == org && l.Status == "active" &&
            db.AgencyMembers.Any(m => m.AgencyId == l.AgencyId && m.UserId == uid && (m.Role == "owner" || m.Role == "admin")))
            .Select(l => l.AgencyId).FirstOrDefaultAsync(ct);

    public static IQueryable<AccountingDocument> WriterScope(TaxoraDb db, Guid uid, Guid org, Guid agency) =>
        Visible(db, uid, org, true).Where(d => db.AgencyClientLinks.Any(l =>
            l.OrganizationId == org && l.Status == "active" && l.AgencyId == agency &&
            db.AgencyMembers.Any(m => m.AgencyId == agency && m.UserId == uid && (m.Role == "owner" || m.Role == "admin"))));
}
