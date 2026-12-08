using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Taxora.Infrastructure.Persistence;

// Shared classifier for the internal serializable accounting write paths.
// Only known PostgreSQL conflict codes count. Do not retry automatically or
// turn validation, cancellation, connection failures or unrelated SQL errors
// into optimistic-concurrency results.
internal static class PostgresWriteConflict
{
    internal static bool IsConflict(Exception exception) => exception switch
    {
        PostgresException pg => pg.SqlState is
            PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected,
        DbUpdateException or InvalidOperationException or NpgsqlException
            when exception.InnerException is { } inner => IsConflict(inner),
        _ => false
    };
}
