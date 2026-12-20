using System.Text.Json;
using Taxora.Api.Accounting;

// Offline only. Labels belong to the scorer, never the description or query.
internal static class ExpenseBenchmark
{
    internal sealed record Sample(Guid Id, string Issuer, string Template, string DedupeGroup,
        Guid Type, string Description, float[] Vector);
    internal sealed record Snapshot(string Space, Sample[] Memory, Sample[] Probes);
    private sealed record Result(string Issuer, bool Recall, bool Top, bool Correct, bool Duplicate,
        bool Wrong, bool Ambiguous, bool MissedNovel, bool FalseNovelMatch);
    private sealed record Metric(int N, int Hits, double Rate, double? Low95, double? High95);
    private static Metric Estimate(Result[] rows,Func<Result,bool> measure)
    {
        var groups=rows.GroupBy(x=>x.Issuer).Select(g=>(Count:g.Count(),Hits:g.Count(measure))).ToArray();
        int hits=rows.Count(measure);
        double rate=(double)hits/rows.Length;
        if(groups.Length<10)return new(rows.Length,hits,rate,null,null);
        var random=new Random(731);
        var rates=new double[2000];
        for(int i=0;i<rates.Length;i++)
        {
            int n=0,k=0;
            for(int j=0;j<groups.Length;j++)
            {
                var group=groups[random.Next(groups.Length)];
                n+=group.Count;k+=group.Hits;
            }
            rates[i]=(double)k/n;
        }
        Array.Sort(rates);
        return new(rows.Length,hits,rate,rates[49],rates[1949]);
    }

    private static void Validate(Snapshot data)
    {
        var all=data.Memory.Concat(data.Probes).ToArray();
        if(data.Memory.Length<2 || data.Probes.Length==0 || string.IsNullOrWhiteSpace(data.Space) ||
           all.Select(x=>x.Id).Distinct().Count()!=all.Length ||
           data.Memory.Select(x=>x.Type).Distinct().Count()!=data.Memory.Length ||
           all.Any(x=>x.Id==Guid.Empty || x.Type==Guid.Empty || string.IsNullOrWhiteSpace(x.Description) ||
               new[]{x.Issuer,x.Template,x.DedupeGroup}.Any(string.IsNullOrWhiteSpace) ||
               x.Vector.Length==0 || x.Vector.Length!=all[0].Vector.Length ||
               x.Vector.Any(v=>!float.IsFinite(v)) || x.Vector.All(v=>v==0)) ||
           data.Probes.Any(p=>!data.Memory.Any(m=>m.Type==p.Type)))
            throw new InvalidDataException("Require one example per type, unique source IDs and consistent vectors.");
        foreach(Func<Sample,string> field in new Func<Sample,string>[] {x=>x.Issuer,x=>x.Template,x=>x.DedupeGroup})
            if(data.Memory.Select(field).Select(x=>x.Trim()).Intersect(data.Probes.Select(field).Select(x=>x.Trim()),
                StringComparer.OrdinalIgnoreCase).Any()) throw new InvalidDataException("Leakage between memory and probes.");
    }

    private static Result[] Evaluate(Snapshot data,bool semantic)
    {
        Validate(data);
        var org=Guid.Parse("77bdb4c4-e669-49a4-9771-85db6bd91115");
        var frozen=data.Memory.Select(m=>new ExpenseExample(org,m.Id,new(m.Type,"","",""),m.Description,
            data.Space,m.Vector)).ToArray();
        return data.Probes.Select(p=>{
            TypeDecision Query(IEnumerable<ExpenseExample> memory) => ExpenseDiscovery.Decide(org,p.Id,
                new ExpenseObservation(p.Description,null,"fixture","new_category"),
                semantic?data.Space:null,semantic?p.Vector:null,memory);
            // Paired experiment: same query before and after the first reviewed example.
            var before=Query(frozen.Where(x=>x.Type.Id!=p.Type));
            var after=Query(frozen);
            bool top=after.Candidates.FirstOrDefault()?.Type.Id==p.Type;
            return new Result(p.Issuer,after.Candidates.Any(x=>x.Type.Id==p.Type),top,
                top && after.State=="matched",after.State=="new_category",!top && after.State=="matched",
                after.State=="ambiguous",before.State!="new_category",before.State=="matched");
        }).ToArray();
    }

    private static object Report(Result[] rows)=>new {
        recallAt5=Estimate(rows,r=>r.Recall),top1=Estimate(rows,r=>r.Top),
        correctSuggestion=Estimate(rows,r=>r.Correct),duplicateProposal=Estimate(rows,r=>r.Duplicate),
        wrongSuggestion=Estimate(rows,r=>r.Wrong),ambiguous=Estimate(rows,r=>r.Ambiguous),
        missedNovel=Estimate(rows,r=>r.MissedNovel),falseMatchOnNovel=Estimate(rows,r=>r.FalseNovelMatch)
    };

    internal static void Run(Snapshot data,bool synthetic)
    {
        var exact=Evaluate(data,false);
        var vectors=Evaluate(data,true);
        Console.WriteLine(JsonSerializer.Serialize(new {synthetic,data.Space,issuers=data.Probes.Select(x=>x.Issuer).Distinct().Count(),
            exact=Report(exact),semantic=Report(vectors),
            gains=exact.Zip(vectors).Count(x=>!x.First.Correct && x.Second.Correct),
            regressions=exact.Zip(vectors).Count(x=>x.First.Correct && !x.Second.Correct)}));
        if(synthetic && (exact.Count(x=>x.Correct)!=1 || vectors.Count(x=>x.Correct)!=2 ||
            vectors.Count(x=>x.Ambiguous)!=1 || vectors.Count(x=>x.Wrong)!=1 ||
            vectors.Count(x=>x.FalseNovelMatch)!=2 || vectors.Count(x=>x.Duplicate)!=1))
            throw new Exception("Synthetic benchmark regression");
    }

    internal static void FileRun(string path) => Run(JsonSerializer.Deserialize<Snapshot>(
        File.ReadAllText(path),new JsonSerializerOptions(JsonSerializerDefaults.Web))!,false);

    internal static void Check()
    {
        Guid Id(int n)=>Guid.Parse($"00000000-0000-0000-0000-{n:D12}");
        Sample Row(int i,int type,string description,params float[] vector) =>
            new(Id(i),"issuer"+i,"layout"+i,"group"+i,Id(type),description,vector);
        var data=new Snapshot("synthetic-v1",
            [Row(1,11,"Kontroll",1,0,0),Row(2,12,"Rengöring",0,1,0)],
            [Row(3,11,"Kontroll",1,0,0),Row(4,12,"Tvätt",0,1,0),
             Row(5,11,"Service",1,1,0),Row(6,11,"Översyn",0,1,0),Row(7,12,"Sanering",0,0,1)]);
        // Ambiguity needs two scores above threshold, so use correlated categories.
        data.Memory[1].Vector[0]=.5f;
        data.Probes[2].Vector[1]=.62f;
        Run(data,true);
        foreach(var leaked in new[]{data.Probes[0] with {Issuer="issuer1"},data.Probes[0] with {Template="layout2"},
            data.Probes[0] with {DedupeGroup="group1"},data.Probes[0] with {Id=Id(1)}})
        {
            try { Validate(data with {Probes=[leaked]}); }
            catch(InvalidDataException) {continue;}
            throw new Exception("Leaked evaluation input accepted");
        }
    }
}
