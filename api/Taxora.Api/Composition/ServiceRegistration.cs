using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Accounting;
using Taxora.Api.Agencies;
using Taxora.Api.Auth;
using Taxora.Api.Connections;
using Taxora.Api.Data;
using Taxora.Api.Email;
using Taxora.Api.Notifications;
using Taxora.Application.Banking;
using Taxora.Application.Accounting;
using Taxora.Infrastructure.Persistence.Accounting;
using Taxora.Application.Documents;
using Taxora.Infrastructure.Persistence.Banking;
using Taxora.Infrastructure.Persistence.Documents;

namespace Taxora.Api.Composition;

internal static class ServiceRegistration
{
    internal static RuntimeSettings AddTaxoraServices(this WebApplicationBuilder builder)
    {
        var frontendBase = (builder.Configuration["Frontend:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        var dbConnection = builder.Configuration.GetConnectionString("TaxoraDb")
            ?? throw new InvalidOperationException("ConnectionStrings:TaxoraDb saknas.");
        var googleClient = builder.Configuration["Google:ClientId"];
        var googleSecret = builder.Configuration["Google:ClientSecret"];
        var googleEnabled = !string.IsNullOrWhiteSpace(googleClient) && !string.IsNullOrWhiteSpace(googleSecret);
        var resendEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["Resend:ApiKey"])
            && !string.IsNullOrWhiteSpace(builder.Configuration["Resend:From"]);
        var otpSecret = builder.Configuration["Otp:HmacSecret"];
        if (Encoding.UTF8.GetByteCount(otpSecret ?? "") < 32)
        {
            if (!builder.Environment.IsDevelopment())
                throw new InvalidOperationException("Otp:HmacSecret måste innehålla minst 32 byte i produktion.");
            otpSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        }
        if (!resendEnabled && !builder.Environment.IsDevelopment())
            throw new InvalidOperationException("Resend:ApiKey och Resend:From måste konfigureras i produktion.");

        // Railway terminates public TLS at its ingress and forwards HTTP to Kestrel.
        // Without X-Forwarded-Proto the antiforgery middleware treats public HTTPS as HTTP
        // and throws when SecurePolicy=Always. Trust only the originating scheme, NOT
        // client IP addresses or forwarded host names. Railway ingress proxy IPs rotate.
        // This exception is scoped to Railway deployments; configure fixed trusted
        // proxies explicitly if this API is moved to another hosting topology.
        var railwayProxy = !builder.Environment.IsDevelopment() &&
            !string.IsNullOrWhiteSpace(builder.Configuration["RAILWAY_SERVICE_ID"]);
        if (railwayProxy)
        {
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();
            });
        }

        builder.Services.AddDataProtection();
        builder.Services.AddSingleton<IAccountingObjectStore, S3AccountingObjectStore>();
        builder.Services.AddHttpClient("accounting-ai", client => client.Timeout = TimeSpan.FromSeconds(90));
        builder.Services.AddHttpClient("document-ai", client => client.Timeout = TimeSpan.FromSeconds(125));
        builder.Services.AddHostedService<DocumentAssistantCanary>();
        builder.Services.AddSingleton<IAccountingAnalyzer, AccountingAnalyzer>();
        builder.Services.AddSingleton<IBankTransactionAnalyzer, BankTransactionAnalyzer>();
        builder.Services.AddHostedService<AccountingAnalysisWorker>();
        builder.Services.AddHostedService<BankAiWorker>();
        builder.Services.AddHostedService<AgencyNoticeWorker>();
        builder.Services.AddHostedService<ReviewCompletionPushWorker>();
        builder.Services.AddDbContext<TaxoraDb>(options => options.UseNpgsql(dbConnection));
        builder.Services.AddScoped<IAccountingJournalReader, EfAccountingJournalReader>();
        builder.Services.AddScoped<GetAccountingJournal>();
        builder.Services.AddScoped<ICashExpenseReadinessReader, EfCashExpenseReadinessReader>();
        builder.Services.AddScoped(sp => new GetCashExpenseReadiness(sp.GetRequiredService<ICashExpenseReadinessReader>(), TimeProvider.System));
        builder.Services.AddScoped<GetExpenseDecisionOverview>();
        builder.Services.AddScoped<ITaxiIncomeOverviewSource, TaxiIncomeOverviewSource>();
        builder.Services.AddScoped<GetTaxiIncomeOverview>();
        builder.Services.AddScoped<ITaxiIncomeEvidenceSource, MonthlyTaxiIncomeEvidenceSource>();
        builder.Services.AddScoped<ITaxiPayoutBankSource, EfTaxiPayoutBankSource>();
        builder.Services.AddScoped<FindTaxiPayouts>();
        builder.Services.AddScoped<IMonthlyCostSource, EfMonthlyCostSource>();
        builder.Services.AddScoped<IDocumentPostingPreviewSource, EfDocumentPostingPreviewSource>();
        builder.Services.AddScoped<PreviewExpensePosting>();
        builder.Services.AddScoped(sp => new PreviewLoanPosting(sp.GetRequiredService<IDocumentPostingPreviewSource>(), TimeProvider.System));
        builder.Services.AddScoped<IExpenseApprovalStore, EfExpenseApprovalStore>();
        builder.Services.AddScoped(sp => new ApproveExpensePosting(sp.GetRequiredService<IExpenseApprovalStore>(), TimeProvider.System));
        builder.Services.AddScoped<IBankCostSource, EfBankCostSource>();
        builder.Services.AddScoped<BankCostOverview>();
        builder.Services.AddScoped<IBankReviewStore, EfBankReviewStore>();
        builder.Services.AddScoped<SaveBankReviews>();
        builder.Services.AddScoped<EfBankMatchSource>();
        builder.Services.AddScoped<IBankReconciliationStore, EfBankReconciliationStore>();
        builder.Services.AddScoped<ConfirmBankDocumentLinks>();
        builder.Services.AddScoped<ReleaseBankDocumentLink>();
        builder.Services.AddScoped(sp => new MonthlyCostOverview(sp.GetRequiredService<IMonthlyCostSource>(), TimeProvider.System));
        builder.Services.AddSingleton(new OtpHasher(otpSecret!));
        builder.Services.AddHttpClient<ResendEmailSender>();
        builder.Services.AddHttpClient<IAgencyInvitationSender, AgencyInvitationSender>();
        builder.Services.AddHttpClient<AkarnetCloudBrowserClient>(client =>
            client.Timeout = TimeSpan.FromSeconds(45));
        builder.Services.AddHttpClient<LegacyCloudReportReader>(client =>
            client.Timeout = TimeSpan.FromSeconds(45));
        if (resendEnabled)
            builder.Services.AddScoped<ILoginEmailSender>(sp => sp.GetRequiredService<ResendEmailSender>());
        else
            builder.Services.AddScoped<ILoginEmailSender, DevelopmentEmailSender>();
        AuthenticationRegistration.AddTaxoraAuthentication(builder, googleEnabled, googleClient, googleSecret);
        var emailHourlyLimit = RateLimitRegistration.AddTaxoraRateLimits(builder);
        return new RuntimeSettings(frontendBase, googleEnabled, emailHourlyLimit, railwayProxy);
    }
}

internal sealed record RuntimeSettings(string FrontendBase, bool GoogleEnabled, int EmailHourlyLimit, bool RailwayProxy);

