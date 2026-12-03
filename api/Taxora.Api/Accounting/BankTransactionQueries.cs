using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

internal static class BankTransactionQueries
{
    internal static IQueryable<BankImportTransaction> OwnedTransactions(TaxoraDb db,Guid org) =>
        from t in db.BankImportTransactions.AsNoTracking()
        join b in db.BankImportBatches on t.BatchId equals b.Id
        join a in db.BankImportAccounts on b.AccountId equals a.Id
        where a.OrganizationId==org select t;
}
