using Taxora.Application.Payments;

internal static class MonthlyPaymentChecks
{
    private sealed class Spy : IMonthlyPaymentStore
    {
        public int Calls;
        public Task<MonthlyPaymentResult> ConfirmAsync(IReadOnlyList<RegisterManualPaymentRequest> requests,
            DateTimeOffset now, CancellationToken ct)
        { Calls++; return Task.FromResult(new MonthlyPaymentResult(ManualPaymentError.None, requests.Count)); }
    }
    private static void Check(bool condition, string name)
    { if (!condition) throw new Exception("Failed: " + name); }

    public static async Task RunAsync()
    {
        var clock = TimeProvider.System;
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(),"Europe/Stockholm").DateTime);
        var month = new DateOnly(date.Year,date.Month,1);
        MonthlyPaymentItem Item() => new(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),date,100m);
        var a = Item();
        var b = Item();
        var spy = new Spy();
        var useCase = new ConfirmMonthlyPayments(spy,clock);
        var req = new ConfirmMonthlyPaymentsRequest(Guid.NewGuid(),Guid.NewGuid(),month,[a,b],true);
        Task<MonthlyPaymentResult> Confirm(ConfirmMonthlyPaymentsRequest r) => useCase.ExecuteAsync(r,CancellationToken.None);
        foreach (var invalid in new[] { req with { Confirmed = false }, req with { Items = [] },
            req with { Items = [a,a] }, req with { Items = [a,b with { PaymentId = a.PaymentId }] },
            req with { Items = [a,b with { AllocationId = a.AllocationId }] },
            req with { Items = [a,b with { PaymentDate = month.AddDays(-1) }] },
            req with { Items = [a,b with { Amount = 0m }] }, req with { Items = [a,b with { DocumentRevision = Guid.Empty }] } })
            Check((await Confirm(invalid)).Error == ManualPaymentError.InvalidRequest, "invalid batch rejected");
        Check(spy.Calls == 0, "invalid batch never written");
        Check((await Confirm(req)).Count == 2 && spy.Calls == 1, "one command for all selected payments");
    }
}
