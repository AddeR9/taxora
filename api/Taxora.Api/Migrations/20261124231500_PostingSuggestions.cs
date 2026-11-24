using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;
namespace Taxora.Api.Migrations;
[DbContext(typeof(TaxoraDb))]
[Migration("20261124231500_PostingSuggestions")]
public sealed class PostingSuggestions : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<string>("PostingHintsJson","AccountingDocuments",type:"text",nullable:true);
        m.AddColumn<string>("PostingHintState","AccountingDocuments",type:"text",nullable:true);
        m.AddColumn<DateTimeOffset>("PostingHintStartedAt","AccountingDocuments",type:"timestamp with time zone",nullable:true);
        foreach(var column in new[] {"AIInputTokens","AIOutputTokens","HintInputTokens","HintOutputTokens"})
            m.AddColumn<int>(column,"AccountingDocuments",type:"integer",nullable:true);
    }
    protected override void Down(MigrationBuilder m)
    {
        foreach(var column in new[] {"PostingHintsJson","PostingHintState","PostingHintStartedAt","AIInputTokens","AIOutputTokens","HintInputTokens","HintOutputTokens"})
            m.DropColumn(column,"AccountingDocuments");
    }
}
