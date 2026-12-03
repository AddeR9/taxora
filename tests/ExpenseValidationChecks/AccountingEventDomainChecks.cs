using Taxora.Domain.Accounting;
using Taxora.Domain.Payments;

internal static class AccountingEventDomainChecks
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
        var date = new DateOnly(2026, 11, 30);
        var now = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        var payment = new Payment(Guid.NewGuid(), org, Guid.NewGuid(), PaymentDirection.Outgoing, new(1250m), date);
        var doc = new SettlementDocument(Guid.NewGuid(), org, Guid.NewGuid(), PaymentDirection.Outgoing, new(2500m));
        var result = PaymentAllocationPolicy.Confirm(payment, doc, doc.Revision, new(1250m),
            Guid.NewGuid(), actor, now, []);
        Check(result.Error == PaymentAllocationError.None && result.Allocation is not null, "settlement fixture");
        var allocation = result.Allocation!;
        var economic = AccountingEvent.FromSettlement(Guid.NewGuid(), payment, doc, allocation);

        Check(economic.Amount.Value == 1250m && economic.Amount != doc.GrossAmount &&
            economic.OccurredOn == date && economic.OrganizationId == org &&
            economic.Direction == PaymentDirection.Outgoing && economic.PaymentId == payment.Id &&
            economic.PaymentEvidenceId == payment.EvidenceId && economic.AllocationId == allocation.Id &&
            economic.DocumentId == doc.Id && economic.DocumentRevision == doc.Revision &&
            economic.EvidenceConfirmedBy == actor && economic.EvidenceConfirmedAt == now,
            "event uses allocated gross and retains complete evidence");

        void Event(Payment p, SettlementDocument d, PaymentAllocation a) =>
            _ = AccountingEvent.FromSettlement(Guid.NewGuid(), p, d, a);
        var otherPayment = new Payment(Guid.NewGuid(), org, Guid.NewGuid(), payment.Direction, payment.Amount, date);
        var revised = new SettlementDocument(doc.Id, org, Guid.NewGuid(), doc.Direction, doc.GrossAmount);
        var otherDoc = new SettlementDocument(Guid.NewGuid(), org, doc.Revision, doc.Direction, doc.GrossAmount);
        var foreignDoc = new SettlementDocument(doc.Id, Guid.NewGuid(), doc.Revision, doc.Direction, doc.GrossAmount);
        var wrongDirection = new SettlementDocument(doc.Id, org, doc.Revision, PaymentDirection.Incoming, doc.GrossAmount);
        var reducedDoc = new SettlementDocument(doc.Id, org, doc.Revision, doc.Direction, new(1000m));
        Reject<InvalidOperationException>(() => Event(otherPayment, doc, allocation), "unrelated payment");
        Reject<InvalidOperationException>(() => Event(payment, revised, allocation), "stale document revision");
        Reject<InvalidOperationException>(() => Event(payment, otherDoc, allocation), "unrelated document");
        Reject<InvalidOperationException>(() => Event(payment, foreignDoc, allocation), "foreign organization");
        Reject<InvalidOperationException>(() => Event(payment, wrongDirection, allocation), "direction mismatch");
        Reject<InvalidOperationException>(() => Event(payment, reducedDoc, allocation), "allocation exceeds document");
        Reject<InvalidOperationException>(() => Event(payment, doc, allocation.Release(actor, now.AddMinutes(1))), "released evidence");
        Reject<ArgumentException>(() => _ = AccountingEvent.FromSettlement(Guid.Empty, payment, doc, allocation), "empty event id");

        PostingLine Debit(string account, decimal amount) => new(account, PostingSide.Debit, new(amount));
        PostingLine Credit(string account, decimal amount) => new(account, PostingSide.Credit, new(amount));
        PostingLine[] rows = [Debit("5611",1000m), Debit("2641",250m), Credit("1930",1250m)];
        var bookingDate = new DateOnly(2026, 12, 1);
        Posting Make(IReadOnlyList<PostingLine> lines) =>
            new(Guid.NewGuid(), economic, bookingDate, "test-rule-v1", lines);
        var posting = Make(rows);
        Check(posting.OrganizationId == org && posting.Event == economic &&
            posting.AccountingDate == bookingDate && posting.Event.OccurredOn != posting.AccountingDate &&
            posting.RuleVersion == "test-rule-v1" && posting.TotalDebit == 1250m && posting.TotalCredit == 1250m,
            "explicit accounting date and balanced event representation");
        Check(posting.Lines[0].Debit == 1000m && posting.Lines[0].Credit == 0m &&
            posting.Lines[2].Debit == 0m && posting.Lines[2].Credit == 1250m, "one side per line");

        rows[0] = Debit("9999",1000m);
        Check(posting.Lines[0].Account == "5611", "posting copies mutable source list");
        Reject<NotSupportedException>(() => ((IList<PostingLine>)posting.Lines)[0] = rows[0], "posting lines immutable");
        Reject<ArgumentException>(() => _ = Debit("abc1",1m), "non-numeric account");
        Reject<ArgumentException>(() => _ = Debit("0123",1m), "invalid account syntax");
        Reject<ArgumentException>(() => _ = Debit("193",1m), "short account");
        Reject<ArgumentOutOfRangeException>(() => _ = new PostingLine("1930",(PostingSide)42,new(1m)), "unknown side");
        Reject<ArgumentOutOfRangeException>(() => _ = Debit("1930",0m), "zero amount");
        Reject<ArgumentOutOfRangeException>(() => _ = Debit("1930",-1m), "negative amount");
        Reject<ArgumentOutOfRangeException>(() => _ = Debit("1930",1.001m), "sub-ore amount");
        Reject<ArgumentException>(() => _ = Make([]), "empty posting");
        Reject<ArgumentException>(() => _ = Make([Debit("5611",1250m)]), "single line");
        Reject<ArgumentException>(() => _ = Make([Debit("5611",1250m), null!]), "null row");
        Reject<InvalidOperationException>(() => _ = Make([Debit("5611",1250m), Credit("1930",1249.99m)]), "unbalanced posting");
        Reject<InvalidOperationException>(() => _ = Make([Debit("5611",2500m), Credit("1930",2500m)]), "balanced but exceeds event");
        Reject<InvalidOperationException>(() => _ = Make([Debit("5611",100m), Credit("1930",100m)]), "balanced but incomplete event");
        Reject<ArgumentOutOfRangeException>(() => _ = new Posting(Guid.NewGuid(),economic,default,"test",rows), "missing accounting date");
        Reject<ArgumentException>(() => _ = new Posting(Guid.NewGuid(),economic,bookingDate," ",rows), "missing rule version");
        Reject<ArgumentException>(() => _ = posting.Confirm(Guid.Empty,now), "explicit confirmation actor");
        Reject<ArgumentOutOfRangeException>(() => _ = posting.Confirm(actor,now.AddSeconds(-1)), "confirmation before evidence");
        var confirmed = posting.Confirm(actor,now.AddMinutes(1));
        Check(confirmed.Proposal == posting && confirmed.ConfirmedBy == actor &&
            confirmed.ConfirmedAt == now.AddMinutes(1), "immutable proposal confirmation");

        var incoming = new Payment(Guid.NewGuid(),org,Guid.NewGuid(),PaymentDirection.Incoming,new(500m),date);
        var receivable = new SettlementDocument(Guid.NewGuid(),org,Guid.NewGuid(),PaymentDirection.Incoming,new(500m));
        var incomingAllocation = PaymentAllocationPolicy.Confirm(incoming,receivable,receivable.Revision,new(500m),
            Guid.NewGuid(),actor,now,[]).Allocation!;
        var receipt = AccountingEvent.FromSettlement(Guid.NewGuid(),incoming,receivable,incomingAllocation);
        var receiptPosting = new Posting(Guid.NewGuid(),receipt,bookingDate,"test-rule-v1",
            [Debit("1930",500m), Credit("1510",500m)]);
        Check(receipt.Direction == PaymentDirection.Incoming && receiptPosting.TotalCredit == 500m,
            "incoming settlement representation");

        Check(typeof(AccountingEvent).Assembly.GetName().Name == "Taxora.Domain" &&
            typeof(Posting).Assembly == typeof(Payment).Assembly &&
            !typeof(Posting).Assembly.GetReferencedAssemblies().Any(a => a.Name is "Taxora.Api" or "Taxora.Application" or "Taxora.Infrastructure"),
            "accounting domain independent of outer layers");
        Console.WriteLine("Accounting event and posting domain checks passed.");
    }
}
