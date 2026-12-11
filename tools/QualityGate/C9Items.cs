using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QualityGate
{
    internal sealed class C9Item
    {
        public string Id { get; set; } = "";
        public string Problem { get; set; } = "";
        public string Answer { get; set; } = "";
        public string AnswerType { get; set; } = "number";
        public bool Heldout { get; set; }
        public string? Generator { get; set; }
        public string? Source { get; set; }
        public string Category { get; set; } = "";
        public string? SimConfig { get; set; }
    }

    internal sealed class C9Manifest
    {
        public string Tool { get; set; } = "QualityGate 1";
        public ulong Seed { get; set; }
        public int Requested { get; set; }
        public int AvailableHeldout { get; set; }
        public int Selected { get; set; }
        public string ItemsSha256 { get; set; } = "";
        public string TemplateId { get; set; } = "";
        public string TemplateSha256 { get; set; } = "";
        public string ToolAllowlistSha256 { get; set; } = "";
        public string OutputGateSha256 { get; set; } = "";
        public Dictionary<string, int> PerAnswerType { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);
        public Dictionary<string, int> PerCategory { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);
        public List<C9Item> Items { get; set; } = new List<C9Item>();
    }

    internal static class C9Items
    {
        public const int DefaultCount = 200;
        public const ulong DefaultSeed = 20261203;

        private static readonly string[] AnswerTypeOrder = { "number", "choice", "span", "text" };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
        };

        public static List<C9Item> Load(string generatedPath, string publishedPath)
        {
            var items = new List<C9Item>();
            items.AddRange(ReadJsonl(generatedPath));
            items.AddRange(ReadJsonl(publishedPath));
            foreach (C9Item item in items)
            {
                item.Category = CategoryOf(item);
                if (string.IsNullOrWhiteSpace(item.AnswerType)) item.AnswerType = "text";
            }
            return items;
        }

        public static string CategoryOf(C9Item item)
        {
            if (!string.IsNullOrWhiteSpace(item.Category)) return item.Category;
            if (!string.IsNullOrWhiteSpace(item.Generator))
            {
                return item.Generator.StartsWith("physics_", StringComparison.Ordinal) ? "physics" : "math";
            }
            if (!string.IsNullOrWhiteSpace(item.Source))
            {
                return string.Equals(item.Source, "math", StringComparison.OrdinalIgnoreCase) ? "math" : "word";
            }
            return item.AnswerType is "choice" or "span" or "text" ? "word" : "math";
        }

        public static C9Manifest Select(IReadOnlyList<C9Item> all, ulong seed, int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
            List<C9Item> heldout = all.Where(item => item.Heldout).ToList();
            foreach (C9Item item in heldout) item.Category = CategoryOf(item);
            var manifest = new C9Manifest
            {
                Seed = seed,
                Requested = count,
                AvailableHeldout = heldout.Count,
            };

            var groups = heldout
                .GroupBy(item => item.AnswerType, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group
                    .OrderBy(item => SortKey(seed, item.Id), StringComparer.Ordinal)
                    .ThenBy(item => item.Id, StringComparer.Ordinal)
                    .ToList(), StringComparer.Ordinal);

            var typeOrder = groups.Keys
                .OrderBy(type => Array.IndexOf(AnswerTypeOrder, type) is int index && index >= 0 ? index : int.MaxValue)
                .ThenBy(type => type, StringComparer.Ordinal)
                .ToList();

            var selected = new List<C9Item>();
            int cursor = 0;
            while (selected.Count < count)
            {
                bool added = false;
                foreach (string type in typeOrder)
                {
                    if (cursor < groups[type].Count)
                    {
                        selected.Add(groups[type][cursor]);
                        added = true;
                        if (selected.Count == count) break;
                    }
                }
                if (!added) break;
                cursor++;
            }

            manifest.Selected = selected.Count;
            manifest.Items = selected;
            foreach (C9Item item in selected)
            {
                manifest.PerAnswerType[item.AnswerType] = manifest.PerAnswerType.GetValueOrDefault(item.AnswerType) + 1;
                manifest.PerCategory[item.Category] = manifest.PerCategory.GetValueOrDefault(item.Category) + 1;
            }
            manifest.ItemsSha256 = ListHash(selected);
            return manifest;
        }

        public static C9Manifest SelectTraining(IReadOnlyList<C9Item> all, ulong seed, int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
            List<C9Item> training = all.Where(item => !item.Heldout).ToList();
            foreach (C9Item item in training) item.Category = CategoryOf(item);
            var manifest = new C9Manifest
            {
                Seed = seed,
                Requested = count,
                AvailableHeldout = training.Count,
            };
            List<C9Item> selected = training
                .OrderBy(item => SortKey(seed, item.Id), StringComparer.Ordinal)
                .ThenBy(item => item.Id, StringComparer.Ordinal)
                .Take(count)
                .ToList();
            manifest.Selected = selected.Count;
            manifest.Items = selected;
            foreach (C9Item item in selected)
            {
                manifest.PerAnswerType[item.AnswerType] = manifest.PerAnswerType.GetValueOrDefault(item.AnswerType) + 1;
                manifest.PerCategory[item.Category] = manifest.PerCategory.GetValueOrDefault(item.Category) + 1;
            }
            manifest.ItemsSha256 = ListHash(selected);
            return manifest;
        }

        public static string ListHash(IReadOnlyList<C9Item> items)
        {
            var text = new StringBuilder();
            foreach (C9Item item in items)
            {
                text.Append(item.Id).Append('\u001f')
                    .Append(item.Category).Append('\u001f')
                    .Append(item.AnswerType);
                if (!string.IsNullOrEmpty(item.SimConfig))
                {
                    text.Append('\u001f').Append(item.SimConfig);
                }
                text.Append('\u001e');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
        }

        public static void WriteManifest(string path, C9Manifest manifest) =>
            File.WriteAllText(path, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));

        private static string SortKey(ulong seed, string id)
        {
            string text = seed.ToString(CultureInfo.InvariantCulture) + ":" + id;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        private static IEnumerable<C9Item> ReadJsonl(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Corpus item file not found.", path);
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                C9Item? item = JsonSerializer.Deserialize<C9Item>(line, JsonOptions);
                if (item is null || string.IsNullOrWhiteSpace(item.Id)) continue;
                yield return item;
            }
        }
    }
}
