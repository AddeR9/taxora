using System.Text;

namespace Taxora.Api.Accounting;

// An opt-in staging-only smoke test of the actual provider, not a mock and
// never customer data. No database or imports, only anonymous synthetic fixtures.
// Logs exactly model/status/token metrics and test outcomes, never document data.
internal sealed class DocumentAssistantCanary(IConfiguration config,IHttpClientFactory clients,
    ILogger<DocumentAssistantCanary> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(config["RAILWAY_ENVIRONMENT_ID"]!="77a0b6e9-011c-45c5-8ece-41a4e8c7c2fe"||
            !config.GetValue<bool>("AccountingAI:DocumentAssistantCanaryEnabled")||!DocumentAssistant.Enabled(config))return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);
            var samples=new[]{
                (Name:"explicit_issuer",Text:"Kontoutdrag;SEB\nPeriod;2026-01-01 till 2026-01-31\nDatum;Text;Belopp;Saldo\n2026-01-02;Exempel;-25;975\n",Kind:"bank_statement",Institute:"SEB"),
                (Name:"inferred_issuer",Text:"Kontohistorik\nClearingnummer för detta konto;6150\nValuta;SEK\nBokdag;Händelse;Belopp;Saldo\n2026-01-02;Exempel;-25;975\n",Kind:"bank_statement",Institute:"Handelsbanken"),
                (Name:"non_bank",Text:"Faktura\nAvsändare;Fiktiva Exempel AB\nFakturadatum;2026-01-05\nFörfallodag;2026-02-05\nAtt betala;1250\nValuta;SEK\n",Kind:"invoice",Institute:(string?)null)
            };
            foreach(var sample in samples)
            {
                var result=await new DocumentAssistant(config,clients).AnalyzeAsync(Encoding.UTF8.GetBytes(sample.Text),".csv",
                    "Undersök originalet. Vad är det för dokument och vem har utfärdat det? Motivera slutsatsen.",stoppingToken,syntheticDiagnostic:true);
                var pass=result.Status=="completed"&&result.Identity?.DocumentType==sample.Kind&&
                    (sample.Institute is null?result.Identity?.SuggestedInstitute is null:result.Identity?.SuggestedInstitute==sample.Institute);
                logger.LogInformation("DOCUMENT_ASSISTANT_CANARY case={Case} pass={Pass} status={Status} requestedModel={RequestedModel} returnedModel={ReturnedModel} requests={Requests} inputTokens={Input} outputTokens={Output} reasoningTokens={Reasoning} elapsedMs={Elapsed} errorCode={ErrorCode} errorParam={ErrorParam} syntheticError={SyntheticError}",
                    sample.Name,pass,result.Status,result.Diagnostics?.Model,result.Diagnostics?.ReturnedModel,result.Diagnostics?.Requests,
                    result.Diagnostics?.InputTokens,result.Diagnostics?.OutputTokens,result.Diagnostics?.ReasoningTokens,result.Diagnostics?.ElapsedMs,result.Diagnostics?.ProviderErrorCode,result.Diagnostics?.ProviderErrorParam,result.Diagnostics?.SyntheticErrorMessage);
            }
            if(config.GetValue<bool>("AccountingAI:DocumentSandboxCanaryEnabled"))
            {
                var sample=samples[1];
                var result=await new DocumentAssistant(config,clients).AnalyzeAsync(Encoding.UTF8.GetBytes(sample.Text),".csv",
                    "Använd shell för att läsa den bifogade originalfilen och identifiera dokument och bank.",stoppingToken,syntheticSandboxTest:true);
                var pass=result.Status=="completed"&&result.Identity?.SuggestedInstitute==sample.Institute&&result.Diagnostics?.HostedToolCalls>0;
                logger.LogInformation("DOCUMENT_ASSISTANT_CANARY case=hosted_shell pass={Pass} status={Status} returnedModel={Model} hostedCalls={Calls} errorCode={ErrorCode} errorParam={ErrorParam} syntheticError={SyntheticError}",pass,result.Status,result.Diagnostics?.ReturnedModel,result.Diagnostics?.HostedToolCalls,result.Diagnostics?.ProviderErrorCode,result.Diagnostics?.ProviderErrorParam,result.Diagnostics?.SyntheticErrorMessage);
            }
            logger.LogInformation("DOCUMENT_ASSISTANT_CANARY_FINISHED");
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
        catch(Exception ex)
        {
            // Never log provider response bodies or fixture contents.
            logger.LogWarning("DOCUMENT_ASSISTANT_CANARY_ABORTED type={Type}",ex.GetType().Name);
        }
    }
}
