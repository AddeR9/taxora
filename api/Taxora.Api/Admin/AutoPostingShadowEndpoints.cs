using Taxora.Api.Accounting;
using Taxora.Api.Data;

namespace Taxora.Api.Admin;

// The parent filter permits superadmins only. Read-only measurement across tenants, aggregated.
internal static class AutoPostingShadowEndpoints
{
    internal static void Map(RouteGroupBuilder group) =>
        group.MapGet("/auto-posting-shadow", async (TaxoraDb db, CancellationToken ct) =>
            Results.Ok(await AutoPostingShadow.Report(db, ct)));
}
