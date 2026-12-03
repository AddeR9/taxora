using Taxora.Domain.Payments;

internal static class PaymentDomainChecks
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
    }

    private static void Reject<T>(Action action, string name) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Failed: " + name);
    }

    public static void Run()
    {
        foreach (var invalid in new[] { 0m, -1m, 1.001m, decimal.MaxValue })
            Reject<ArgumentOutOfRangeException>(() => _ = new SekAmount(invalid), "invalid SEK amount");
        Check(new SekAmount(12.34m) == new SekAmount(12.34m) &&
            new SekAmount(SekAmount.Maximum).Value == SekAmount.Maximum, "exact SEK value equality and storage limit");

        var org = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        Payment MakePayment(decimal amount, Guid? organization = null, PaymentDirection direction = PaymentDirection.Outgoing) =>
            new(Guid.NewGuid(), organization ?? org, Guid.NewGuid(), direction, new(amount), new DateOnly(2026, 12, 1));
        SettlementDocument MakeDocument(decimal amount, Guid? organization = null, PaymentDirection direction = PaymentDirection.Outgoing) =>
            new(Guid.NewGuid(), organization ?? org, Guid.NewGuid(), direction, new(amount));
        PaymentAllocationResult Confirm(Payment payment, SettlementDocument document, decimal amount,
            PaymentAllocation[] existing, Guid? id = null, Guid? revision = null, Guid? user = null) =>
            PaymentAllocationPolicy.Confirm(payment, document, revision ?? document.Revision,
                new(amount), id ?? Guid.NewGuid(), user ?? actor, now, existing);

        var payment = MakePayment(1000m);
        var document = MakeDocument(800m);
        var other = MakeDocument(700m);
        var secondPayment = MakePayment(500m);
        Check(payment.PaymentDate == new DateOnly(2026,12,1), "payment date stays independent of confirmation date");

        var first = Confirm(payment, document, 400m, []);
        Check(first.Error == PaymentAllocationError.None && first.Allocation is { IsActive: true } &&
            first.Allocation.Amount.Value == 400m && first.Allocation.DocumentRevision == document.Revision &&
            first.Allocation.ConfirmedBy == actor, "confirmed partial settlement");
        var a = first.Allocation!;
        var split = Confirm(payment, other, 600m, [a]);
        Check(split.Error == PaymentAllocationError.None, "one payment allocated to multiple documents");
        var b = split.Allocation!;
        var remainder = Confirm(secondPayment, document, 400m, [a]);
        Check(remainder.Error == PaymentAllocationError.None, "one document settled by multiple payments");
        var c = remainder.Allocation!;
        Check(Confirm(payment, other, 1m, [a,b]).Error == PaymentAllocationError.PaymentAmountExceeded,
            "cannot reuse exhausted payment");
        Check(Confirm(secondPayment, document, 1m, [a,c]).Error == PaymentAllocationError.DocumentAmountExceeded,
            "cannot overpay document");
        Check(Confirm(payment, document, 1m, [a], id:a.Id).Error == PaymentAllocationError.DuplicateAllocation,
            "allocation identity cannot be reused");
        Check(Confirm(payment, document, 1m, [a,a]).Error == PaymentAllocationError.InvalidSnapshot,
            "duplicated snapshot fails closed");
        Check(Confirm(payment, document, 1m, [], revision:Guid.NewGuid()).Error == PaymentAllocationError.StaleDocumentRevision,
            "expected revision mismatch");
        var revised = new SettlementDocument(document.Id, org, Guid.NewGuid(), document.Direction, document.GrossAmount);
        Check(Confirm(secondPayment, revised, 1m, [a]).Error == PaymentAllocationError.StaleDocumentRevision,
            "active allocations against a previous revision require review");
        Check(Confirm(payment, MakeDocument(800m, Guid.NewGuid()), 100m, []).Error == PaymentAllocationError.OrganizationMismatch,
            "tenant isolation");
        Check(Confirm(payment, MakeDocument(800m, direction:PaymentDirection.Incoming), 100m, []).Error == PaymentAllocationError.DirectionMismatch,
            "incoming and outgoing evidence cannot be mixed");
        Check(Confirm(payment, document, 100m, [], user:Guid.Empty).Error == PaymentAllocationError.InvalidConfirmation,
            "explicit actor required");

        var released = a.Release(actor, now.AddMinutes(1));
        Check(!released.IsActive && a.IsActive && released.Id == a.Id && released.ConfirmedAt == a.ConfirmedAt &&
            released.Amount == a.Amount && released.ReleasedBy == actor, "release preserves history and original evidence");
        Reject<InvalidOperationException>(() => released.Release(actor, now.AddMinutes(2)), "cannot release twice");
        Reject<ArgumentOutOfRangeException>(() => a.Release(actor, now.AddMinutes(-1)), "release cannot precede confirmation");
        Check(Confirm(payment, other, 100m, [released,b]).Error == PaymentAllocationError.None,
            "released amount becomes available");
        Check(Confirm(payment, document, 100m, [released], id:a.Id).Error == PaymentAllocationError.DuplicateAllocation,
            "released allocation ID cannot be reused");

        var incoming = MakePayment(500m, direction:PaymentDirection.Incoming);
        var receivable = MakeDocument(500m, direction:PaymentDirection.Incoming);
        Check(Confirm(incoming, receivable, 500m, []).Error == PaymentAllocationError.None, "incoming settlement");
        Check(Confirm(payment, document, 100m, [released,b,c]).Error == PaymentAllocationError.None,
            "both affected identities consume only their active allocated amounts");
        Check(typeof(Payment).Assembly.GetName().Name == "Taxora.Domain" &&
            typeof(PaymentAllocationPolicy).Assembly == typeof(Payment).Assembly &&
            !typeof(Payment).Assembly.GetReferencedAssemblies().Any(a => a.Name is "Taxora.Api" or "Taxora.Application" or "Taxora.Infrastructure"),
            "payment domain independent of outer layers");
        Console.WriteLine("Payment domain checks passed.");
    }
}
