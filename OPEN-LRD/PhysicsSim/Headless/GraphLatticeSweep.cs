using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.PhysicsSim.Headless
{
    internal enum GraphLatticeSweepValueKind
    {
        Number,
        String,
        Boolean,
    }

    /// <summary>One sweep axis: a named parameter path and its ordered numeric, string, or boolean values.</summary>
    public sealed class GraphLatticeSweepAxis
    {
        private readonly GraphLatticeSweepValueKind kind;

        internal GraphLatticeSweepAxis(string name, GraphLatticeSweepValueKind kind, IReadOnlyList<double> numericValues,
            IReadOnlyList<string> textValues)
        {
            Name = name;
            this.kind = kind;
            Values = numericValues;
            TextValues = textValues;
        }

        /// <summary>Axis name (parameter path such as "wave.rate" or experiment setting such as "dt").</summary>
        public string Name { get; }

        /// <summary>Numeric values tested for this axis; empty for string and boolean axes.</summary>
        public IReadOnlyList<double> Values { get; }

        /// <summary>Invariant text form of every tested value, for numeric, string, and boolean axes.</summary>
        public IReadOnlyList<string> TextValues { get; }

        /// <summary>Value kind: "number", "string", or "boolean".</summary>
        public string ValueKind => kind switch
        {
            GraphLatticeSweepValueKind.String => "string",
            GraphLatticeSweepValueKind.Boolean => "boolean",
            _ => "number",
        };

        /// <summary>True when this axis sweeps finite numeric values.</summary>
        public bool IsNumeric => kind == GraphLatticeSweepValueKind.Number;

        /// <summary>True when this axis sweeps string values.</summary>
        public bool IsString => kind == GraphLatticeSweepValueKind.String;

        /// <summary>True when this axis sweeps boolean values.</summary>
        public bool IsBoolean => kind == GraphLatticeSweepValueKind.Boolean;

        internal GraphLatticeSweepValueKind Kind => kind;
    }

    /// <summary>One executed row of a graph-lattice sweep.</summary>
    public sealed class GraphLatticeSweepRow
    {
        internal GraphLatticeSweepRow(int runIndex, string runName, IReadOnlyDictionary<string, double> axisValues,
            IReadOnlyDictionary<string, string> axisTextValues, SimRunResult run, GraphLatticeRunMetrics metrics,
            double runtimeSeconds, string waveParameters, string routingCostParameters)
        {
            RunIndex = runIndex;
            RunName = runName;
            AxisValues = axisValues;
            AxisTextValues = axisTextValues;
            Run = run;
            Metrics = metrics;
            RuntimeSeconds = runtimeSeconds;
            WaveParameters = waveParameters;
            RoutingCostParameters = routingCostParameters;
        }

        /// <summary>Zero-based sweep run index.</summary>
        public int RunIndex { get; }

        /// <summary>Run name written to the result and metadata files.</summary>
        public string RunName { get; }

        /// <summary>Numeric axis values used for this row; string and boolean axes are omitted.</summary>
        public IReadOnlyDictionary<string, double> AxisValues { get; }

        /// <summary>Text form of every axis value used for this row.</summary>
        public IReadOnlyDictionary<string, string> AxisTextValues { get; }

        /// <summary>Headless run result and file paths.</summary>
        public SimRunResult Run { get; }

        /// <summary>Computed summary metrics for this run.</summary>
        public GraphLatticeRunMetrics Metrics { get; }

        /// <summary>Wall-clock runtime of this run in seconds.</summary>
        public double RuntimeSeconds { get; }

        internal string WaveParameters { get; }
        internal string RoutingCostParameters { get; }
    }

    /// <summary>Outcome of a graph-lattice parameter sweep.</summary>
    public sealed class GraphLatticeSweepResult
    {
        internal GraphLatticeSweepResult(string summaryPath, IReadOnlyList<GraphLatticeSweepAxis> axes,
            IReadOnlyList<GraphLatticeSweepRow> rows)
        {
            SummaryPath = summaryPath;
            Axes = axes;
            Rows = rows;
        }

        /// <summary>Full path of the written summary CSV.</summary>
        public string SummaryPath { get; }

        /// <summary>Sweep axes in declaration order.</summary>
        public IReadOnlyList<GraphLatticeSweepAxis> Axes { get; }

        /// <summary>One row per run in deterministic mixed-radix order.</summary>
        public IReadOnlyList<GraphLatticeSweepRow> Rows { get; }
    }

    /// <summary>
    /// Tuning harness for graph-lattice runs. A sweep JSON has "module": "graphlattice-sweep",
    /// "outputDir", optional "runNamePrefix", a full graphlattice "base" configuration, and a "sweep" object
    /// mapping axis names to lists of numbers, strings, or booleans, or numeric {start, stop, step} ranges.
    /// Axis names "wave.param" and "routingCost.param" target law parameter overrides; other dotted names target
    /// base configuration fields such as "dt", "steps", "seed", "topology.nodes", "topology.kind",
    /// "topology.periodic", or "lattice.cMin". One summary CSV row is written per run.
    /// </summary>
    public static class GraphLatticeSweepRunner
    {
        /// <summary>Maximum number of runs accepted in one sweep.</summary>
        public const int MaxSweepRuns = 10_000;

        private static readonly HashSet<string> IntegerPaths = new HashSet<string>(StringComparer.Ordinal)
        {
            "dimensions", "steps", "diagnosticsEvery", "seed", "topology.nodes", "topology.rows", "topology.columns",
            "topology.depth", "topology.frequency", "topology.layoutDimensions", "lattice.canonicalLoadChannel",
            "lattice.maxCascadeHops", "lattice.parallelWaveThreshold", "lattice.rewiring.every",
            "lattice.rewiring.addPerPass", "lattice.rewiring.maxAddedEdges", "noise.warmupSteps", "noise.rampSteps",
            "noise.nodeState.every", "noise.edgeCost.every", "emergence.clusterMinSize", "emergence.clusterPersistenceSteps",
            "emergence.frontPersistenceSteps", "emergence.cycleMinPeriodSteps", "emergence.baselineSteps",
        };

        /// <summary>Runs a sweep from a JSON file.</summary>
        /// <param name="sweepConfigPath">Path to the sweep JSON.</param>
        /// <param name="outputRoot">Root directory for all run outputs and the summary.</param>
        /// <returns>The sweep result.</returns>
        public static GraphLatticeSweepResult RunFile(string sweepConfigPath, string outputRoot)
        {
            if (sweepConfigPath is null) throw new ArgumentNullException(nameof(sweepConfigPath));
            FileInfo info = new FileInfo(sweepConfigPath);
            if (!info.Exists) throw new SimConfigException($"Sweep configuration file not found: {sweepConfigPath}");
            if (info.Length > SimLimits.MaxConfigBytes) throw new SimConfigException("Sweep configuration file exceeds 1 MiB.");
            return Run(File.ReadAllText(sweepConfigPath, Encoding.UTF8), outputRoot);
        }

        /// <summary>Runs a sweep from JSON text.</summary>
        /// <param name="sweepJson">Sweep configuration JSON.</param>
        /// <param name="outputRoot">Root directory for all run outputs and the summary.</param>
        /// <returns>The sweep result.</returns>
        public static GraphLatticeSweepResult Run(string sweepJson, string outputRoot)
        {
            if (sweepJson is null) throw new SimConfigException("Sweep configuration is null.");
            if (outputRoot is null) throw new ArgumentNullException(nameof(outputRoot));
            JsonObject root;
            try
            {
                JsonNode? node = JsonNode.Parse(sweepJson);
                root = node as JsonObject ?? throw new SimConfigException("Sweep configuration must be a JSON object.");
            }
            catch (JsonException ex)
            {
                throw new SimConfigException("Malformed sweep configuration: " + ex.Message);
            }

            AllowedKeys(root, "sweep root", "module", "outputDir", "runNamePrefix", "base", "sweep");
            string module = RequiredString(root, "module", "sweep root");
            if (module != "graphlattice-sweep")
                throw new SimConfigException("Sweep 'module' must be 'graphlattice-sweep'.");
            string outputDir = RequiredString(root, "outputDir", "sweep root");
            string summaryDirectory = SimRunner.ResolveOutputDirectory(outputRoot, outputDir);
            string runNamePrefix = OptionalString(root, "runNamePrefix", "sweep root") ?? "sweep";
            if (!IsValidRunNamePrefix(runNamePrefix))
                throw new SimConfigException("'runNamePrefix' must match [A-Za-z0-9_-]{1,48}.");

            if (!root.TryGetPropertyValue("base", out JsonNode? baseNode) || baseNode is not JsonObject baseObject)
                throw new SimConfigException("Sweep 'base' must be an object.");
            if (!root.TryGetPropertyValue("sweep", out JsonNode? sweepNode) || sweepNode is not JsonObject sweepObject)
                throw new SimConfigException("Sweep 'sweep' must be an object of axis lists or ranges.");

            List<GraphLatticeSweepAxis> axes = ParseAxes(sweepObject);
            int totalRuns = 1;
            foreach (GraphLatticeSweepAxis axis in axes)
            {
                if (axis.TextValues.Count == 0)
                    throw new SimConfigException($"Sweep axis '{axis.Name}' has no values.");
                if (totalRuns > MaxSweepRuns / axis.TextValues.Count)
                    throw new SimConfigException($"Sweep expands to more than {MaxSweepRuns} runs.");
                totalRuns *= axis.TextValues.Count;
            }

            List<GraphLatticeSweepRow> rows = new List<GraphLatticeSweepRow>(totalRuns);
            int[] indices = new int[axes.Count];
            for (int runIndex = 0; runIndex < totalRuns; runIndex++)
            {
                int remainder = runIndex;
                for (int a = axes.Count - 1; a >= 0; a--)
                {
                    indices[a] = remainder % axes[a].TextValues.Count;
                    remainder /= axes[a].TextValues.Count;
                }

                JsonObject runBase = (JsonObject)baseObject.DeepClone();
                Dictionary<string, double> axisValues = new Dictionary<string, double>(StringComparer.Ordinal);
                Dictionary<string, string> axisTextValues = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int a = 0; a < axes.Count; a++)
                {
                    GraphLatticeSweepAxis axis = axes[a];
                    int valueIndex = indices[a];
                    axisTextValues[axis.Name] = axis.TextValues[valueIndex];
                    if (axis.IsNumeric) axisValues[axis.Name] = axis.Values[valueIndex];
                    SetAxisValue(runBase, axis.Name, axis, valueIndex);
                }
                string runName = runNamePrefix + "_" + runIndex.ToString("D4", CultureInfo.InvariantCulture);
                runBase["runName"] = runName;

                SimConfig config;
                try
                {
                    config = SimConfig.Parse(runBase.ToJsonString());
                }
                catch (SimConfigException ex)
                {
                    throw new SimConfigException($"Sweep run {runIndex} configuration is invalid: {ex.Message}");
                }
                if (config.Module != "graphlattice" || config.GraphLattice is null)
                    throw new SimConfigException($"Sweep run {runIndex} base must use module 'graphlattice'.");

                Stopwatch stopwatch = Stopwatch.StartNew();
                SimRunResult run = SimRunner.RunGraphLatticeInternal(config, outputRoot, out _, out _, out _,
                    out GraphLatticeEmergenceReport emergenceReport);
                stopwatch.Stop();
                GraphLatticeRunMetrics metrics = emergenceReport.Metrics;
                metrics.Outcome = "generic";
                string waveParams = LawParameterResolver.CanonicalForm(config.GraphLattice.WaveParameters).Replace(',', ';');
                string costParams = LawParameterResolver.CanonicalForm(config.GraphLattice.RoutingCostParameters).Replace(',', ';');
                rows.Add(new GraphLatticeSweepRow(runIndex, runName, axisValues, axisTextValues, run, metrics,
                    stopwatch.Elapsed.TotalSeconds, waveParams, costParams));
            }

            Directory.CreateDirectory(summaryDirectory);
            string summaryPath = Path.Combine(summaryDirectory, "summary.csv");
            WriteSummary(summaryPath, outputRoot, axes, rows);
            return new GraphLatticeSweepResult(summaryPath, axes.AsReadOnly(), rows.AsReadOnly());
        }

        private static List<GraphLatticeSweepAxis> ParseAxes(JsonObject sweepObject)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            List<GraphLatticeSweepAxis> axes = new List<GraphLatticeSweepAxis>();
            foreach (KeyValuePair<string, JsonNode?> pair in sweepObject)
            {
                string name = pair.Key;
                if (string.IsNullOrWhiteSpace(name) || name.Split('.').Any(string.IsNullOrWhiteSpace))
                    throw new SimConfigException("Sweep axis names must be non-empty dotted paths.");
                if (pair.Value is JsonArray array)
                {
                    if (array.Count == 0) throw new SimConfigException($"Sweep axis '{name}' has no values.");
                    GraphLatticeSweepValueKind? kind = null;
                    List<double> numericValues = new List<double>();
                    List<string> textValues = new List<string>();
                    foreach (JsonNode? item in array)
                    {
                        if (item is not JsonValue jsonValue)
                            throw new SimConfigException($"Sweep axis '{name}' values must be finite numbers, strings, or booleans.");
                        GraphLatticeSweepValueKind itemKind;
                        double number = 0.0;
                        string text;
                        if (jsonValue.TryGetValue(out bool booleanValue))
                        {
                            itemKind = GraphLatticeSweepValueKind.Boolean;
                            text = booleanValue ? "true" : "false";
                        }
                        else if (jsonValue.TryGetValue(out string? stringValue) && stringValue is not null)
                        {
                            itemKind = GraphLatticeSweepValueKind.String;
                            text = stringValue;
                        }
                        else if (jsonValue.TryGetValue(out number) && double.IsFinite(number))
                        {
                            itemKind = GraphLatticeSweepValueKind.Number;
                            text = number.ToString("R", inv);
                        }
                        else
                        {
                            throw new SimConfigException($"Sweep axis '{name}' values must be finite numbers, strings, or booleans.");
                        }
                        if (kind is null) kind = itemKind;
                        else if (kind.Value != itemKind)
                            throw new SimConfigException($"Sweep axis '{name}' must not mix numbers, strings, and booleans.");
                        if (itemKind == GraphLatticeSweepValueKind.Number) numericValues.Add(number);
                        textValues.Add(text);
                    }
                    axes.Add(new GraphLatticeSweepAxis(name, kind!.Value,
                        kind.Value == GraphLatticeSweepValueKind.Number ? numericValues.AsReadOnly() : Array.Empty<double>(),
                        textValues.AsReadOnly()));
                }
                else if (pair.Value is JsonObject range)
                {
                    AllowedKeys(range, $"sweep axis '{name}'", "start", "stop", "step");
                    double start = NumberValue(RequiredNode(range, "start", name), name);
                    double stop = NumberValue(RequiredNode(range, "stop", name), name);
                    double step = NumberValue(RequiredNode(range, "step", name), name);
                    if (step == 0.0) throw new SimConfigException($"Sweep axis '{name}' range step must be non-zero.");
                    if ((stop > start && step < 0.0) || (stop < start && step > 0.0))
                        throw new SimConfigException($"Sweep axis '{name}' range step has the wrong sign.");
                    double ratio = (stop - start) / step;
                    if (!double.IsFinite(ratio) || ratio < 0.0)
                        throw new SimConfigException($"Sweep axis '{name}' range is invalid.");
                    int count = (int)Math.Floor(ratio + 1e-9) + 1;
                    if (count < 1 || count > MaxSweepRuns)
                        throw new SimConfigException($"Sweep axis '{name}' expands to an invalid number of values.");
                    double epsilon = Math.Abs(step) * 1e-9 + 1e-12;
                    List<double> values = new List<double>(count);
                    List<string> textValues = new List<string>(count);
                    for (int i = 0; i < count; i++)
                    {
                        double value = start + i * step;
                        if (i == count - 1 && Math.Abs(value - stop) <= epsilon) value = stop;
                        values.Add(value);
                        textValues.Add(value.ToString("R", inv));
                    }
                    axes.Add(new GraphLatticeSweepAxis(name, GraphLatticeSweepValueKind.Number,
                        values.AsReadOnly(), textValues.AsReadOnly()));
                }
                else
                {
                    throw new SimConfigException(
                        $"Sweep axis '{name}' must be an array of numbers, strings, or booleans, or a numeric start/stop/step range.");
                }
            }
            return axes;
        }

        private static void SetAxisValue(JsonObject baseObject, string axisName, GraphLatticeSweepAxis axis, int valueIndex)
        {
            string[] path;
            if (axisName.StartsWith("wave.", StringComparison.Ordinal))
            {
                string parameter = axisName.Substring("wave.".Length);
                if (parameter.Length == 0 || parameter.Contains('.', StringComparison.Ordinal))
                    throw new SimConfigException($"Sweep axis '{axisName}' has an invalid wave parameter name.");
                path = new[] { "lawParameters", "wave", parameter };
            }
            else if (axisName.StartsWith("routingCost.", StringComparison.Ordinal))
            {
                string parameter = axisName.Substring("routingCost.".Length);
                if (parameter.Length == 0 || parameter.Contains('.', StringComparison.Ordinal))
                    throw new SimConfigException($"Sweep axis '{axisName}' has an invalid routingCost parameter name.");
                path = new[] { "lawParameters", "routingCost", parameter };
            }
            else
            {
                path = axisName.Split('.');
            }
            if ((axisName.StartsWith("wave.", StringComparison.Ordinal) ||
                 axisName.StartsWith("routingCost.", StringComparison.Ordinal)) && !axis.IsNumeric)
                throw new SimConfigException($"Sweep axis '{axisName}' requires numeric values.");

            JsonObject current = baseObject;
            for (int i = 0; i < path.Length - 1; i++)
            {
                string segment = path[i];
                if (!current.TryGetPropertyValue(segment, out JsonNode? child) || child is null)
                {
                    JsonObject created = new JsonObject();
                    current[segment] = created;
                    current = created;
                    continue;
                }
                if (child is not JsonObject childObject)
                    throw new SimConfigException($"Sweep axis '{axisName}' cannot traverse non-object field '{segment}'.");
                current = childObject;
            }

            string leaf = path[path.Length - 1];
            if (axis.Kind == GraphLatticeSweepValueKind.Number)
            {
                double value = axis.Values[valueIndex];
                if (IntegerPaths.Contains(axisName))
                {
                    if (value != Math.Truncate(value) || value < long.MinValue || value > long.MaxValue)
                        throw new SimConfigException($"Sweep axis '{axisName}' requires an integer value (got {value.ToString("R", CultureInfo.InvariantCulture)}).");
                    if (axisName == "seed" && value < 0.0)
                        throw new SimConfigException("Sweep axis 'seed' must be non-negative.");
                    current[leaf] = JsonValue.Create((long)value);
                }
                else
                {
                    current[leaf] = JsonValue.Create(value);
                }
                return;
            }
            if (IntegerPaths.Contains(axisName))
                throw new SimConfigException($"Sweep axis '{axisName}' requires integer values.");
            if (axis.Kind == GraphLatticeSweepValueKind.Boolean)
            {
                current[leaf] = JsonValue.Create(string.Equals(axis.TextValues[valueIndex], "true", StringComparison.Ordinal));
                return;
            }
            current[leaf] = JsonValue.Create(axis.TextValues[valueIndex]);
        }

        private static void WriteSummary(string path, string outputRoot, IReadOnlyList<GraphLatticeSweepAxis> axes,
            IReadOnlyList<GraphLatticeSweepRow> rows)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            List<string> columns = new List<string> { "runIndex", "runName" };
            foreach (GraphLatticeSweepAxis axis in axes) columns.Add("axis." + axis.Name);
            columns.AddRange(new[]
            {
                "configHash", "waveLaw", "waveParameters", "routingCostLaw", "routingCostParameters", "seed",
                "resultFile", "metadataPath", "finalTotalLoad", "finalTotalAbsoluteLoad", "maxConservationResidual",
                "peakSaturation", "cumulativeOverflowVolume", "maxAbsoluteOverflowResidual", "clusterLifetime",
                "stabilityScore", "spectralDominantFrequency", "spectralPeakFraction", "eigenmodeFit",
                "deflectionAngleDegrees", "detectorA", "detectorB", "coincidenceRate", "antiCoincidenceRate",
                "interferenceVisibility", "emergenceClassification", "orderParameterMax", "baselineOrderMean",
                "baselineOrderStd", "precursorStep", "emergenceStep", "precursorLeadSteps", "precursorGrowthSlope",
                "activeClusterCount", "largestClusterFraction", "largestClusterLifetime", "clusterPersistence",
                "clusterFormationStep", "clusterFormationLeadSteps", "dominantPeriod", "cycleCoherence", "cycleLifetime",
                "cycleFormationStep", "cycleFormationLeadSteps", "frontCentroidSpeed", "frontDirectionality", "frontWidth",
                "frontPersistence", "frontFormationStep", "frontFormationLeadSteps", "emergenceTraceFile",
                "runtimeSeconds", "outcome",
            });

            List<string[]> lines = new List<string[]>(rows.Count);
            foreach (GraphLatticeSweepRow row in rows)
            {
                GraphLatticeRunMetrics metrics = row.Metrics;
                SimRunResult run = row.Run;
                List<string> cells = new List<string>(columns.Count)
                {
                    row.RunIndex.ToString(inv),
                    row.RunName,
                };
                foreach (GraphLatticeSweepAxis axis in axes)
                    cells.Add(row.AxisTextValues[axis.Name]);
                cells.AddRange(new[]
                {
                    run.ConfigHash,
                    run.WaveLaw,
                    row.WaveParameters,
                    run.RoutingCostLaw,
                    row.RoutingCostParameters,
                    run.Seed.ToString(inv),
                    RelativePath(outputRoot, run.FilePath),
                    RelativePath(outputRoot, run.MetadataPath),
                    Number(metrics.FinalTotalLoad, inv),
                    Number(metrics.FinalTotalAbsoluteLoad, inv),
                    Number(metrics.MaxConservationResidual, inv),
                    Number(metrics.PeakSaturation, inv),
                    Number(metrics.CumulativeOverflowVolume, inv),
                    Number(metrics.MaxAbsoluteOverflowResidual, inv),
                    Number(metrics.ClusterLifetime, inv),
                    Number(metrics.StabilityScore, inv),
                    Number(metrics.SpectralDominantFrequency, inv),
                    Number(metrics.SpectralPeakFraction, inv),
                    Number(metrics.EigenmodeFit, inv),
                    Number(metrics.DeflectionAngleDegrees, inv),
                    Number(metrics.DetectorA, inv),
                    Number(metrics.DetectorB, inv),
                    Number(metrics.CoincidenceRate, inv),
                    Number(metrics.AntiCoincidenceRate, inv),
                    Number(metrics.InterferenceVisibility, inv),
                    metrics.EmergenceClassification,
                    Number(metrics.OrderParameterMax, inv),
                    Number(metrics.BaselineOrderMean, inv),
                    Number(metrics.BaselineOrderStd, inv),
                    metrics.PrecursorStep.ToString(inv),
                    metrics.EmergenceStep.ToString(inv),
                    metrics.PrecursorLeadSteps.ToString(inv),
                    Number(metrics.PrecursorGrowthSlope, inv),
                    metrics.ActiveClusterCount.ToString(inv),
                    Number(metrics.LargestClusterFraction, inv),
                    Number(metrics.LargestClusterLifetime, inv),
                    Number(metrics.ClusterPersistence, inv),
                    metrics.ClusterFormationStep.ToString(inv),
                    metrics.ClusterFormationLeadSteps.ToString(inv),
                    Number(metrics.DominantPeriod, inv),
                    Number(metrics.CycleCoherence, inv),
                    Number(metrics.CycleLifetime, inv),
                    metrics.CycleFormationStep.ToString(inv),
                    metrics.CycleFormationLeadSteps.ToString(inv),
                    Number(metrics.FrontCentroidSpeed, inv),
                    Number(metrics.FrontDirectionality, inv),
                    Number(metrics.FrontWidth, inv),
                    Number(metrics.FrontPersistence, inv),
                    metrics.FrontFormationStep.ToString(inv),
                    metrics.FrontFormationLeadSteps.ToString(inv),
                    RelativePath(outputRoot, run.EmergenceTracePath),
                    Number(row.RuntimeSeconds, inv),
                    metrics.Outcome,
                });
                lines.Add(cells.ToArray());
            }

            // ParameterText already avoids commas via semicolon joins; quoting still keeps the CSV robust.
            SimResultFile.WriteAtomic(path, stream =>
            {
                using StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
                writer.WriteLine(string.Join(",", columns.Select(Escape)));
                foreach (string[] cells in lines) writer.WriteLine(string.Join(",", cells.Select(Escape)));
            });
        }

        private static string RelativePath(string root, string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            return Path.GetRelativePath(root, path).Replace('\\', '/');
        }

        private static string Number(double value, CultureInfo inv) =>
            double.IsFinite(value) ? value.ToString("R", inv) : string.Empty;

        private static string Escape(string value)
        {
            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        private static double NumberValue(JsonNode? node, string axisName)
        {
            if (node is null || node is not JsonValue value)
                throw new SimConfigException($"Sweep axis '{axisName}' values must be finite numbers.");
            if (!value.TryGetValue(out double result) || !double.IsFinite(result))
                throw new SimConfigException($"Sweep axis '{axisName}' values must be finite numbers.");
            return result;
        }

        private static void AllowedKeys(JsonObject obj, string context, params string[] allowed)
        {
            HashSet<string> set = new HashSet<string>(allowed, StringComparer.Ordinal);
            foreach (KeyValuePair<string, JsonNode?> pair in obj)
            {
                if (!set.Contains(pair.Key))
                    throw new SimConfigException($"Unknown field '{pair.Key}' in {context}.");
            }
        }

        private static JsonNode RequiredNode(JsonObject obj, string key, string context)
        {
            if (!obj.TryGetPropertyValue(key, out JsonNode? node) || node is null)
                throw new SimConfigException($"Missing '{key}' in {context}.");
            return node;
        }

        private static string RequiredString(JsonObject obj, string key, string context)
        {
            JsonNode node = RequiredNode(obj, key, context);
            if (node is not JsonValue value || !value.TryGetValue(out string? text) || string.IsNullOrWhiteSpace(text))
                throw new SimConfigException($"'{key}' in {context} must be a non-empty string.");
            return text;
        }

        private static string? OptionalString(JsonObject obj, string key, string context)
        {
            if (!obj.TryGetPropertyValue(key, out JsonNode? node) || node is null) return null;
            if (node is not JsonValue value || !value.TryGetValue(out string? text) || string.IsNullOrWhiteSpace(text))
                throw new SimConfigException($"'{key}' in {context} must be a non-empty string.");
            return text;
        }

        private static bool IsValidRunNamePrefix(string value)
        {
            if (value.Length < 1 || value.Length > 48) return false;
            foreach (char c in value)
            {
                if (char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-') continue;
                return false;
            }
            return true;
        }
    }
}
