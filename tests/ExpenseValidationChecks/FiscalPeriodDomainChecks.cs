using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

internal static class FiscalPeriodDomainChecks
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
        var now = new DateTimeOffset(2027, 1, 5, 10, 0, 0, TimeSpan.Zero);
        var year = new FiscalYear(Guid.NewGuid(), org, 2026);
        var next = new FiscalYear(Guid.NewGuid(), org, 2027);
        var dec = year.OpenMonth(12, Guid.NewGuid());
        var jan = next.OpenMonth(1, Guid.NewGuid());

        Check(year.Start == new DateOnly(2026,1,1) && year.End == new DateOnly(2026,12,31) &&
            year.Contains(year.Start) && year.Contains(year.End) && !year.Contains(next.Start),
            "calendar year inclusive boundaries");
        Check(dec.Start == new DateOnly(2026,12,1) && dec.End == year.End &&
            dec.Contains(dec.Start) && dec.Contains(dec.End) && !dec.Contains(jan.Start),
            "December and January separated");
        var months = Enumerable.Range(1,12).Select(m => year.OpenMonth(m,Guid.NewGuid())).ToArray();
        Check(months[0].Start == year.Start && months[^1].End == year.End &&
            months.Zip(months.Skip(1), (a,b) => a.End.AddDays(1) == b.Start).All(x => x),
            "twelve continuous non-overlapping months");
        var leap = new FiscalYear(Guid.NewGuid(),org,2024).OpenMonth(2,Guid.NewGuid());
        Check(leap.End == new DateOnly(2024,2,29) && months[1].End == new DateOnly(2026,2,28),
            "leap year month length");
        Check(new FiscalYear(Guid.NewGuid(),org,9999).OpenMonth(12,Guid.NewGuid()).End == DateOnly.MaxValue,
            "no overflow at supported upper calendar boundary");
        Reject<ArgumentException>(() => _ = new FiscalYear(Guid.Empty,org,2026), "empty fiscal year id");
        Reject<ArgumentException>(() => _ = new FiscalYear(Guid.NewGuid(),Guid.Empty,2026), "empty tenant");
        Reject<ArgumentOutOfRangeException>(() => _ = new FiscalYear(Guid.NewGuid(),org,0), "invalid year");
        Reject<ArgumentOutOfRangeException>(() => _ = new FiscalYear(Guid.NewGuid(),org,10000), "invalid year upper bound");
        Reject<ArgumentOutOfRangeException>(() => _ = year.OpenMonth(0,Guid.NewGuid()), "invalid month");
        Reject<ArgumentOutOfRangeException>(() => _ = year.OpenMonth(13,Guid.NewGuid()), "invalid month upper bound");
        Reject<ArgumentException>(() => _ = year.OpenMonth(1,Guid.Empty), "missing revision");

        var payment = new Payment(Guid.NewGuid(),org,Guid.NewGuid(),PaymentDirection.Outgoing,
            new(1000m),new DateOnly(2026,12,31));
        var document = new SettlementDocument(Guid.NewGuid(),org,Guid.NewGuid(),PaymentDirection.Outgoing,new(1000m));
        var allocation = PaymentAllocationPolicy.Confirm(payment,document,document.Revision,new(1000m),
            Guid.NewGuid(),actor,now,[]).Allocation!;
        var economic = AccountingEvent.FromSettlement(Guid.NewGuid(),payment,document,allocation);
        Posting Make(DateOnly date) => new(Guid.NewGuid(),economic,date,"test-only",
            [new("5611",PostingSide.Debit,new(1000m)),new("1930",PostingSide.Credit,new(1000m))]);

        var december = Make(new DateOnly(2026,12,31));
        var january = Make(new DateOnly(2027,1,1));
        Check(PeriodPostingPolicy.Check(december,dec,dec.Revision) == PeriodPostingError.None &&
            PeriodPostingPolicy.Check(january,jan,jan.Revision) == PeriodPostingError.None,
            "policy uses explicit accounting date; does not decide recognition or tax date");
        Check(january.Event.OccurredOn == year.End && january.AccountingDate == next.Start,
            "payment date stays independent across year boundary");
        Check(PeriodPostingPolicy.Check(january,dec,dec.Revision) == PeriodPostingError.DateOutsidePeriod &&
            PeriodPostingPolicy.Check(december,jan,jan.Revision) == PeriodPostingError.DateOutsidePeriod,
            "wrong period is rejected rather than silently moved");
        var foreign = new FiscalYear(Guid.NewGuid(),Guid.NewGuid(),2026).OpenMonth(12,Guid.NewGuid());
        Check(PeriodPostingPolicy.Check(december,foreign,foreign.Revision) == PeriodPostingError.OrganizationMismatch,
            "foreign organization rejected");
        Check(PeriodPostingPolicy.Check(december,dec,Guid.Empty) == PeriodPostingError.StalePeriodRevision,
            "expected revision mandatory");
        Reject<InvalidOperationException>(() => _ = dec.Lock(Guid.NewGuid(),Guid.NewGuid(),actor,now), "stale lock");
        Reject<ArgumentException>(() => _ = dec.Lock(dec.Revision,dec.Revision,actor,now), "lock requires new revision");
        Reject<ArgumentException>(() => _ = dec.Lock(dec.Revision,Guid.Empty,actor,now), "empty new revision");
        Reject<ArgumentException>(() => _ = dec.Lock(dec.Revision,Guid.NewGuid(),Guid.Empty,now), "lock requires actor");
        Reject<ArgumentOutOfRangeException>(() => _ = dec.Lock(dec.Revision,Guid.NewGuid(),actor,default), "lock requires timestamp");

        var lockRevision = Guid.NewGuid();
        var locked = dec.Lock(dec.Revision,lockRevision,actor,now);
        Check(locked.IsLocked && locked.LockedBy == actor && locked.LockedAt == now &&
            locked.Revision == lockRevision && locked.FiscalYear == dec.FiscalYear &&
            locked.Month == dec.Month && locked.Start == dec.Start && locked.End == dec.End &&
            !dec.IsLocked && dec.LockedAt is null, "immutable lock preserves period identity and audit metadata");
        Check(PeriodPostingPolicy.Check(december,locked,dec.Revision) == PeriodPostingError.StalePeriodRevision,
            "old revision rejected against current locked snapshot");
        Check(PeriodPostingPolicy.Check(december,locked,lockRevision) == PeriodPostingError.PeriodLocked,
            "locked period rejects new admission");
        Reject<InvalidOperationException>(() => _ = locked.Lock(lockRevision,Guid.NewGuid(),actor,now),
            "cannot relock or mutate lock history");
        Check(PeriodPostingPolicy.Check(january,jan,jan.Revision) == PeriodPostingError.None,
            "locking December does not lock January");

        Check(typeof(FiscalYear).Assembly.GetName().Name == "Taxora.Domain" &&
            typeof(FiscalPeriod).Assembly == typeof(Posting).Assembly &&
            typeof(PeriodPostingPolicy).Assembly == typeof(FiscalYear).Assembly,
            "fiscal period domain boundary");
        Console.WriteLine("Fiscal period domain checks passed.");
    }
}
