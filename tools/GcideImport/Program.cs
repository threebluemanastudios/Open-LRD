using System.Globalization;
using System.Text.Json;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

if (args.Length > 0 && args[0] == "--import-a12-vocab")
{
    return ImportA12Vocabulary(args);
}

if (args.Length > 0 && args[0] == "--cross-link-gcide")
{
    return CrossLinkGcide(args);
}

if (args.Length > 0 && args[0] == "--full-import")
{
    return FullImport(args);
}

if (args.Length > 0 && args[0] == "--verify-full-store")
{
    return VerifyFullStore(args);
}

if (args.Length > 0 && args[0] == "--backfill-gcide-clusters")
{
    return BackfillGcideClusters(args);
}

if (args.Length > 0 && args[0] == "--verify-a12-only")
{
    if (args.Length != 5 || args[1] != "--a12" || args[3] != "--expected-a12-sha256")
    {
        Console.Error.WriteLine("Usage: GcideImport --verify-a12-only --a12 <file.a12> --expected-a12-sha256 <payload-sha256>");
        return 2;
    }
    try
    {
        (_, _, WeightSource source, _, string actualPayloadSha256) =
            WeightFile.ReadHeaderAndVocab(args[2], args[4]);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "read-only-payload-check",
            file = source.File,
            expectedPayloadSha256 = args[4].ToLowerInvariant(),
            actualPayloadSha256,
            payloadHashMatches = string.Equals(actualPayloadSha256, args[4], StringComparison.OrdinalIgnoreCase),
            embeddedTrailerChecksumValidated = true,
            note = "WeightFile hashes all serialized A12 bytes except its trailing 32-byte checksum; Get-FileHash over the container includes that trailer."
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"A12 payload verification failed: {exception.Message}");
        return 1;
    }
}

if (args.Length == 0 || args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
{
    PrintUsage();
    return args.Length == 0 ? 2 : 0;
}

var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
for (int index = 0; index < args.Length; index++)
{
    string argument = args[index];
    if (argument == "--resume")
    {
        flags.Add(argument);
        continue;
    }
    if (!argument.StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine($"Invalid or incomplete argument: {argument}");
        PrintUsage();
        return 2;
    }
    if (!values.TryAdd(argument, args[++index]))
    {
        Console.Error.WriteLine($"Duplicate argument: {argument}");
        return 2;
    }
}

if (!values.TryGetValue("--corpus", out string? corpusDirectory) ||
    !values.TryGetValue("--a12", out string? a12Path) ||
    !values.TryGetValue("--work", out string? workDirectory))
{
    Console.Error.WriteLine("--corpus, --a12, and --work are required.");
    PrintUsage();
    return 2;
}

try
{
    var options = new GcideImportOptions
    {
        CorpusDirectory = corpusDirectory,
        A12FilePath = a12Path,
        WorkingDirectory = workDirectory,
        SampleHeadwordCount = ParseInt(values, "--sample-count", 10_000),
        SampleSeed = ParseInt(values, "--seed", 42),
        BatchSize = ParseInt(values, "--batch-size", 1_000),
        ExpectedA12Sha256 = values.GetValueOrDefault("--expected-a12-sha256"),
        Resume = flags.Contains("--resume")
    };

    GcideImportRunResult result = GcideImportFacade.RunMemoryGateSample(options);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        mode = "bounded-memory-gate-sample-only",
        artifactLabel = options.ExpectedA12Sha256 is null ? "candidate-unverified" : "candidate-hash-checked-not-pinned",
        result.CorpusSha256,
        result.A12Sha256,
        result.A12ProvenanceVerified,
        result.CorpusHeadwordCount,
        result.SampleHeadwordCount,
        result.SampleSeed,
        result.SampleHeadwordListSha256,
        result.LegacyEntityFallbackCount,
        result.LegacyEntityFallbackNames,
        result.A12PeakWorkingSetBytes,
        result.CombinedPeakWorkingSetBytes,
        result.GcideIncrementalPeakBytes,
        result.BatchPeakWorkingSetBytes,
        result.BeforePresentationWorkingSetBytes,
        result.AfterPresentationWorkingSetBytes,
        result.DataIncrementalPeakBytes,
        result.PresentationIncrementalBytes,
        result.WorkingSetSampleIntervalMilliseconds,
        result.ProjectedFullCorpusPeakBytes,
        result.ProjectionWithinMemoryLimit,
        result.CombinedStoreBytes,
        result.ManifestPath
    }, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"GCIDE memory-gate sample failed: {exception.Message}");
    return 1;
}

static int ParseInt(IReadOnlyDictionary<string, string> values, string name, int defaultValue)
{
    if (!values.TryGetValue(name, out string? value)) return defaultValue;
    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
    throw new ArgumentException($"{name} must be an integer.");
}

