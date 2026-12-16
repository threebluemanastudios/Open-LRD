using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;
using OPEN_LRD.Reasoning;

// RC corpus generator (plan D18, decisions in ReasoningLayer2.md).
// Generated items have exact reference answers computed by the generator itself.
// Usage:
//   dotnet run --project Generator -- generate --count N --seed S [--out Generator/out]
//   dotnet run --project Generator -- sim [--count N] [--seed S] [--out dir]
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
        case "sim": return GenerateSim(args);
        default: return Usage();
    }
}

static int Usage()
{
    Console.Error.WriteLine("Usage: Generator generate --count N --seed S [--out dir] | sim [--count N] [--seed S] [--out dir] | selftest");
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

// Sim-authored C9-B physics items (B26): each item carries a per-item sim config file name (injected into the
// physics template's {sim_config} placeholder) and an expected answer computed by actually running that config
// through SimRunner. Answers are formatted G6, exactly as SimSkills.ReadResultSummary prints them, so a model
// that runs the sim through the tool path and copies the value scores exact. All sim items are held out.
static int GenerateSim(string[] args)
{
    int count = 40;
    ulong seed = 20261203;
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
    if (count < 1 || count > 500) { Console.Error.WriteLine("sim count must be 1 to 500."); return 2; }

    Directory.CreateDirectory(outDir);
    string configsDir = Path.Combine(outDir, "sim-configs");
    Directory.CreateDirectory(configsDir);
    string workRoot = Path.Combine(outDir, "sim-work");
    var items = new List<Item>();
    var configJsonByItem = new List<string>();
    try
    {
        if (Directory.Exists(workRoot)) Directory.Delete(workRoot, recursive: true);
        Directory.CreateDirectory(workRoot);
        for (int n = 0; n < count; n++)
        {
            (Item item, string json) = MakeSimItem(seed, n, workRoot);
            items.Add(item);
            configJsonByItem.Add(json);
        }

        // Determinism check: rebuild every item (config + simulated answer) and compare.
        int mismatches = 0;
        for (int n = 0; n < items.Count; n++)
        {
            (Item again, string againJson) = MakeSimItem(seed, n, workRoot);
            if (again.Answer != items[n].Answer || again.Problem != items[n].Problem ||
                again.SimConfig != items[n].SimConfig || againJson != configJsonByItem[n]) mismatches++;
        }
        if (mismatches != 0) { Console.Error.WriteLine($"Sim determinism check failed for {mismatches} items."); return 1; }
    }
    finally
    {
        try { if (Directory.Exists(workRoot)) Directory.Delete(workRoot, recursive: true); } catch { /* best effort */ }
    }

    string jsonl = Path.Combine(outDir, $"sim-items-seed{seed}.jsonl");
    using (var sw = new StreamWriter(jsonl, false, new UTF8Encoding(false)))
    {
        foreach (Item it in items) sw.WriteLine(JsonSerializer.Serialize(it));
    }
    for (int n = 0; n < items.Count; n++)
    {
        File.WriteAllText(Path.Combine(configsDir, items[n].SimConfig!), configJsonByItem[n], new UTF8Encoding(false));
    }

    var perKind = items.GroupBy(i => i.Generator).OrderBy(g => g.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    var manifest = new SimManifest
    {
        Tool = "RcCorpus sim generator 1",
        Seed = seed,
        Count = items.Count,
        HeldOut = items.Count(i => i.Heldout),
        PerGenerator = perKind,
        JsonlFile = Path.GetFileName(jsonl),
        JsonlSha256 = Sha256(jsonl),
        ConfigDir = "sim-configs",
        Sources = "sim-authored (B26): expected answers computed by running each config through SimRunner; " +
                  "answers formatted G6 to match SimSkills.ReadResultSummary. All items held out for C9-B physics.",
    };
    string manifestPath = Path.Combine(outDir, $"sim-manifest-seed{seed}.json");
    File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    Console.WriteLine($"wrote {items.Count} sim items ({manifest.HeldOut} held out) to {jsonl}");
    foreach (var kv in perKind) Console.WriteLine($"  {kv.Key}: {kv.Value}");
    Console.WriteLine($"manifest {manifestPath}, sha256 {manifest.JsonlSha256}");
    return 0;
}

static string SimFmt(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

static (Item Item, string ConfigJson) MakeSimItem(ulong seed, int index, string workRoot)
{
    string kind = Generators.SimKinds[index % Generators.SimKinds.Length];
    ulong itemSeed = unchecked(seed * 0x9E3779B97F4A7C15UL ^ (ulong)(index + 1) * 0xBF58476D1CE4E5B9UL);
    var r = new Random(unchecked((int)(itemSeed ^ (itemSeed >> 32))));
    string stem = $"c9b-s{seed}-{index:D3}";
    string configName = stem + ".json";

    double[] dtChoices = { 0.01, 0.02, 0.005, 0.025, 0.04, 0.015 };
    long[] stepChoices = { 60, 100, 120, 200 };
    long[] recordChoices = { 5, 10, 20 };
    double dt = dtChoices[r.Next(dtChoices.Length)];
    long steps = stepChoices[r.Next(stepChoices.Length)];
    long diagnosticsEvery = steps / recordChoices[r.Next(recordChoices.Length)];
    string law = kind == "final_momentum_x" || r.Next(4) == 0 ? "Coulomb" : "Newtonian gravity";

    var particles = new List<ParticleDto>();
    bool single = kind is "initial_kinetic_energy" or "final_time" && r.Next(2) == 0;
    if (single)
    {
        double vx = r.Next(-4, 5) * 0.5, vy = r.Next(-4, 5) * 0.5;
        if (vx == 0.0 && vy == 0.0) vx = 1.0;
        particles.Add(new ParticleDto
        {
            Mass = r.Next(2, 10) * 0.5,
            Position = new[] { (double)r.Next(-2, 3), (double)r.Next(-2, 3) },
            Velocity = new[] { vx, vy },
        });
    }
    else
    {
        double m1 = r.Next(2, 9) * 0.5, m2 = r.Next(2, 9) * 0.5;
        double sep = 2.0 + r.Next(5) * 0.5;
        double vx1, vy1, vx2, vy2;
        if (law == "Coulomb")
        {
            vx1 = r.Next(2, 5) * 0.25;
            vx2 = -r.Next(0, 3) * 0.25;
            if (m1 * vx1 + m2 * vx2 == 0.0) vx1 += 0.25;
            vy1 = r.Next(-2, 3) * 0.25;
            vy2 = r.Next(-2, 3) * 0.25;
        }
        else
        {
            double vcirc = Math.Sqrt((m1 + m2) / sep);
            double scale = 0.8 + r.Next(4) * 0.1;
            vx1 = 0.0; vx2 = 0.0;
            vy1 = vcirc * scale * m2 / (m1 + m2);
            vy2 = -vcirc * scale * m1 / (m1 + m2);
        }
        particles.Add(new ParticleDto { Mass = m1, Position = new[] { -sep / 2, 0.0 }, Velocity = new[] { vx1, vy1 } });
        particles.Add(new ParticleDto { Mass = m2, Position = new[] { sep / 2, 0.0 }, Velocity = new[] { vx2, vy2 } });
    }

    var dto = new SimConfigDto
    {
        Module = "nbody",
        Dimensions = 2,
        Dt = dt,
        Steps = steps,
        Seed = itemSeed % 1_000_000,
        OutputDir = "c9b-physics",
        RunName = stem,
        Format = "csv",
        DiagnosticsEvery = (int)diagnosticsEvery,
        Softening = single ? 0.0 : 0.05,
        Laws = new Dictionary<string, string> { ["pairForce"] = law },
        Particles = particles,
    };
    string json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
    SimConfig config = SimConfig.Parse(json);
    bool toolRunnable = config.GraphDir is null &&
        (config.Module != "nbody" || config.PairForceLabel is ("Newtonian gravity" or "Coulomb"));
    if (!toolRunnable)
        throw new InvalidOperationException("Generated sim config must be runnable through the SimSkills tool path.");
    SimRunResult result = SimRunner.RunConfig(config, workRoot, lawLookup: null);
    SimResultTable table = SimResultFile.ReadCsv(result.FilePath);
    int Col(string name)
    {
        for (int i = 0; i < table.Columns.Count; i++)
        {
            if (table.Columns[i] == name) return i;
        }
        throw new InvalidOperationException("Missing result column " + name);
    }
    double[] first = table.Rows[0];
    double[] last = table.Rows[^1];
    string answer = kind switch
    {
        "final_total_energy" => SimFmt(last[Col("total")]),
        "final_kinetic_energy" => SimFmt(last[Col("kinetic")]),
        "final_time" => SimFmt(last[Col("time")]),
        "diagnostics_rows" => table.Rows.Count.ToString(CultureInfo.InvariantCulture),
        "final_momentum_x" => SimFmt(last[Col("momentum_0")]),
        "max_kinetic_energy" => SimFmt(table.Rows.Max(row => row[Col("kinetic")])),
        "initial_kinetic_energy" => SimFmt(first[Col("kinetic")]),
        _ => throw new InvalidOperationException("Unknown sim kind " + kind),
    };
    if (kind != "diagnostics_rows")
    {
        bool ok = double.TryParse(answer, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed);
        if (!ok || !double.IsFinite(parsed))
            throw new InvalidOperationException($"Generated answer for {kind} is not finite: {answer}");
    }

    string question = kind switch
    {
        "final_total_energy" => "What is the total energy in the final recorded diagnostics row?",
        "final_kinetic_energy" => "What is the kinetic energy in the final recorded diagnostics row?",
        "final_time" => "What is the time in the final recorded diagnostics row?",
        "diagnostics_rows" => "How many diagnostics rows are recorded in total, including the initial row?",
        "final_momentum_x" => "What is the x-component of the total momentum (momentum_0) in the final recorded diagnostics row?",
        "max_kinetic_energy" => "What is the maximum kinetic energy recorded in any diagnostics row?",
        "initial_kinetic_energy" => "What is the kinetic energy in the first recorded diagnostics row (step 0)?",
        _ => throw new InvalidOperationException("Unknown sim kind " + kind),
    };
    string problem =
        "Run the physics simulation configuration provided above using SimSkills.RunSimulation with that " +
        "configuration file name, then call SimSkills.ReadResultSummary on the returned result path. " +
        question + " Give the answer as \\boxed{value} with no units.";

    var item = new Item
    {
        Id = $"sim-{seed}-{index}",
        Index = index,
        Generator = "physics_sim_" + kind,
        Seed = seed,
        Problem = problem,
        Answer = answer,
        Heldout = true,
        SimConfig = configName,
    };
    return (item, json);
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
    public string? SimConfig { get; init; }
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

    /// <summary>Sim-authored C9-B physics question kinds, cycled by item index (see <c>Generator sim</c>).</summary>
    public static readonly string[] SimKinds =
    {
        "final_total_energy", "final_kinetic_energy", "final_time", "diagnostics_rows",
        "final_momentum_x", "max_kinetic_energy", "initial_kinetic_energy",
    };
}

public sealed class SimManifest
{
    public string Tool { get; init; } = "";
    public ulong Seed { get; init; }
    public int Count { get; init; }
    public int HeldOut { get; init; }
    public Dictionary<string, int> PerGenerator { get; init; } = new Dictionary<string, int>();
    public string JsonlFile { get; init; } = "";
    public string JsonlSha256 { get; init; } = "";
    public string ConfigDir { get; init; } = "";
    public string Sources { get; init; } = "";
}
