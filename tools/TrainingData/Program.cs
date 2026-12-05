using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrainingData
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string root = FindRepositoryRoot();
            string published = Argument(args, "--published") ?? Path.Combine(root, "Generator", "out", "published.jsonl");
            string sources = Argument(args, "--sources") ?? Path.Combine(root, "Generator", "sources");
            string output = Argument(args, "--out") ?? Path.Combine(root, "Generator", "out", "training-manifest.jsonl");
            int? pilot = null;
            string? pilotText = Argument(args, "--pilot");
            if (pilotText is not null)
            {
                if (!int.TryParse(pilotText, out int parsed) || parsed < 1) return Fail("--pilot needs a positive integer.");
                pilot = parsed;
            }

            if (!File.Exists(published)) return Fail($"missing published corpus: {published}");
            Dictionary<string, SolutionRow> solutions = LoadSolutions(sources, out int solutionSourceRows);
            string temp = output + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var types = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int read = 0, heldout = 0, written = 0, withSolution = 0, needsSampling = 0, missingSolutions = 0;
            var options = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                foreach (string line in File.ReadLines(published))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    read++;
                    using JsonDocument document = JsonDocument.Parse(line);
                    JsonElement item = document.RootElement;
                    if (item.GetProperty("Heldout").GetBoolean())
                    {
                        heldout++;
                        continue;
                    }
                    string id = item.GetProperty("Id").GetString() ?? string.Empty;
                    string source = item.GetProperty("Source").GetString() ?? string.Empty;
                    string license = item.GetProperty("License").GetString() ?? string.Empty;
                    string problem = item.GetProperty("Problem").GetString() ?? string.Empty;
                    string answer = item.GetProperty("Answer").GetString() ?? string.Empty;
                    string answerType = item.GetProperty("AnswerType").GetString() ?? string.Empty;

                    string? solution = null;
                    if (TryParseId(id, out string config, out string split, out string rowIndex))
                    {
                        if (solutions.TryGetValue(Key(config, split, rowIndex), out SolutionRow? row) && row is not null)
                            solution = ExtractSolution(source, row.Row);
                    }
                    if (solution is not null) withSolution++;
                    else
                    {
                        missingSolutions++;
                        if (source is "gsm8k" or "math") needsSampling++;
                        else needsSampling++;
                    }

                    var entry = new TrainingEntry
                    {
                        Id = id,
                        Source = source,
                        License = license,
                        Problem = problem,
                        Answer = answer,
                        AnswerType = answerType,
                        Solution = solution,
                        NeedsRejectionSample = solution is null,
                    };
                    writer.WriteLine(JsonSerializer.Serialize(entry, options));
                    written++;
                    counts[source] = counts.GetValueOrDefault(source) + 1;
                    types[answerType] = types.GetValueOrDefault(answerType) + 1;
                    if (pilot is not null && written >= pilot.Value) break;
                }
            }
            File.Move(temp, output, overwrite: true);
            string sha = Sha256(output);
            var manifest = new TrainingManifest
            {
                Tool = "C10 training manifest builder 1",
                PublishedFile = published,
                OutputFile = output,
                JsonlSha256 = sha,
                Read = read,
                HeldoutExcluded = heldout,
                Items = written,
                WithReferenceSolution = withSolution,
                NeedsRejectionSample = needsSampling,
                MissingSolutions = missingSolutions,
                SolutionSourceRows = solutionSourceRows,
                PerSource = counts,
                PerAnswerType = types,
                PilotLimit = pilot,
            };
            string manifestPath = Path.ChangeExtension(output, ".manifest.json");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine(JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        private static Dictionary<string, SolutionRow> LoadSolutions(string sourceDirectory, out int rows)
        {
            var map = new Dictionary<string, SolutionRow>(StringComparer.Ordinal);
            rows = 0;
            foreach (string name in new[] { "gsm8k", "math" })
            {
                string path = Path.Combine(sourceDirectory, name + ".jsonl");
                if (!File.Exists(path)) continue;
                foreach (string line in File.ReadLines(path))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    using JsonDocument document = JsonDocument.Parse(line);
                    JsonElement root = document.RootElement;
                    string config = Value(root, "config");
                    string split = Value(root, "split");
                    string rowIndex = Value(root, "row_idx");
                    string key = Key(config, split, rowIndex);
                    if (map.ContainsKey(key)) continue;
                    map[key] = new SolutionRow(root.GetProperty("row").Clone());
                    rows++;
                }
            }
            return map;
        }

        private static string? ExtractSolution(string source, JsonElement row)
        {
            if (source == "gsm8k")
            {
                if (!row.TryGetProperty("answer", out JsonElement answer) || answer.ValueKind != JsonValueKind.String) return null;
                string text = answer.GetString() ?? string.Empty;
                int marker = text.LastIndexOf("####", StringComparison.Ordinal);
                string solution = marker >= 0 ? text[..marker].Trim() : text.Trim();
                return solution.Length == 0 ? null : solution;
            }
            if (source == "math")
            {
                if (!row.TryGetProperty("solution", out JsonElement solution) || solution.ValueKind != JsonValueKind.String) return null;
                string text = solution.GetString() ?? string.Empty;
                return text.Trim().Length == 0 ? null : text.Trim();
            }
            return null;
        }

        private static bool TryParseId(string id, out string config, out string split, out string rowIndex)
        {
            config = split = rowIndex = string.Empty;
            if (!id.StartsWith("pub-", StringComparison.Ordinal)) return false;
            string[] parts = id.Substring(4).Split('-');
            if (parts.Length < 4) return false;
            rowIndex = parts[^1];
            split = parts[^2];
            config = string.Join('-', parts[1..^2]);
            return true;
        }

        private static string Key(string config, string split, string rowIndex) => config + "\u001f" + split + "\u001f" + rowIndex;

        private static string Value(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement property)) return string.Empty;
            return property.ValueKind == JsonValueKind.String ? property.GetString() ?? string.Empty : property.GetRawText();
        }

        private static string? Argument(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal) && i + 1 < args.Length) return args[i + 1];
            return null;
        }

        private static string FindRepositoryRoot()
        {
            string? directory = Environment.CurrentDirectory;
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory, "OPEN-LRD.slnx"))) return directory;
                directory = Path.GetDirectoryName(directory);
            }
            return Environment.CurrentDirectory;
        }

        private static string Sha256(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            return 1;
        }

        private sealed class SolutionRow
        {
            public SolutionRow(JsonElement row) => Row = row;
            public JsonElement Row { get; }
        }

        private sealed class TrainingEntry
        {
            public string Id { get; set; } = string.Empty;
            public string Source { get; set; } = string.Empty;
            public string License { get; set; } = string.Empty;
            public string Problem { get; set; } = string.Empty;
            public string Answer { get; set; } = string.Empty;
            public string AnswerType { get; set; } = string.Empty;
            public string? Solution { get; set; }
            public bool NeedsRejectionSample { get; set; }
        }

        private sealed class TrainingManifest
        {
            public string Tool { get; set; } = string.Empty;
            public string PublishedFile { get; set; } = string.Empty;
            public string OutputFile { get; set; } = string.Empty;
            public string JsonlSha256 { get; set; } = string.Empty;
            public int Read { get; set; }
            public int HeldoutExcluded { get; set; }
            public int Items { get; set; }
            public int WithReferenceSolution { get; set; }
            public int NeedsRejectionSample { get; set; }
            public int MissingSolutions { get; set; }
            public int SolutionSourceRows { get; set; }
            public SortedDictionary<string, int> PerSource { get; set; } = new(StringComparer.Ordinal);
            public SortedDictionary<string, int> PerAnswerType { get; set; } = new(StringComparer.Ordinal);
            public int? PilotLimit { get; set; }
        }
    }
}
