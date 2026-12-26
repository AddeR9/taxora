using System.Security.Cryptography;
using System.Text;

namespace Taxora.Api.Accounting;

// An observed service can have many reviewed examples. No account or VAT fields by design.
public sealed record ExpenseObservation(string? Description, string? Parent, string? Evidence, string State);
public sealed record LocalExpenseType(Guid Id, string Name, string? Parent, string Definition, int Version = 1);
public sealed record ExpenseExample(Guid Organization, Guid Source, LocalExpenseType Type, string Description,
    string? Space, float[]? Vector);
public sealed record TypeHit(Guid Source, LocalExpenseType Type, double Score, string Scope = "local");
public sealed record TypeDecision(string State, TypeHit[] Candidates);
public sealed record ExpenseFeedback(Guid Actor, string Role, DateTimeOffset At, LocalExpenseType? Type);
public sealed record ExpenseDiscovery(ExpenseObservation Observation, string Model, string? Space, float[]? Vector,
    TypeDecision Decision, ExpenseFeedback[] History, string Version = "discovery-v1")
{
    public LocalExpenseType? Current => History.LastOrDefault()?.Type;

    public static string? Clean(string? value, int limit = 90)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > limit || value.Any(char.IsControl)) return null;
        return string.Join(" ", value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Normalize();
    }

    // A literal source quote can span rendered lines (PDF/OCR). Treat CR/LF as
    // word boundaries before Clean; retain its raw length and other control-character checks.
    public static string? CleanEvidence(string? value) =>
        Clean(value?.Replace('\r',' ').Replace('\n',' '),180);

    // Description only: reduce digit/identifier leakage in exact matching and embeddings.
    // This is not anonymization and does not identify personal names. Evidence uses CleanEvidence instead.
    public static string? SafeText(string? value, int limit = 90)
    {
        if (Clean(value,limit) is not { } s) return null;
        var filtered = string.Join(" ", s.Split(' ',StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Any(char.IsDigit) && !word.Contains('@') &&
                !word.Contains("://",StringComparison.Ordinal) &&
                !word.Contains("www.",StringComparison.OrdinalIgnoreCase))
            .Select(word => word.TrimEnd('.',',',';',':'))
            .Where(word => word.Length > 0));
        return filtered.Count(char.IsLetter) >= 3 &&
            filtered.All(c => char.IsLetter(c) || " -/&()".Contains(c)) &&
            !filtered.Contains("//",StringComparison.Ordinal) ? filtered : null;
    }

    public static string? Label(string? value) =>
        Clean(value, 64) is { Length: >= 3 } s && s.Any(char.IsLetter) &&
        s.All(x => char.IsLetter(x) || " -/&()".Contains(x)) ? s : null;

    public ExpenseDiscovery? Correct(Guid org, Guid actor, string role, string? name, DateTimeOffset now)
    {
        if (org == Guid.Empty || actor == Guid.Empty || History.Length >= 40) return null;
        LocalExpenseType? type = null;
        if (name != null)
        {
            if (Label(name) is not string label || Observation.Description is not string description ||
                Observation.Evidence == null || Observation.State != "new_category") return null;
            // Same reviewed name, same tenant and schema version => stable category identity.
            var key = Encoding.UTF8.GetBytes($"v1/{org:N}/{label.ToUpperInvariant()}");
            type = new LocalExpenseType(new Guid(SHA256.HashData(key).AsSpan(0,16)), label, Observation.Parent, description);
        }
        return this with { History = [.. History, new ExpenseFeedback(actor, role, now, type)] };
    }

    public static TypeDecision Decide(Guid org, Guid document, ExpenseObservation observation,
        string? space, float[]? vector, IEnumerable<ExpenseExample> examples)
    {
        if (observation.State == "ambiguous") return new("ambiguous", []);
        if (observation.Description == null || observation.Evidence == null ||
            observation.State != "new_category") return new("insufficient_evidence", []);
        var hits = examples.Where(e => e.Organization == org && e.Source != document)
            .Select(e => new TypeHit(e.Source, e.Type,
                string.Equals(e.Description, observation.Description, StringComparison.OrdinalIgnoreCase)
                    ? 1 : space != null && e.Space == space ? Cosine(vector,e.Vector) : 0))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenBy(x => x.Source)
            .DistinctBy(x => x.Type.Id).Take(5).ToArray();
        // Provisional cutoffs, used only to display a suggestion. Never post from a score.
        if (hits.Length == 0 || hits[0].Score < .78) return new("new_category", hits);
        return new(hits.Length > 1 && hits[0].Score - hits[1].Score < .06 ? "ambiguous" : "matched", hits);
    }

    public static double Cosine(float[]? a, float[]? b)
    {
        if (a == null || b == null || a.Length != b.Length) return 0;
        double dot=0, left=0, right=0;
        for (int i=0; i<a.Length; i++)
        {
            dot+=a[i]*b[i]; left+=a[i]*a[i]; right+=b[i]*b[i];
        }
        var result = dot / Math.Sqrt(left*right);
        return double.IsFinite(result) ? Math.Clamp(result,-1,1) : 0;
    }
}
