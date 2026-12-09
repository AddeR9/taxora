using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taxora.Infrastructure.Persistence;

internal static class PostgresWriteConflictChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    public static void Run()
    {
        foreach (var state in new[] { "23505", "40001", "40P01" })
        {
            var pg = new PostgresException("synthetic conflict", "ERROR", "ERROR", state);
            Check(PostgresWriteConflict.IsConflict(pg), "direct conflict " + state);
            Check(PostgresWriteConflict.IsConflict(new DbUpdateException("write conflict", pg)),
                "EF update conflict " + state);
            Check(PostgresWriteConflict.IsConflict(new InvalidOperationException("transient failure", pg)),
                "EF wrapped conflict " + state);
            Check(PostgresWriteConflict.IsConflict(new InvalidOperationException("transient failure",
                new DbUpdateException("write conflict", pg))), "nested EF conflict " + state);
        }
        var invalid = new PostgresException("synthetic check violation", "ERROR", "ERROR", "23514");
        Check(!PostgresWriteConflict.IsConflict(new InvalidOperationException("wrapped invalid data", invalid)),
            "check violation is not a concurrency conflict");
        Check(!PostgresWriteConflict.IsConflict(new ArgumentException("bad proposal")),
            "validation is not a concurrency conflict");
        Check(!PostgresWriteConflict.IsConflict(new InvalidOperationException("domain failure")),
            "ordinary invalid operation is not a concurrency conflict");
        Check(!PostgresWriteConflict.IsConflict(new OperationCanceledException()),
            "cancellation is not a concurrency conflict");
        Console.WriteLine("PostgreSQL write conflict classification checks passed.");
    }
}