static int VerifyFullStore(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int index = 1; index < args.Length; index++)
    {
        if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Invalid or incomplete argument: {args[index]}");
            return 2;
        }
        values[args[index]] = args[++index];
    }
    if (!values.TryGetValue("--store", out string? store) || !values.TryGetValue("--work", out string? work))
    {
        Console.Error.WriteLine("--store and --work are required.");
        return 2;
    }
    try
    {
        GcideFullImportResult result = GcideFullImportFacade.VerifyStore(new GcideFullImportOptions
        {
            StoreDirectory = store,
            WorkingDirectory = work,
        });
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "verify-full-gcide-store",
            result.UniqueWordCount,
            result.UniqueSentenceCount,
            result.UniqueSymbolCount,
            result.VerifiedDefinitionCount,
            result.StoreReopened,
            result.VerificationPassed,
            result.StoreBytes,
            result.PeakWorkingSetBytes,
            result.TotalMilliseconds,
        }, new JsonSerializerOptions { WriteIndented = true }));
        return result.VerificationPassed ? 0 : 1;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Full GCIDE store verification failed: {exception.Message}");
        return 1;
    }
}

static int BackfillGcideClusters(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int index = 1; index < args.Length; index++)
    {
        if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Invalid or incomplete argument: {args[index]}");
            return 2;
        }
        values[args[index]] = args[++index];
    }
    if (!values.TryGetValue("--store", out string? store) || !values.TryGetValue("--work", out string? work))
    {
        Console.Error.WriteLine("--store and --work are required.");
        return 2;
    }
    try
    {
        GcideClusterBackfillResult result = GcideFullImportFacade.BackfillClusterKeys(store, work);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "backfill-gcide-clusters",
            result.SenseId,
            result.WordCount,
            result.SentenceCount,
            result.UpdatedNodeCount,
            result.WordClusterCount,
            result.SentenceClusterCount,
            result.StoreBytes,
            result.TotalMilliseconds,
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"GCIDE cluster-key backfill failed: {exception.Message}");
        return 1;
    }
}

static int FullImport(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    bool resume = false;
    bool noCrossLink = false;
    for (int index = 1; index < args.Length; index++)
    {
        if (args[index] == "--resume")
        {
            resume = true;
            continue;
        }
        if (args[index] == "--no-cross-link")
        {
            noCrossLink = true;
            continue;
        }
        if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Invalid or incomplete argument: {args[index]}");
            PrintFullImportUsage();
            return 2;
        }
        values[args[index]] = args[++index];
    }
    if (!values.TryGetValue("--corpus", out string? corpus) ||
        !values.TryGetValue("--a12", out string? a12) ||
        !values.TryGetValue("--store", out string? store) ||
        !values.TryGetValue("--work", out string? work))
    {
        Console.Error.WriteLine("--corpus, --a12, --store, and --work are required.");
        PrintFullImportUsage();
        return 2;
    }

    try
    {
        GcideFullImportResult result = GcideFullImportFacade.Run(new GcideFullImportOptions
        {
            CorpusDirectory = corpus,
            A12FilePath = a12,
            StoreDirectory = store,
            WorkingDirectory = work,
            BatchSize = ParseInt(values, "--batch-size", 1_000),
            ExpectedA12Sha256 = values.GetValueOrDefault("--expected-a12-sha256"),
            Resume = resume,
            AutoCrossLink = !noCrossLink,
        });
        GcideImportManifest? manifest = result.Manifest;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "full-gcide-import",
            result.CorpusSha256,
            result.A12Sha256,
            result.A12ProvenanceVerified,
            result.ParsedEntryCount,
            result.ParsedHeadwordCount,
            manifestParsedHeadwordCount = manifest?.ParsedHeadwordCount,
            manifestTrustedHeadwordCount = manifest?.TrustedHeadwordCount,
            manifest?.UnknownPosHeadwordCount,
            manifest?.TrustedWordCount,
            manifest?.TrustedSentenceCount,
            manifest?.StoredDefinitionCount,
            manifest?.LegacyEntityFallbackCount,
            result.PeakWorkingSetBytes,
            result.A12PeakWorkingSetBytes,
            result.WithinMemoryLimit,
            result.StoreBytes,
            result.TotalMilliseconds,
            result.StoreDirectory,
            result.ManifestPath,
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Full GCIDE import failed: {exception.Message}");
        return 1;
    }
}

static void PrintFullImportUsage()
{
    Console.WriteLine("Usage: GcideImport --full-import --corpus <dir> --a12 <file> --store <dir> --work <dir> [--batch-size 1000] [--seed 42] [--expected-a12-sha256 <sha>] [--resume] [--no-cross-link]");
}

