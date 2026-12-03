using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;
using Taxora.Application.Documents;

namespace Taxora.Api.Accounting;

// Temporary infrastructure adapter in the API project until persistence is extracted.
internal sealed class EfMonthlyCostSource(TaxoraDb db) : IMonthlyCostSource
{
    public async Task<MonthlyCostSourceResult> ReadAsync(Guid organizationId, DateOnly start,
        DateOnly endExclusive, int maximumDocuments, CancellationToken ct)
    {
        var documents = await db.AccountingDocuments.AsNoTracking()
            .Where(d => d.OrganizationId == organizationId && d.ExcludedAt == null &&
                d.Period >= start && d.Period < endExclusive)
            .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
            .Take(maximumDocuments + 1).ToListAsync(ct);
        if (documents.Count > maximumDocuments)
            return new(true, []);

        return new(false, documents.Select(d => new MonthlyCostInput(d.Period!.Value,
            new MonthlyCostDocument(d.Id, d.Revision, d.AnalysisState, d.Status, d.Supplier,
                d.DocumentDate, d.GrossAmount, d.Currency, !string.IsNullOrEmpty(d.IncomeStatementJson),
                DocumentReadModel.CostAssessment(d)))).ToArray());
    }
}
