using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Taxora.Api.Data;

namespace Taxora.Api.Accounting;

// Single durable job per uploaded document. Claims are conditional; never overwrite a manual edit or exclusion.
public sealed class AccountingAnalysisWorker(IServiceScopeFactory scopes, IAccountingAnalyzer analyzer,
    IAccountingObjectStore store, ILogger<AccountingAnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!analyzer.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOne(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning("Accounting analysis worker failed: {ErrorType}", ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
    }

    private async Task RunOne(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxoraDb>();
        var now = DateTimeOffset.UtcNow;
        // Interrupted jobs become reviewable rather than silently spending again.
        await db.AccountingDocuments.Where(d => d.AnalysisState == "processing" && d.AnalysisStartedAt < now.AddMinutes(-10))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.AnalysisState, "failed"), ct);
        var doc = await db.AccountingDocuments.AsNoTracking()
            .Where(d => d.AnalysisState == "queued" && d.ExcludedAt == null && d.Status == "needs_review")
            .OrderBy(d => d.CreatedAt).FirstOrDefaultAsync(ct);
        if (doc is null) { await RunLegacyHint(db, ct); return; }
        var claim = Guid.NewGuid();
        var count = await db.AccountingDocuments.Where(d => d.Id == doc.Id && d.AnalysisState == "queued" && d.ExcludedAt == null && d.Status == "needs_review")
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.AnalysisState, "processing")
                .SetProperty(d => d.AnalysisClaim, (Guid?)claim).SetProperty(d => d.AnalysisStartedAt, (DateTimeOffset?)now), ct);
        if (count != 1) return;
        var target = db.AccountingDocuments.Where(d => d.Id == doc.Id && d.AnalysisClaim == claim && d.AnalysisState == "processing" && d.ExcludedAt == null && d.Status == "needs_review");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var bytes = await store.ReadAsync(doc.ObjectKey, timeout.Token);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                throw new InvalidDataException("Original integrity");
            var observed = scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>("AccountingAI:ExpenseDiscovery") &&
                analyzer is AccountingAnalyzer production
                ? await production.ObserveAsync(bytes,doc.ContentType,timeout.Token)
                : (Result: await analyzer.ReadAsync(bytes,doc.ContentType,timeout.Token), Observation: (ExpenseObservation?)null);
            var result = observed.Result;
            var reading = result.Reading;
            var hints = PostingSuggestion.Build(reading);
            var swedishNow = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Europe/Stockholm");
            var date = DocumentDatePolicy.ResolveDocumentDate(reading.Kind, reading.Ambiguous, reading.Date, DateOnly.FromDateTime(swedishNow.DateTime));
            DateOnly? period = DocumentDatePolicy.DocumentMonth(date);
            var kind = reading.Kind is "receipt" or "invoice" or "other" ? reading.Kind! : "other";
            var supplier = reading.Supplier?.Trim();
            if (supplier?.Length > 250 || supplier?.Any(char.IsControl) == true) supplier = null;
            var currency = reading.Currency is { Length: 3 } code && code.All(c => c is >= 'A' and <= 'Z') ? code : null;
            decimal? Valid(decimal? value) => value is >= -9999999999999999m and <= 9999999999999999m && decimal.Round(value.Value, 2) == value.Value ? value : null;
            var gross = Valid(reading.Gross);
            var vat = Valid(reading.Vat);
            if (gross is {} g && vat is {} v && (Math.Abs(v) > Math.Abs(g) || (v != 0 && Math.Sign(v) != Math.Sign(g)))) vat = null;
            if (observed.Observation is {} observation && !reading.IsTestDocument && period.HasValue &&
                kind is ("receipt" or "invoice") && hints != null && ExpenseMemory.IsEligible(hints))
            {
                try
                {
                    hints = await ExpenseMemory.Observe(db,doc,hints,observation,analyzer.Model,scope.ServiceProvider,timeout.Token);
                }
                catch (Exception ex) when (!timeout.IsCancellationRequested)
                {
                    logger.LogWarning("Optional expense discovery unavailable: {Failure}",ex.GetType().Name);
                }
            }
            var state = period.HasValue ? "sorted" : "review";
            await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.AnalysisState, state)
                .SetProperty(d => d.Kind, kind).SetProperty(d => d.Period, period).SetProperty(d => d.DocumentDate, date)
                .SetProperty(d => d.Supplier, supplier).SetProperty(d => d.Currency, currency)
                .SetProperty(d => d.GrossAmount, gross).SetProperty(d => d.VatAmount, vat)
                .SetProperty(d => d.PostingHintsJson, hints).SetProperty(d => d.PostingHintState, "done")
                .SetProperty(d => d.AIInputTokens, result.InputTokens).SetProperty(d => d.AIOutputTokens, result.OutputTokens)
                .SetProperty(d => d.AnalysisModel, analyzer.Model).SetProperty(d => d.Revision, Guid.NewGuid()), ct);
            // Measurement only. A failure here must never change the analysis result.
            if (scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>(AutoPostingShadow.Flag))
            {
                try { await AutoPostingShadow.Record(db, doc.Id, analyzer.Model, ct,
                    scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>(AccountRuleStore.Flag)); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Auto-posting shadow unavailable: {ErrorType}", ex.GetType().Name);
                }
            }
            // A proposal only suggests. Without an observation there is nothing to match, so the document is left as before.
            if (scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>(LearnedPlacementStore.Flag) &&
                observed.Observation is { } seen && kind is ("receipt" or "invoice"))
            {
                try
                {
                    var description = ExpenseDiscovery.SafeText(seen.Description);
                    var memory = ExpenseMemory.Read(hints);
                    await LearnedPlacementStore.Propose(db, doc.Id, description, async token =>
                        memory is { Vector: { } v, Space: { } s } ? (s, v) :
                            await ExpenseMemory.Embed(description!, scope.ServiceProvider, token), timeout.Token);
                }
                // Never let placement, including its timeout, turn a completed analysis into a failure.
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Learned placement unavailable: {ErrorType}", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogWarning("Accounting document analysis failed: {ErrorType}", ex.GetType().Name);
            await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.AnalysisState, "failed"), ct);
        }
    }

    // Explicitly requested old-document classification only; never overwrite reviewed metadata.
    private async Task RunLegacyHint(TaxoraDb db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.AccountingDocuments.Where(d => d.PostingHintState == "processing" && d.PostingHintStartedAt < now.AddMinutes(-10))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintState, "failed"), ct);
        var doc = await db.AccountingDocuments.AsNoTracking().Where(d => d.PostingHintState == "queued" &&
            d.ExcludedAt == null && d.PostingJson == null && d.AnalysisState != "queued" && d.AnalysisState != "processing" && d.AnalysisState != "manual_akarnet" && d.IncomeStatementJson == null && d.AnalysisState != "income_review")
            .OrderBy(d => d.CreatedAt).FirstOrDefaultAsync(ct);
        if (doc is null) return;
        var claim = db.AccountingDocuments.Where(d => d.Id == doc.Id && d.Revision == doc.Revision && d.PostingHintState == "queued" &&
            d.ExcludedAt == null && d.PostingJson == null);
        if (await claim.ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintState, "processing")
            .SetProperty(d => d.PostingHintStartedAt, (DateTimeOffset?)now), ct) != 1) return;
        var target = db.AccountingDocuments.Where(d => d.Id == doc.Id && d.Revision == doc.Revision && d.PostingHintState == "processing" &&
            d.ExcludedAt == null && d.PostingJson == null);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var bytes = await store.ReadAsync(doc.ObjectKey, timeout.Token);
            if (bytes.LongLength != doc.ByteLength || Convert.ToHexString(SHA256.HashData(bytes)) != doc.Sha256)
                throw new InvalidDataException("Original integrity");
            var result = await analyzer.ReadAsync(bytes, doc.ContentType, timeout.Token);
            var hints = PostingSuggestion.Build(result.Reading);
            // Only classification and usage change. Existing manually verified values are preserved.
            await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintsJson, hints)
                .SetProperty(d => d.PostingHintState, "done").SetProperty(d => d.HintInputTokens, result.InputTokens)
                .SetProperty(d => d.HintOutputTokens, result.OutputTokens).SetProperty(d => d.Revision, Guid.NewGuid()), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogWarning("Legacy posting hint failed: {ErrorType}", ex.GetType().Name);
            await target.ExecuteUpdateAsync(s => s.SetProperty(d => d.PostingHintState, "failed"), ct);
        }
    }
}
