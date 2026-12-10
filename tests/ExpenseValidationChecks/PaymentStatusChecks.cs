using Taxora.Domain.Payments;

internal static class PaymentStatusChecks
{
    private static void Check(bool condition, string name)
    { if (!condition) throw new Exception("Failed: " + name); }

    public static void Run()
    {
        var org = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        var doc = new SettlementDocument(Guid.NewGuid(), org, Guid.NewGuid(),
            PaymentDirection.Outgoing, new SekAmount(1000m));
        PaymentAllocation Allocate(decimal amount, DateTimeOffset at, SettlementDocument? target = null)
        {
            var d = target ?? doc;
            var p = new Payment(Guid.NewGuid(), d.OrganizationId, Guid.NewGuid(), d.Direction,
                new SekAmount(amount), new DateOnly(2026, 12, 9));
            return PaymentAllocationPolicy.Confirm(p, d, d.Revision, new SekAmount(amount),
                Guid.NewGuid(), owner, at, []).Allocation!;
        }

        var a = Allocate(400m, now);
        var b = Allocate(600m, now.AddMinutes(1));
        var oldUnpaid = new UnpaidConfirmation(org, doc.Id, doc.Revision, owner, now.AddMinutes(-1));
        var freshUnpaid = oldUnpaid with { ConfirmedAt = now.AddMinutes(5) };
        var releasedA = a.Release(owner, now.AddMinutes(2));
        var releasedB = b.Release(owner, now.AddMinutes(3));

        void Status(PaymentAllocation[] history, PaymentStatus status, decimal confirmed, decimal unallocated,
            string name, UnpaidConfirmation? unpaid = null)
        {
            var result = PaymentStatusPolicy.Assess(doc, history, unpaid);
            Check(result.Error == PaymentStatusError.None &&
                result.Assessment == new PaymentStatusAssessment(status, confirmed, unallocated), name);
        }
        Status([], PaymentStatus.Unknown, 0m, 1000m, "no evidence is unknown");
        Status([], PaymentStatus.Unpaid, 0m, 1000m, "explicit unpaid assertion", oldUnpaid);
        Status([a], PaymentStatus.PartiallyPaid, 400m, 600m, "confirmed partial");
        Status([a,b], PaymentStatus.Paid, 1000m, 0m, "multiple payments settle entire gross");
        Status([a,b], PaymentStatus.Paid, 1000m, 0m, "later payments supersede unpaid assertion", oldUnpaid);
        Status([releasedA,b], PaymentStatus.PartiallyPaid, 600m, 400m, "released allocation not counted");
        Status([releasedA,releasedB], PaymentStatus.Unknown, 0m, 1000m, "undo is not unpaid evidence");
        Status([releasedA,releasedB], PaymentStatus.Unknown, 0m, 1000m, "old unpaid assertion stays superseded", oldUnpaid);
        Status([releasedA,releasedB], PaymentStatus.Unpaid, 0m, 1000m, "new explicit assertion after undo", freshUnpaid);
        Status([releasedA,releasedB,Allocate(1000m,now.AddMinutes(4))], PaymentStatus.Paid, 1000m, 0m,
            "replacement counted once");
        Check(PaymentStatusPolicy.Assess(doc,[a],freshUnpaid).Error == PaymentStatusError.ConflictingEvidence,
            "unpaid assertion conflicts with active settlement");
        Check(PaymentStatusPolicy.Assess(doc,[],oldUnpaid with { ConfirmedBy = Guid.Empty }).Error ==
            PaymentStatusError.InvalidUnpaidConfirmation, "actor required");
        Check(PaymentStatusPolicy.Assess(doc,[],oldUnpaid with { DocumentRevision = Guid.NewGuid() }).Error ==
            PaymentStatusError.InvalidUnpaidConfirmation, "assertion revision required");
        Check(PaymentStatusPolicy.Assess(doc,[],oldUnpaid with { OrganizationId = Guid.NewGuid() }).Error ==
            PaymentStatusError.InvalidUnpaidConfirmation, "assertion tenant required");
        Check(PaymentStatusPolicy.Assess(doc,[a,a]).Error == PaymentStatusError.InvalidSnapshot,
            "duplicate allocation rejected");
        Check(PaymentStatusPolicy.Assess(doc,[a,b,Allocate(1m,now)]).Error == PaymentStatusError.InvalidSnapshot,
            "over-allocation rejected");
        var revised = new SettlementDocument(doc.Id,org,Guid.NewGuid(),doc.Direction,doc.GrossAmount);
        Check(PaymentStatusPolicy.Assess(revised,[a]).Error == PaymentStatusError.StaleDocumentRevision,
            "active older revision rejected");
        Check(PaymentStatusPolicy.Assess(revised,[releasedA]).Assessment?.Status == PaymentStatus.Unknown,
            "historical released revision does not imply unpaid");
        var other = new SettlementDocument(Guid.NewGuid(),org,Guid.NewGuid(),doc.Direction,doc.GrossAmount);
        Check(PaymentStatusPolicy.Assess(doc,[Allocate(100m,now,other)]).Error == PaymentStatusError.InvalidSnapshot,
            "other document rejected");
        var otherTenant = new SettlementDocument(doc.Id,Guid.NewGuid(),doc.Revision,doc.Direction,doc.GrossAmount);
        Check(PaymentStatusPolicy.Assess(doc,[Allocate(100m,now,otherTenant)]).Error == PaymentStatusError.InvalidSnapshot,
            "other tenant rejected");
        var incoming = new SettlementDocument(Guid.NewGuid(),org,Guid.NewGuid(),PaymentDirection.Incoming,new SekAmount(100m));
        Check(PaymentStatusPolicy.Assess(incoming,[Allocate(100m,now,incoming)]).Assessment?.Status == PaymentStatus.Paid,
            "same status rule for receivables");
        Console.WriteLine("Payment status domain checks passed.");
    }
}
