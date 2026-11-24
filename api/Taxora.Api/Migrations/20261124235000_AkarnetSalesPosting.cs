using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261124235000_AkarnetSalesPosting")]
public sealed class AkarnetSalesPosting : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<string>("SalesPostingJson","MonthlyReports",type:"text",nullable:true);
        m.AddColumn<string>("SalesPostingHistoryJson","MonthlyReports",type:"text",nullable:true);
        m.AddColumn<Guid>("SalesPostingRevision","MonthlyReports",type:"uuid",nullable:true);
    }
    protected override void Down(MigrationBuilder m)
    {
        m.DropColumn("SalesPostingJson","MonthlyReports");
        m.DropColumn("SalesPostingHistoryJson","MonthlyReports");
        m.DropColumn("SalesPostingRevision","MonthlyReports");
    }
}
