using Taxora.Api.Admin;
using Taxora.Api.Connections;
using Taxora.Api.Notifications;
using Taxora.Api.Accounting;
using Taxora.Api.Agencies;
using Taxora.Api.ReportingCenters;
using Taxora.Api.Auth;

namespace Taxora.Api.Composition;

internal static class EndpointRegistration
{
    internal static void MapTaxoraEndpoints(this WebApplication app, RuntimeSettings settings)
    {
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
        app.MapAuthenticationEndpoints(settings);
        app.MapConnectionEndpoints();
        app.MapAgencyEndpoints();
        app.MapPushEndpoints();
        app.MapAgencyNoticeEndpoints();
        app.MapAgencyDocumentEndpoints();
        AgencyManualPosting.Map(app);
        app.MapProfileAndCenterEndpoints();
        app.MapAccountingDocumentEndpoints();
        app.MapPlacementEndpoints();
        app.MapAccountingJournalEndpoints();
        app.MapExpenseDecisionEndpoints();
        app.MapTaxiIncomeEndpoints();
        app.MapBusinessLoanEndpoints();
        app.MapBusinessVehicleEndpoints();
        app.MapBankImportEndpoints();
        app.MapBankIntakeEndpoints();
        app.MapAdminSession();
        app.MapAdminEndpoints();

        app.MapFallbackToFile("index.html");
    }
}
