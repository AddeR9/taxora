using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Taxora.Api.Accounting;

// AI chooses source coordinates and classifies rows; this code only replays
// the plan on the original. No bank-specific header, table shape or template
// is required. All populated rows must be accounted for before publishing.
public static class BankSourcePlan
{
    // Compact, non-content-bearing representation for the existing audit registry:
    // [source, firstRowInclusive, lastRowInclusive, kind], where kind is
    // 0=transaction, 1=header, 2=metadata, 3=summary.
    public const int MaxRanges=40;
    public static BankTableRead Build(byte[] original,string extension,int[][]? ranges)
        =>Build(TabularDocumentReader.Read(original,extension),original,ranges);

    public static BankTableRead Build(TabularDocumentReader.Document document,byte[] original,int[][]? ranges)
    {
        BankTableRead Fail(string code)=>new(null,code);
        if(document.Error is not null)return Fail("source_decode_"+document.Error);
        if(ranges is null||ranges.Length is <1 or >MaxRanges||
            ranges.Any(r=>r is null||r.Length!=4||r[0]<0||r[0]>=document.Sources.Length||
                r[1]<0||r[2]<r[1]||r[2]>=document.Sources[r[0]].Rows.Length||r[3] is <0 or >3))
            return Fail("invalid_source_ranges");
        var chosen=ranges.Select(r=>r[0]).Distinct().ToArray();
        // Delimiter alternatives are views of ONE file; never mix them.
        var delimited=document.Sources.Any(s=>s.Delimiter is not null);
        if(delimited&&chosen.Length!=1)return Fail("multiple_delimiter_views");
        var expected=delimited?document.Sources.Where(s=>s.Index==chosen[0]):
            document.Sources.Where(s=>s.PopulatedRows>0);
        // Keep row order in the proposed plan (e.g. sheets in chronological order).
        var seen=new HashSet<(int Source,int Row)>();
        var transactions=new List<TabularDocumentReader.Row>();
        var excluded=new List<TabularDocumentReader.Row>();
        var headers=new List<TabularDocumentReader.Row>();
        foreach(var range in ranges)
        {
            var source=document.Sources[range[0]];
            for(var i=range[1];i<=range[2];i++)
            {
                if(!seen.Add((source.Index,i)))return Fail("overlapping_source_ranges");
                var row=source.Rows[i];
                if(row.Cells.All(string.IsNullOrWhiteSpace))continue;
                if(range[3]==0)transactions.Add(row);
                else
                {
                    excluded.Add(row);
                    if(range[3]==1)headers.Add(row);
                }
            }
        }
        foreach(var source in expected)
            foreach(var row in source.Rows)
                if(row.Cells.Any(c=>!string.IsNullOrWhiteSpace(c))&&!seen.Contains((source.Index,row.Index)))
                    return Fail("unclassified_source_rows");
        if(transactions.Count==0)return Fail("no_transaction_rows");
        var width=transactions.Max(r=>r.Cells.Length);
        if(width<1)return Fail("no_transaction_columns");
        string[] Pad(TabularDocumentReader.Row row)=>Enumerable.Range(0,width).Select(i=>i<row.Cells.Length?row.Cells[i]:"").ToArray();
        var labels=Enumerable.Range(0,width).Select(i=>{
            var values=headers.Where(r=>i<r.Cells.Length).Select(r=>r.Cells[i].Trim())
                .Where(x=>x.Length is >0 and <=80&&!x.Any(char.IsControl)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return values.Length==1?values[0].ToLowerInvariant():"kolumn "+(i+1);
        }).ToArray();
        int[] Fields(params string[] labels)=>headers.SelectMany(r=>r.Cells.Select((v,i)=>(v,i)))
            .Where(x=>labels.Contains(x.v.Trim(),StringComparer.OrdinalIgnoreCase)).Select(x=>x.i).Distinct().ToArray();
        // Original-bound signature: a source plan is an audit record for this
        // exact file, NOT reusable shared bank-format knowledge.
        var signature=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            "bank-original-plan-v1|"+Convert.ToHexString(SHA256.HashData(original))+"|"+JsonSerializer.Serialize(ranges))));
        return new(new BankTable(signature,labels,transactions.Select(Pad).ToArray(),"ai-source-plan")
        {
            SourceRanges=ranges.Select(r=>r.ToArray()).ToArray(),
            ExcludedRows=excluded.Select(Pad).ToArray(),
            RequiredBalanceColumns=Fields("saldo","balance"),
            RequiredCurrencyColumns=Fields("valuta","currency")
        },null);
    }

    public static BankTableRead Select(byte[] original,string extension,string? signature,BankTableMapping? mapping)
    {
        if(mapping?.SourceRanges is null)
        {
            var table=BankDocumentReader.Select(original,extension,signature);
            return new(table,table is null?"legacy_table_unavailable":null);
        }
        var result=Build(original,extension,mapping.SourceRanges);
        return result.Table is not null&&result.Table.Signature!=signature
            ?new(null,"source_plan_changed"):result;
    }
}
