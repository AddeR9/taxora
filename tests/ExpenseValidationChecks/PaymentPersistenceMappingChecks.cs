using Taxora.Domain.Payments;
using Taxora.Infrastructure.Persistence.Payments;

internal static class PaymentPersistenceMappingChecks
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
        var org = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var releaseActor = Guid.NewGuid();
        var confirmedAt = new DateTimeOffset(2026, 12, 8, 11, 0, 0, TimeSpan.FromHours(1)).AddTicks(1234567);
        var releaseAt = confirmedAt.AddMinutes(2).AddTicks(4);
        foreach (var direction in new[] { PaymentDirection.Outgoing, PaymentDirection.Incoming })
        {
            var payment = new Payment(Guid.NewGuid(), org, Guid.NewGuid(), direction,
                new SekAmount(4500.12m), new DateOnly(2026, 10, 3));
            var document = new SettlementDocument(Guid.NewGuid(), org, Guid.NewGuid(),
                direction, new SekAmount(5000.34m));
            var pRow = PaymentPersistenceMapper.ToRecord(payment);
            var dRow = PaymentPersistenceMapper.ToRecord(document);
            var p = PaymentPersistenceMapper.ToDomain(pRow);
            var d = PaymentPersistenceMapper.ToDomain(dRow);
            Check(p.Id == payment.Id && p.OrganizationId == org && p.EvidenceId == payment.EvidenceId &&
                p.Direction == direction && p.Amount == payment.Amount && p.PaymentDate == payment.PaymentDate,
                "payment round trip preserves exact evidence and date");
            Check(d.Id == document.Id && d.OrganizationId == org && d.Revision == document.Revision &&
                d.Direction == direction && d.GrossAmount == document.GrossAmount, "document revision round trip");
            var allocation = PaymentAllocationPolicy.Confirm(payment, document, document.Revision,
                new SekAmount(1234.56m), Guid.NewGuid(), actor, confirmedAt, []).Allocation!;
            var activeRow = PaymentPersistenceMapper.ToRecord(allocation, p, d);
            var active = PaymentPersistenceMapper.ToDomain(activeRow, p, d);
            Check(active.IsActive && active.Id == allocation.Id && active.OrganizationId == org &&
                active.PaymentId == payment.Id && active.DocumentId == document.Id &&
                active.DocumentRevision == document.Revision && active.Amount == allocation.Amount &&
                active.ConfirmedBy == actor && active.ConfirmedAt.Offset == TimeSpan.Zero &&
                active.ConfirmedAt.UtcDateTime.Ticks == confirmedAt.UtcDateTime.Ticks / 10 * 10 &&
                active.ReleasedBy == null && active.ReleasedAt == null, "active allocation round trip");
            var released = allocation.Release(releaseActor, releaseAt);
            var row = PaymentPersistenceMapper.ToRecord(released, p, d);
            var history = PaymentPersistenceMapper.ToDomain(row, p, d);
            Check(!history.IsActive && history.Id == active.Id && history.Amount == active.Amount &&
                history.ConfirmedBy == actor && history.ConfirmedAt == active.ConfirmedAt &&
                history.ReleasedBy == releaseActor && history.ReleasedAt is { } restoredRelease &&
                restoredRelease.Offset == TimeSpan.Zero &&
                restoredRelease.UtcDateTime.Ticks == releaseAt.UtcDateTime.Ticks / 10 * 10,
                "released allocation round trip retains confirmation and release audit");
            Check(PaymentAllocationPolicy.Confirm(p, d, d.Revision, new SekAmount(4500.12m),
                Guid.NewGuid(), actor, confirmedAt, [history]).Error == PaymentAllocationError.None,
                "restored released history does not consume amount");
            Check(PaymentAllocationPolicy.Confirm(p, d, d.Revision, new SekAmount(4500.12m),
                Guid.NewGuid(), actor, confirmedAt, [active]).Error == PaymentAllocationError.PaymentAmountExceeded,
                "restored active allocation consumes amount");
            var revised = new SettlementDocument(d.Id, org, Guid.NewGuid(), direction, d.GrossAmount);
            Reject<InvalidOperationException>(() => PaymentPersistenceMapper.ToRecord(allocation, p, revised),
                "cannot write allocation against different revision");
            Reject<InvalidOperationException>(() => PaymentPersistenceMapper.ToDomain(row, p, revised),
                "cannot load allocation against different revision");
            var unrelated = new Payment(Guid.NewGuid(), org, Guid.NewGuid(), direction, p.Amount, p.PaymentDate);
            Reject<InvalidOperationException>(() => PaymentPersistenceMapper.ToDomain(row, unrelated, d),
                "cannot load allocation with unrelated payment");
            var foreign = new SettlementDocument(d.Id, Guid.NewGuid(), d.Revision, direction, d.GrossAmount);
            Reject<InvalidOperationException>(() => PaymentPersistenceMapper.ToDomain(row, p, foreign),
                "cannot load cross-tenant allocation");
            row.Direction = direction == PaymentDirection.Outgoing ? 1 : 0;
            Reject<InvalidOperationException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load mismatching direction");
            row.Direction = (int)direction;
            row.Amount = 4500.13m;
            Reject<InvalidOperationException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load allocation above individual payment amount");
            row.Amount = 1.001m;
            Reject<ArgumentOutOfRangeException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load fractional ore");
            row.Amount = 1234.56m;
            row.ReleasedBy = null;
            Reject<ArgumentException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load incomplete release audit");
            row.ReleasedBy = releaseActor;
            row.ReleasedAt = row.ConfirmedAt.AddSeconds(-1);
            Reject<ArgumentOutOfRangeException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load release before confirmation");
            row.ReleasedAt = releaseAt;
            row.ConfirmedBy = Guid.Empty;
            Reject<ArgumentException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load missing confirmation actor");
            row.ConfirmedBy = actor;
            row.ConfirmedAt = default;
            Reject<ArgumentOutOfRangeException>(() => PaymentPersistenceMapper.ToDomain(row, p, d),
                "cannot load default confirmation timestamp");
            pRow.Direction = 2;
            Reject<ArgumentOutOfRangeException>(() => PaymentPersistenceMapper.ToDomain(pRow),
                "unknown persisted direction rejected");
            pRow.Direction = (int)direction;
            pRow.Amount = 0m;
            Reject<ArgumentOutOfRangeException>(() => PaymentPersistenceMapper.ToDomain(pRow),
                "nonpositive payment rejected");
            dRow.Revision = Guid.Empty;
            Reject<ArgumentException>(() => PaymentPersistenceMapper.ToDomain(dRow),
                "missing document revision rejected");
        }
        Check(typeof(PaymentPersistenceMapper).Assembly.GetName().Name == "Taxora.Infrastructure",
            "mapper lives in infrastructure");
        Console.WriteLine("Payment persistence mapping checks passed.");
    }
}
