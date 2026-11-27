using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting.Ledger;

// Internal projections only. Local preview endpoints resolve tenant
// and verify access on every request. These are movements, not opening balances.
public sealed class JournalRow
{
    public Guid VoucherId { get; set; }
    public long Number { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public Guid DocumentId { get; set; }
    public Guid? ReversesVoucherId { get; set; }
    public int LineNumber { get; set; }
    public required string Account { get; set; }
    public required string AccountName { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
}

public sealed class GeneralLedgerRow
{
    public Guid VoucherId { get; set; }
    public long Number { get; set; }
    public DateOnly PostingDate { get; set; }
    public int LineNumber { get; set; }
    public required string Account { get; set; }
    public required string AccountName { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public decimal MovementBalance { get; set; }
}

internal static class LedgerReadService
{
    public static Task<List<JournalRow>> JournalAsync(TaxoraDb db, Guid organizationId, int year, int offset,
        int limit, CancellationToken ct) =>
        db.Database.SqlQuery<JournalRow>($"""
            SELECT j."VoucherId", j."Number", j."PostingDate", j."DocumentDate", j."DocumentId",
                   v."ReversesVoucherId", j."LineNumber", j."Account", j."AccountName", j."Debit", j."Credit"
            FROM "LedgerJournal" j JOIN "LedgerVouchers" v ON v."Id" = j."VoucherId"
            WHERE j."OrganizationId" = {organizationId} AND j."Year" = {year}
            ORDER BY j."PostingDate", j."Number", j."LineNumber"
            LIMIT {Math.Clamp(limit, 1, 200)} OFFSET {Math.Max(0, offset)}
            """).ToListAsync(ct);

    public static Task<List<GeneralLedgerRow>> GeneralLedgerAsync(TaxoraDb db, Guid organizationId, int year,
        string account, int offset, int limit, CancellationToken ct) =>
        db.Database.SqlQuery<GeneralLedgerRow>($"""
            SELECT "VoucherId", "Number", "PostingDate", "LineNumber", "Account", "AccountName",
                   "Debit", "Credit", "MovementBalance"
            FROM "LedgerGeneralLedger"
            WHERE "OrganizationId" = {organizationId} AND "Year" = {year} AND "Account" = {account}
            ORDER BY "PostingDate", "Number", "LineNumber"
            LIMIT {Math.Clamp(limit, 1, 200)} OFFSET {Math.Max(0, offset)}
            """).ToListAsync(ct);
}
