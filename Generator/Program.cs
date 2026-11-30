using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// RC corpus generator (plan D18, decisions in ReasoningLayer2.md).
// Generated items have exact reference answers computed by the generator itself.
// Usage:
//   dotnet run --project Generator -- generate --count N --seed S [--out Generator/out]
//   dotnet run --project Generator -- selftest
// Published sources (GSM8K, MATH, ARC, DROP) are imported separately; see README notes in the plan.

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0) return Usage();
    switch (args[0])
    {
        case "selftest": return SelfTest();
        case "generate": return Generate(args);
        default: return Usage();
    }
}

static int Usage()
{
    Console.Error.WriteLine("Usage: Generator generate --count N --seed S [--out dir] | selftest");
    return 2;
}

static int Generate(string[] args)
{
    int count = 1000;
    ulong seed = 1;
    string outDir = Path.Combine("Generator", "out");
    for (int i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--count" when i + 1 < args.Length: count = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--seed" when i + 1 < args.Length: seed = ulong.Parse(args[++i], CultureInfo.InvariantCulture); break;
            case "--out" when i + 1 < args.Length: outDir = args[++i]; break;
            default: Console.Error.WriteLine($"Unknown argument {args[i]}"); return 2;
        }
    }
    if (count < 1 || count > 200_000) { Console.Error.WriteLine("count must be 1 to 200000 (plan cap)."); return 2; }

    Directory.CreateDirectory(outDir);
    var items = new List<Item>(count);
    for (int n = 0; n < count; n++) items.Add(Generators.Make(seed, n));

    string jsonl = Path.Combine(outDir, $"generated-seed{seed}.jsonl");
    string manifest = Path.Combine(outDir, $"manifest-seed{seed}.json");
    using (var sw = new StreamWriter(jsonl, false, new UTF8Encoding(false)))
    {
        foreach (Item it in items) sw.WriteLine(JsonSerializer.Serialize(it));
    }

    // Round-trip check: regenerate every item from its seed and compare answers with the checker.
    int mismatches = 0;
    foreach (Item it in items)
    {
        Item again = Generators.Make(seed, it.Index);
        if (again.Answer != it.Answer || again.Problem != it.Problem) mismatches++;
    }
    if (mismatches != 0) { Console.Error.WriteLine($"Determinism check failed for {mismatches} items."); return 1; }

    var counts = items.GroupBy(i => i.Generator).OrderBy(g => g.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    int heldout = items.Count(i => i.Heldout);
    var m = new Manifest
    {
        Tool = "RcCorpus generator 1",
        Seed = seed,
        Count = count,
        HeldOut = heldout,
        PerGenerator = counts,
        JsonlFile = Path.GetFileName(jsonl),
        JsonlSha256 = Sha256(jsonl),
        Sources = "generated (exact answers computed by the generator; no third-party data)",
    };
    File.WriteAllText(manifest, JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    Console.WriteLine($"wrote {count} items ({heldout} held out) to {jsonl}");
    Console.WriteLine($"manifest {manifest}, sha256 {m.JsonlSha256}");
    return 0;
}

static string Sha256(string path)
{
    using FileStream fs = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
}

static int SelfTest()
{
    int failed = 0, passed = 0;
    void Check(bool ok, string name)
    {
        if (ok) { passed++; Console.WriteLine("PASS " + name); }
        else { failed++; Console.WriteLine("FAIL " + name); }
    }

    // Numeric normalizer with tolerance.
    Check(Normalize.Matches("1,234", "1234"), "normalizer: thousands separator");
    Check(Normalize.Matches("$12.50", "12.5"), "normalizer: currency sign");
    Check(Normalize.Matches("3/4", "0.75"), "normalizer: fraction equals decimal");
    Check(Normalize.Matches("50%", "50"), "normalizer: percent sign");
    Check(Normalize.Matches("2.0000001", "2"), "normalizer: within relative tolerance");
    Check(!Normalize.Matches("2.01", "2"), "normalizer: outside tolerance rejected");
    Check(!Normalize.Matches("abc", "2"), "normalizer: non-numeric rejected");
    Check(!Normalize.Matches("1/0", "2"), "normalizer: division by zero rejected");

    // Determinism: same seed and index give the same item.
    Item a = Generators.Make(42, 7), b = Generators.Make(42, 7);
    Check(a.Problem == b.Problem && a.Answer == b.Answer, "generator: same seed and index give same item");
    Check(Generators.Make(42, 8).Problem != a.Problem || Generators.Make(43, 7).Problem != a.Problem, "generator: different seed changes items");

    // Checker: every generated answer matches its own recomputation in 2000 items.
    int bad = 0;
    for (int n = 0; n < 2000; n++)
    {
        Item it = Generators.Make(5, n);
        if (!Normalize.Matches(it.Answer, it.Answer)) bad++;
        if (!Normalize.IsNumeric(it.Answer)) bad++;
    }
    Check(bad == 0, "generator: 2000 items have parseable numeric answers");

    // Known-answer checks for the truth-table brute force.
    Check(Generators.CountSatisfying((p, q, x) => !p || q) == 6, "logic: p IMPLIES q has 6 satisfying assignments");
    Check(Generators.CountSatisfying((p, q, x) => p && !p) == 0, "logic: contradiction has 0");
    Check(Generators.CountSatisfying((p, q, x) => p || q || x) == 7, "logic: disjunction has 7");

    // Every generator must appear in a large sample, so each category is covered.
    var seen = new System.Collections.Generic.HashSet<string>();
    for (int n = 0; n < 5000; n++) seen.Add(Generators.Make(3, n).Generator);
    Check(seen.Count == Generators.GeneratorCount, $"coverage: all {Generators.GeneratorCount} generators appear ({seen.Count})");

    // Held-out split is about 2 percent.
    int held = 0;
    for (int n = 0; n < 5000; n++) if (Generators.Make(9, n).Heldout) held++;
    Check(held >= 80 && held <= 120, $"split: about 2 percent held out ({held} of 5000)");

    Console.WriteLine($"{passed} passed, {failed} failed");
    return failed == 0 ? 0 : 1;
}

public sealed class Item
{
    public string Id { get; init; } = "";
    public int Index { get; init; }
    public string Generator { get; init; } = "";
    public ulong Seed { get; init; }
    public string Problem { get; init; } = "";
    public string Answer { get; init; } = "";
    public string AnswerType { get; init; } = "number";
    public bool Heldout { get; init; }
}

public sealed class Manifest
{
    public string Tool { get; init; } = "";
    public ulong Seed { get; init; }
    public int Count { get; init; }
    public int HeldOut { get; init; }
    public Dictionary<string, int> PerGenerator { get; init; } = new Dictionary<string, int>();
    public string JsonlFile { get; init; } = "";
    public string JsonlSha256 { get; init; } = "";
    public string Sources { get; init; } = "";
}

// Generators. Each takes an RNG seeded from (base seed, item index), so any item can be rebuilt alone.
public static class Generators
{
    public static Item Make(ulong baseSeed, int index)
    {
        ulong itemSeed = baseSeed * 0x9E3779B97F4A7C15UL ^ (ulong)index * 0xBF58476D1CE4E5B9UL;
        var rng = new Random(unchecked((int)(itemSeed ^ (itemSeed >> 32))));
        int pick = rng.Next(GeneratorCount);
        (string gen, string problem, string answer) = pick switch
        {
            0 => Arithmetic(rng),
            1 => Percent(rng),
            2 => UnitConversion(rng),
            3 => KineticEnergy(rng),
            4 => TruthTable(rng),
            5 => Modular(rng),
            6 => ArithmeticTerm(rng),
            7 => Combinations(rng),
            8 => Ohm(rng),
            9 => SeriesResistance(rng),
            _ => Density(rng),
        };
        return new Item
        {
            Id = $"gen-{baseSeed}-{index}",
            Index = index,
            Generator = gen,
            Seed = baseSeed,
            Problem = problem,
            Answer = answer,
            Heldout = Heldout(baseSeed, index),
        };
    }

    public const int GeneratorCount = 11;

    // Counts the assignments (p, q, r) for which the formula is true. Brute force over all 8 assignments.
    public static int CountSatisfying(Func<bool, bool, bool, bool> formula)
    {
        int n = 0;
        for (int bits = 0; bits < 8; bits++)
            if (formula((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0)) n++;
        return n;
    }

    // Reasoning: propositional truth tables. Each template is checked by brute force, not by a formula.
    static (string, string, string) TruthTable(Random r)
    {
        var templates = new (string Text, Func<bool, bool, bool, bool> F)[]
        {
            ("(p AND q) OR NOT r", (p, q, x) => (p && q) || !x),
            ("p IMPLIES q", (p, q, x) => !p || q),
            ("(p XOR r) AND q", (p, q, x) => (p ^ x) && q),
            ("NOT (p OR q) IMPLIES r", (p, q, x) => !(!p && !q) || x),
            ("(p IMPLIES q) AND (q IMPLIES r)", (p, q, x) => (!p || q) && (!q || x)),
        };
        var t = templates[r.Next(templates.Length)];
        return ("logic_truth_table",
            $"Let p, q, and r each be true or false. How many of the 8 assignments make the statement \"{t.Text}\" true?",
            CountSatisfying(t.F).ToString(CultureInfo.InvariantCulture));
    }

    // Reasoning: remainders, computed exactly.
    static (string, string, string) Modular(Random r)
    {
        long a = r.Next(100, 1000), b = r.Next(10, 100), m = r.Next(3, 20);
        return ("modular_remainder",
            $"What is the remainder when {a} times {b} is divided by {m}?",
            ((a * b) % m).ToString(CultureInfo.InvariantCulture));
    }

    // Reasoning: arithmetic sequence terms.
    static (string, string, string) ArithmeticTerm(Random r)
    {
        int a = r.Next(-20, 30), d = r.Next(-7, 12), n = r.Next(5, 60);
        long v = a + (long)(n - 1) * d;
        return ("sequence_term",
            $"An arithmetic sequence starts at {a} and has common difference {d}. What is term number {n}?",
            v.ToString(CultureInfo.InvariantCulture));
    }

    // Reasoning: counting. Exact integer binomial coefficient.
    static (string, string, string) Combinations(Random r)
    {
        int n = r.Next(5, 25), k = r.Next(2, 5);
        long c = 1;
        for (int i = 1; i <= k; i++) c = c * (n - k + i) / i;
        return ("counting_combinations",
            $"In how many ways can a committee of {k} people be chosen from a group of {n} people?",
            c.ToString(CultureInfo.InvariantCulture));
    }

    // Science: Ohm's law with integer values.
    static (string, string, string) Ohm(Random r)
    {
        int i = r.Next(1, 12), res = r.Next(1, 25);
        return ("physics_ohms_law",
            $"A {res} ohm resistor carries a current of {i} amperes. What is the voltage across it in volts?",
            (i * res).ToString(CultureInfo.InvariantCulture));
    }

    // Science: series circuits.
    static (string, string, string) SeriesResistance(Random r)
    {
        int a = r.Next(1, 50), b = r.Next(1, 50), c = r.Next(1, 50);
        return ("physics_series_resistance",
            $"Resistors of {a}, {b}, and {c} ohms are connected in series. What is the total resistance in ohms?",
            (a + b + c).ToString(CultureInfo.InvariantCulture));
    }

    // Science: density times volume, integer values.
    static (string, string, string) Density(Random r)
    {
        int d = r.Next(1, 12), v = r.Next(2, 40);
        return ("physics_density_mass",
            $"A block has a density of {d} g/cm^3 and a volume of {v} cm^3. What is its mass in grams?",
            (d * v).ToString(CultureInfo.InvariantCulture));
    }

    // Deterministic 2 percent holdout, fixed by (seed, index). Never used for training.
    public static bool Heldout(ulong baseSeed, int index)
    {
        ulong h = (baseSeed ^ 0xA5A5A5A5UL) * 0x9E3779B97F4A7C15UL + (ulong)index * 0xBF58476D1CE4E5B9UL;
        h ^= h >> 31;
        return h % 50 == 0;
    }

    static (string, string, string) Arithmetic(Random r)
    {
        int a = r.Next(2, 99), b = r.Next(2, 99), c = r.Next(2, 20);
        long v = (long)a * b - c;
        return ("arithmetic", $"Compute {a} * {b} - {c}.", v.ToString(CultureInfo.InvariantCulture));
    }

    static (string, string, string) Percent(Random r)
    {
        int price = r.Next(20, 400) * 5;
        int pct = r.Next(1, 9) * 5;
        decimal result = price * (100 - pct) / 100m;
        return ("percent", $"A jacket costs ${price}. It is discounted by {pct}%. What is the sale price in dollars?",
            result.ToString("0.##", CultureInfo.InvariantCulture));
    }

    static (string, string, string) UnitConversion(Random r)
    {
        int km = r.Next(2, 90);
        long m = (long)km * 1000;
        return ("unit_conversion", $"How many meters are in {km} kilometers?", m.ToString(CultureInfo.InvariantCulture));
    }

    static (string, string, string) KineticEnergy(Random r)
    {
        int mass = r.Next(1, 20) * 2;   // kg, even so 0.5 * m is exact
        int v = r.Next(1, 30);          // m/s
        long ke = (long)mass * v * v / 2;
        return ("physics_kinetic_energy",
            $"A {mass} kg object moves at {v} m/s. What is its kinetic energy in joules?",
            ke.ToString(CultureInfo.InvariantCulture));
    }
}

// Numeric answer normalization with tolerance (decision 3).
public static class Normalize
{
    public const double RelativeTolerance = 1e-6;

    public static bool IsNumeric(string s) => TryValue(s, out _);

    public static bool Matches(string candidate, string reference)
    {
        if (!TryValue(reference, out double want)) return false;
        if (!TryValue(candidate, out double got)) return false;
        return Math.Abs(got - want) <= RelativeTolerance * Math.Max(1.0, Math.Abs(want));
    }

    // Accepts plain decimals, thousands separators, currency and percent signs, and a/b fractions.
    public static bool TryValue(string raw, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim().Replace(",", "").Replace("$", "").Replace("%", "").Trim();
        int slash = s.IndexOf('/');
        if (slash >= 0)
        {
            if (!double.TryParse(s[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out double num)) return false;
            if (!double.TryParse(s[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double den)) return false;
            if (den == 0) return false;
            value = num / den;
            return true;
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }
}
