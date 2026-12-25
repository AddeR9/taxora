using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

// SQL-only. Revocation is a new immutable knowledge version that records who revoked it and why.
[DbContext(typeof(TaxoraDb))]
[Migration("20261224100000_LearnedPlacementRevocation")]
public sealed class LearnedPlacementRevocation : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE "PlacementKnowledge"
            ADD COLUMN "RevokedBy" uuid,
            ADD COLUMN "RevokeReason" text CHECK ("RevokeReason" IS NULL OR char_length("RevokeReason") <= 500),
            ADD CONSTRAINT "CK_PlacementKnowledge_Revoked" CHECK (("RevokedAt" IS NULL) = ("RevokedBy" IS NULL));
        CREATE INDEX "IX_PlacementProposals_KnowledgeOrganization" ON "PlacementProposals" ("KnowledgeId","OrganizationId");
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve learned placement history.");
}
