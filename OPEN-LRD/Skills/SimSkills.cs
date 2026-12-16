using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OPEN_LRD.PhysicsSim.Bridge;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.Skills
{
    /// <summary>
    /// Simulator entry points for the function dispatcher. The output root is fixed by <c>sim-skills.json</c>,
    /// read once at load, and cannot be chosen by a caller. Run limits are the existing <see cref="SimLimits"/>.
    /// Arguments and results are strings and numbers, so every method is dispatchable. All PhysicsSim modules
    /// (nbody, graphlattice, and future spacetime/rigidbody/gridwave modules) run through this path; only
    /// <c>graphDir</c> configs and nbody custom law labels are refused because they need the host graph.
    /// </summary>
    public static class SimSkills
    {
        /// <summary>Configuration file name, next to the executable.</summary>
        public const string ConfigFileName = "sim-skills.json";

        private static readonly object gate = new object();
        private static string? outputRoot;
        private static int maxSummaryRows;

        /// <summary>Loads the fixed output root and summary limit from <c>sim-skills.json</c> in <paramref name="baseDirectory"/>.</summary>
        /// <param name="baseDirectory">Directory holding the configuration file.</param>
        /// <exception cref="InvalidDataException">The file is missing, too large, or invalid. Nothing is changed.</exception>
        public static void Load(string baseDirectory)
        {
            string path = Path.Combine(baseDirectory, ConfigFileName);
            FileInfo info = new FileInfo(path);
            if (!info.Exists) throw new InvalidDataException($"{ConfigFileName} not found.");
            if (info.Length > SimLimits.MaxConfigBytes) throw new InvalidDataException($"{ConfigFileName} exceeds the size limit.");

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"{ConfigFileName} must be an object.");
            if (!root.TryGetProperty("version", out JsonElement v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != 1)
                throw new InvalidDataException("Unsupported sim-skills.json version.");
            if (!root.TryGetProperty("outputRoot", out JsonElement r) || r.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("outputRoot is required.");
            string root_ = r.GetString() ?? "";
            if (root_.Length == 0 || Path.IsPathRooted(root_) || root_.Contains("..", StringComparison.Ordinal))
                throw new InvalidDataException("outputRoot must be a relative path with no '..' segments.");
            if (!root.TryGetProperty("maxSummaryRows", out JsonElement m) || m.ValueKind != JsonValueKind.Number)
                throw new InvalidDataException("maxSummaryRows is required.");
            int rows = m.GetInt32();
            if (rows < 1 || rows > 1000) throw new InvalidDataException("maxSummaryRows must be between 1 and 1000.");

            string fullRoot = Path.GetFullPath(Path.Combine(baseDirectory, root_));
            lock (gate)
            {
                outputRoot = fullRoot;
                maxSummaryRows = rows;
            }
            // The config directory is fixed next to the output root: <base>/sim-configs.
        }

        /// <summary>Clears the loaded configuration. Calls fail until <see cref="Load"/> runs again.</summary>
        public static void Reset()
        {
            lock (gate)
            {
                outputRoot = null;
                maxSummaryRows = 0;
            }
        }

        /// <summary>
        /// Runs a simulation from a configuration file and returns the result file path, relative to the fixed output root.
        /// Every PhysicsSim module is accepted here: nbody with a built-in pair law, and graphlattice (plus future
        /// modules such as spacetime/rigidbody/gridwave) with registry-resolved wave/routing-cost laws. Configurations
        /// with a <c>graphDir</c> are refused through the tool path: a model-driven call must never mutate or reset the
        /// host application's graph. Use the headless <c>--sim</c> entry or the CLI for graph runs.
        /// </summary>
        /// <param name="configName">File name of a JSON run configuration in <c>sim-configs</c> next to the executable.</param>
        /// <returns>Path of the written result file, relative to the output root.</returns>
        /// <exception cref="SimConfigException">The configuration has a <c>graphDir</c> or an nbody custom law label, both refused.</exception>
        public static string RunSimulation(string configName)
        {
            (string root, _) = Current();
            if (configName is null) throw new ArgumentNullException(nameof(configName));
            // Configs are read only from the fixed config directory, by file name, never by path.
            if (!SimRunNameRule.IsMatch(configName) || !configName.EndsWith(".json", StringComparison.Ordinal))
                throw new ArgumentException("Config must be a plain file name ending in .json.", nameof(configName));
            string configPath = Path.Combine(ConfigDirectory(), configName);
            if (!File.Exists(configPath)) throw new FileNotFoundException("Config file not found.", configName);
            SimConfig config = SimRunner.LoadConfig(configPath);
            if (config.GraphDir is not null)
            {
                throw new SimConfigException(
                    "Graph-backed simulations are not permitted through the tool path because they would modify the " +
                    "host application's graph. Run the configuration with the headless --sim entry instead.");
            }
            // R-10: nbody pair laws resolve only built-ins through the skill path; custom labels need a graph store.
            // Other PhysicsSim modules resolve their laws by registry name and need no graph, so they run here.
            if (config.Module == "nbody" && !IsBuiltInLawLabel(config.PairForceLabel))
            {
                throw new SimConfigException(
                    $"SimSkills supports only the built-in pair laws 'Newtonian gravity' and 'Coulomb'. " +
                    $"The custom label '{config.PairForceLabel}' requires a graph store; run it with the headless --sim entry.");
            }
            SimRunResult result = SimRunner.RunConfig(config, root, lawLookup: null);
            return Path.GetRelativePath(root, result.FilePath).Replace('\\', '/');
        }

        /// <summary>
        /// Returns a bounded summary of a result file written under the output root: columns, row count, and the
        /// first and last rows (at most the configured maximum), with the min and max of every column.
        /// </summary>
        /// <param name="resultPath">Result path, relative to the output root.</param>
        /// <returns>A text summary.</returns>
        public static string ReadResultSummary(string resultPath)
        {
            (string root, int maxRows) = Current();
            if (resultPath is null) throw new ArgumentNullException(nameof(resultPath));
            string full = ResolveInside(root, resultPath);
            SimResultTable table = full.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                ? SimResultFile.ReadCsv(full)
                : SimResultFile.ReadBinary(full);

            var sb = new StringBuilder();
            sb.Append("columns: ").Append(string.Join(", ", table.Columns)).Append('\n');
            sb.Append("rows: ").Append(table.Rows.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            for (int c = 0; c < table.Columns.Count; c++)
            {
                double min = double.PositiveInfinity, max = double.NegativeInfinity;
                foreach (double[] row in table.Rows)
                {
                    min = Math.Min(min, row[c]);
                    max = Math.Max(max, row[c]);
                }
                sb.Append($"{table.Columns[c]}: min {Fmt(min)}, max {Fmt(max)}\n");
            }
            int shown = Math.Min(maxRows, table.Rows.Count);
            int head = (shown + 1) / 2, tail = shown - head;
            sb.Append("first rows:\n");
            for (int i = 0; i < head; i++) sb.Append(RowText(table.Rows[i])).Append('\n');
            if (tail > 0)
            {
                sb.Append("last rows:\n");
                for (int i = table.Rows.Count - tail; i < table.Rows.Count; i++) sb.Append(RowText(table.Rows[i])).Append('\n');
            }
            return sb.ToString();
        }

        // R-10: the skill path resolves only built-in laws; custom graph laws are headless/CLI-only.
        private static bool IsBuiltInLawLabel(string label) =>
            string.Equals(label, "Newtonian gravity", StringComparison.Ordinal) ||
            string.Equals(label, "Coulomb", StringComparison.Ordinal);

        private static readonly System.Text.RegularExpressions.Regex SimRunNameRule =
            new System.Text.RegularExpressions.Regex("^[A-Za-z0-9_-]{1,64}\\.json$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        private static string ConfigDirectory() => Path.Combine(AppContext.BaseDirectory, "sim-configs");

        private static (string Root, int MaxRows) Current()
        {
            lock (gate)
            {
                if (outputRoot is null) throw new InvalidOperationException("SimSkills is not loaded. Call Load first.");
                return (outputRoot, maxSummaryRows);
            }
        }

        // A relative result path must resolve inside the output root. Absolute paths and '..' escapes are refused.
        private static string ResolveInside(string root, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
                throw new ArgumentException("Result path must be relative to the output root.", nameof(relative));
            string full = Path.GetFullPath(Path.Combine(root, relative));
            string rootWithSep = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootWithSep, StringComparison.Ordinal))
                throw new ArgumentException("Result path resolves outside the output root.", nameof(relative));
            if (!File.Exists(full)) throw new FileNotFoundException("Result file not found.", relative);
            return full;
        }

        private static string Fmt(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

        private static string RowText(double[] row) => string.Join(", ", row.Select(Fmt));
    }
}
