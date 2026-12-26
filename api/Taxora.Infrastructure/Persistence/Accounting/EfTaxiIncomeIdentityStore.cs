using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Api.Data;
using Taxora.Application.Accounting;
using Taxora.Domain.Accounting;
using Taxora.Infrastructure.Persistence.Payments;

namespace Taxora.Infrastructure.Persistence.Accounting;

// All new identities in a batch commit together. Changed source/evidence
// requires a future audited supersession, not a new identity for the same key.
public sealed class EfTaxiIncomeIdentityStore(DbContextOptions<TaxoraDb> options) : ITaxiIncomeIdentityStore
{
    public async Task<TaxiIncomeIdentityResult> ReserveAsync(ReserveTaxiIncomeIdentitiesRequest request,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!ReserveTaxiIncomeIdentities.IsValid(request) || now == default)
            return new(TaxiIncomeIdentityError.InvalidRequest);
        await using var db = new TaxoraDb(options);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var result=await ReserveIdentitiesWithinTransactionAsync(db,request,now,ct);
            if(result.Error==TaxiIncomeIdentityError.None) await tx.CommitAsync(ct);
            return result;
        }
        catch (Exception ex) when (PostgresWriteConflict.IsConflict(ex) ||
            ex is PostgresException { SqlState: "23514" } ||
            ex is DbUpdateException { InnerException: PostgresException { SqlState: "23514" } })
        { return new(TaxiIncomeIdentityError.Conflict); }
    }

    // Shared internal operation; caller owns the serializable transaction.
    internal static async Task<TaxiIncomeIdentityResult> ReserveIdentitiesWithinTransactionAsync(TaxoraDb db,ReserveTaxiIncomeIdentitiesRequest request,DateTimeOffset now,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Taxi accounting requires a transaction.");
        if (!ReserveTaxiIncomeIdentities.IsValid(request) || now==default) return new(TaxiIncomeIdentityError.InvalidRequest);
        var org=request.OrganizationId;
        if (!await db.OrganizationMembers.AsNoTracking().AnyAsync(m => m.OrganizationId == org &&
            m.UserId == request.ActorId && m.Role == "owner", ct))
            return new(TaxiIncomeIdentityError.NotAuthorized);
        var ids = new List<Guid>(request.Identities.Count);
        foreach (var identity in request.Identities)
        {
            var key = identity.Key;
            var origin = identity.Origin;
            if (!await CurrentSource(db, identity, ct)) return new(TaxiIncomeIdentityError.StaleSource);
            var existing = await db.TaxiIncomeIdentities.AsNoTracking().SingleOrDefaultAsync(i =>
                i.OrganizationId == org && i.Provider == (int)key.Provider &&
                i.ProviderAccountKey == key.ProviderAccountKey && i.Kind == (int)key.Kind &&
                i.ExternalEventKey == key.ExternalEventKey, ct);
            if (existing is not null)
            {
                if (existing.ReportId != origin.ReportId || existing.SourceRevision != origin.SourceRevision ||
                    existing.EvidenceId != identity.EvidenceId)
                    return new(TaxiIncomeIdentityError.Conflict);
                ids.Add(existing.Id);
                continue;
            }
            if (await db.TaxiIncomeIdentities.AnyAsync(i => i.Id == identity.Id, ct))
                return new(TaxiIncomeIdentityError.Conflict);
            db.TaxiIncomeIdentities.Add(new()
            {
                Id = identity.Id, OrganizationId = org, Provider = (int)key.Provider,
                ProviderAccountKey = key.ProviderAccountKey, Kind = (int)key.Kind,
                ExternalEventKey = key.ExternalEventKey, ReportId = origin.ReportId,
                SourceRevision = origin.SourceRevision, EvidenceId = identity.EvidenceId,
                ReservedBy = request.ActorId, ReservedAt = now.ToUniversalTime()
            });
            ids.Add(identity.Id);
        }
        if (ids.Distinct().Count() != ids.Count) return new(TaxiIncomeIdentityError.Conflict);
        await db.SaveChangesAsync(ct);
        return new(TaxiIncomeIdentityError.None, ids.AsReadOnly());
    }

    internal static async Task<bool> CurrentSource(TaxoraDb db, TaxiIncomeIdentity identity, CancellationToken ct)
    {
        var o = identity.Origin;
        if (identity.Key.Provider == TaxiIncomeProvider.Akarnet)
        {
            if (!await db.MonthlyReports.AnyAsync(r => r.Id == o.ReportId &&
                r.OrganizationId == o.OrganizationId && r.Source == "akarnet", ct)) return false;
            var latest = await db.SourceDocuments.AsNoTracking().Where(d =>
                d.OrganizationId == o.OrganizationId && d.MonthlyReportId == o.ReportId &&
                (d.ValidationStatus == "pending_review" || d.ValidationStatus == "verified_empty"))
                .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
                .Select(d => d.Id).FirstOrDefaultAsync(ct);
            return latest == o.SourceRevision;
        }
        // Identity admission currently supports Åkarnet reports and platform documents only.
        if (TaxiIncomeSources.Find(identity.Key.Provider) is not { Role: TaxiIncomeSourceRole.RideHailingPlatform } platform) return false;
        return await db.AccountingDocuments.AnyAsync(d => d.OrganizationId == o.OrganizationId &&
            d.Id == o.ReportId && d.Revision == o.SourceRevision && d.ExcludedAt == null &&
            d.Status != "excluded" && d.AnalysisState == "income_review" &&
            d.IncomeStatementJson != null && d.Supplier == platform.DisplayName, ct);
    }
}
