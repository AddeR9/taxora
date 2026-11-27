using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261127180000_AdminDocumentCorrections")]
public sealed class AdminDocumentCorrections : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE "AdminDocumentCorrections" (
            "Id" uuid PRIMARY KEY,
            "DocumentId" uuid NOT NULL REFERENCES "AccountingDocuments" ("Id") ON DELETE RESTRICT,
            "ActorId" uuid NOT NULL REFERENCES "Users" ("Id") ON DELETE RESTRICT,
            "CreatedAt" timestamp with time zone NOT NULL,
            "PreviousRevision" uuid NOT NULL,
            "NextRevision" uuid NOT NULL,
            "BeforeJson" text NOT NULL,
            "AfterJson" text NOT NULL,
            "Reason" text NOT NULL,
            UNIQUE ("DocumentId", "PreviousRevision")
        );
        CREATE INDEX "IX_AdminDocumentCorrections_CreatedAt" ON "AdminDocumentCorrections" ("CreatedAt");
        CREATE FUNCTION taxora_reject_admin_correction_edit() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'Admin correction history is append-only';
        END;
        $$;
        CREATE TRIGGER "TR_AdminDocumentCorrections_Immutable"
          BEFORE UPDATE OR DELETE OR TRUNCATE ON "AdminDocumentCorrections"
          FOR EACH STATEMENT EXECUTE FUNCTION taxora_reject_admin_correction_edit();
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new System.NotSupportedException("Preserve admin correction history. Use a forward migration.");
}
