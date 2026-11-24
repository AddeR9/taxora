using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261124170000_AccountingDocumentAnalysis")]
public sealed class AccountingDocumentAnalysis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("AnalysisState", "AccountingDocuments", type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "manual");
        migrationBuilder.AddColumn<DateTimeOffset>("AnalysisStartedAt", "AccountingDocuments", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<Guid>("AnalysisClaim", "AccountingDocuments", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<DateOnly>("DocumentDate", "AccountingDocuments", type: "date", nullable: true);
        migrationBuilder.AddColumn<string>("Supplier", "AccountingDocuments", type: "character varying(250)", maxLength: 250, nullable: true);
        migrationBuilder.AddColumn<string>("Currency", "AccountingDocuments", type: "character varying(3)", maxLength: 3, nullable: true);
        migrationBuilder.AddColumn<decimal>("GrossAmount", "AccountingDocuments", type: "numeric(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>("VatAmount", "AccountingDocuments", type: "numeric(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<string>("AnalysisModel", "AccountingDocuments", type: "character varying(80)", maxLength: 80, nullable: true);
        migrationBuilder.CreateIndex("IX_AccountingDocuments_AnalysisState_CreatedAt", "AccountingDocuments", new[] { "AnalysisState", "CreatedAt" });
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_AccountingDocuments_AnalysisState_CreatedAt", "AccountingDocuments");
        migrationBuilder.DropColumn("AnalysisState", "AccountingDocuments");
        migrationBuilder.DropColumn("AnalysisStartedAt", "AccountingDocuments");
        migrationBuilder.DropColumn("AnalysisClaim", "AccountingDocuments");
        migrationBuilder.DropColumn("DocumentDate", "AccountingDocuments");
        migrationBuilder.DropColumn("Supplier", "AccountingDocuments");
        migrationBuilder.DropColumn("Currency", "AccountingDocuments");
        migrationBuilder.DropColumn("GrossAmount", "AccountingDocuments");
        migrationBuilder.DropColumn("VatAmount", "AccountingDocuments");
        migrationBuilder.DropColumn("AnalysisModel", "AccountingDocuments");
    }
}
