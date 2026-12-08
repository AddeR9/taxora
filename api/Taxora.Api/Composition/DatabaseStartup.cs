using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Composition;

internal static class DatabaseStartup
{
    internal static async Task InitializeTaxoraDatabaseAsync(this WebApplication app)
    {
        // Apply tracked migrations automatically only in local Development.
        // Production deployments must run migrations explicitly after a database backup.
        if (app.Environment.IsDevelopment())
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
            await db.Database.MigrateAsync();
        }

        // Browser collection is retired. Close abandoned collection attempts without
        // deleting report history. Deploy only after legacy collection writers are stopped.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
            var now = DateTimeOffset.UtcNow;
            await db.SyncRuns.Where(x => x.Provider == "akarnet" &&
                (x.State == "queued" || x.State == "awaiting_login" ||
                 x.State == "fetching" || x.State == "validating"))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "failed")
                    .SetProperty(x => x.FailureCode, "collection_retired")
                    .SetProperty(x => x.UpdatedAt, now)
                    .SetProperty(x => x.FinishedAt, (DateTimeOffset?)now));
        }
    }
}