static int ImportA12Vocabulary(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    bool noCrossLink = false;
    for (int index = 1; index < args.Length; index++)
    {
        if (args[index] == "--no-cross-link")
        {
            noCrossLink = true;
            continue;
        }
        if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Invalid or incomplete argument: {args[index]}");
            PrintA12Usage();
            return 2;
        }
        values[args[index]] = args[++index];
    }
    if (!values.TryGetValue("--a12", out string? a12Path) || !values.TryGetValue("--store", out string? storeDirectory))
    {
        Console.Error.WriteLine("--a12 and --store are required.");
        PrintA12Usage();
        return 2;
    }

    try
    {
        A12VocabularyImportOutcome outcome = A12ImportFacade.ImportVocabulary(
            storeDirectory,
            a12Path,
            expectedSha256: values.GetValueOrDefault("--expected-a12-sha256"),
            crossLinkGcide: !noCrossLink,
            gcideSourceSha256: values.GetValueOrDefault("--gcide-source-sha256"));
        A12VocabImportResult vocabulary = outcome.Vocabulary;
        GcideA12CrossLinkResult? cross = outcome.CrossLink;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "a12-vocabulary-import",
            store = Path.GetFullPath(storeDirectory),
            a12 = Path.GetFullPath(a12Path),
            vocabulary.FileSha256,
            vocabulary.TokenCount,
            vocabulary.TokensAdded,
            vocabulary.TokensReused,
            vocabulary.MergeCount,
            vocabulary.LinksAdded,
            vocabulary.LinksSkipped,
            vocabulary.WasAlreadyImported,
            crossLinked = cross is not null,
            crossLink = cross is null ? null : new
            {
                cross.FileSha256,
                cross.GcideSenseId,
                cross.GcideWordCount,
                cross.ExactMatches,
                cross.VariantMatches,
                cross.SubwordHeadwordCount,
                cross.SubwordLinks,
                cross.SkippedLinks,
                cross.WasAlreadyImported
            }
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"A12 vocabulary import failed: {exception.Message}");
        return 1;
    }
}

static int CrossLinkGcide(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int index = 1; index < args.Length; index++)
    {
        if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Invalid or incomplete argument: {args[index]}");
            PrintGcideLinkUsage();
            return 2;
        }
        values[args[index]] = args[++index];
    }
    if (!values.TryGetValue("--a12", out string? a12Path) || !values.TryGetValue("--store", out string? storeDirectory))
    {
        Console.Error.WriteLine("--a12 and --store are required.");
        PrintGcideLinkUsage();
        return 2;
    }
    Guid? gcideSenseId = null;
    if (values.TryGetValue("--gcide-sense-id", out string? senseText))
    {
        if (!Guid.TryParse(senseText, out Guid parsed))
        {
            Console.Error.WriteLine("--gcide-sense-id must be a GUID.");
            return 2;
        }
        gcideSenseId = parsed;
    }

    try
    {
        GcideA12CrossLinkResult result = GcideA12CrossLinkFacade.CrossLinkStore(
            storeDirectory,
            a12Path,
            gcideSenseId,
            values.GetValueOrDefault("--expected-a12-sha256"));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode = "gcide-a12-cross-link",
            store = Path.GetFullPath(storeDirectory),
            a12 = Path.GetFullPath(a12Path),
            result.FileSha256,
            result.GcideSenseId,
            result.GcideWordCount,
            result.IndexedTokenCount,
            result.ExactMatches,
            result.VariantMatches,
            result.SubwordHeadwordCount,
            result.SubwordLinks,
            result.SkippedLinks,
            result.WasAlreadyImported
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"GCIDE cross-link failed: {exception.Message}");
        return 1;
    }
}

static void PrintGcideLinkUsage()
{
    Console.Error.WriteLine("Usage: GcideImport --cross-link-gcide --a12 <file.a12> --store <checkpoint-dir> [--gcide-sense-id <guid>] [--expected-a12-sha256 <sha256>]");
    Console.Error.WriteLine("Opens the checkpoint, cross-links GCIDE words to the .a12 vocabulary, and saves it.");
}

static void PrintA12Usage()
{
    Console.Error.WriteLine("Usage: GcideImport --import-a12-vocab --a12 <file.a12> --store <checkpoint-dir> [--expected-a12-sha256 <sha256>] [--gcide-source-sha256 <sha256>] [--no-cross-link]");
    Console.Error.WriteLine("Opens or initializes the store, imports the .a12 vocabulary and BPE merges, optionally cross-links GCIDE words, and saves the checkpoint.");
}

static void PrintUsage()
{
    Console.Error.WriteLine("Usage: GcideImport --corpus <CIDE-dir> --a12 <candidate.a12> --work <scratch-dir> [--expected-a12-sha256 <sha256>] [--sample-count 10000] [--seed 42] [--batch-size 1000] [--resume]");
    Console.Error.WriteLine("       GcideImport --import-a12-vocab --a12 <file.a12> --store <checkpoint-dir> [--gcide-source-sha256 <sha256>] [--no-cross-link]");
    Console.Error.WriteLine("       GcideImport --cross-link-gcide --a12 <file.a12> --store <checkpoint-dir> [--gcide-sense-id <guid>]");
    Console.Error.WriteLine("       GcideImport --full-import --corpus <CIDE-dir> --a12 <file.a12> --store <checkpoint-dir> --work <dir> [--batch-size 1000] [--expected-a12-sha256 <sha256>] [--resume] [--no-cross-link]");
    Console.Error.WriteLine("       GcideImport --verify-full-store --store <checkpoint-dir> --work <dir>");
    Console.Error.WriteLine("       GcideImport --backfill-gcide-clusters --store <checkpoint-dir> --work <dir>");
    Console.Error.WriteLine("The corpus mode with no mode flag runs a bounded sample; use --full-import for the full corpus.");
}
