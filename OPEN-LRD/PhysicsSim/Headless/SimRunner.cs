using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.PhysicsSim.Headless
{
    /// <summary>Outcome of one headless run.</summary>
    public sealed class SimRunResult
    {
        /// <summary>Creates a result record for an nbody run (legacy signature).</summary>
        public SimRunResult(string runName, string filePath, string format, long steps, int rowCount, double finalTotalEnergy, ulong seed)
            : this(runName, filePath, format, steps, rowCount, finalTotalEnergy, seed, "nbody", double.NaN, string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty, 0, string.Empty, string.Empty)
        {
        }

        internal SimRunResult(string runName, string filePath, string format, long steps, int rowCount, double finalTotalEnergy,
            ulong seed, string module, double finalTotalLoad, string configHash, string waveLaw, string routingCostLaw,
            string metadataPath, string snapshotPath, int snapshotCount, string emergenceClassification,
            string emergenceTracePath)
        {
            RunName = runName;
            FilePath = filePath;
            Format = format;
            Steps = steps;
            RowCount = rowCount;
            FinalTotalEnergy = finalTotalEnergy;
            Seed = seed;
            Module = module;
            FinalTotalLoad = finalTotalLoad;
            ConfigHash = configHash;
            WaveLaw = waveLaw;
            RoutingCostLaw = routingCostLaw;
            MetadataPath = metadataPath;
            SnapshotPath = snapshotPath;
            SnapshotCount = snapshotCount;
            EmergenceClassification = emergenceClassification;
            EmergenceTracePath = emergenceTracePath;
        }

        /// <summary>Run name.</summary>
        public string RunName { get; }

        /// <summary>Full path of the result file.</summary>
        public string FilePath { get; }

        /// <summary>"csv" or "bin".</summary>
        public string Format { get; }

        /// <summary>Number of integration steps.</summary>
        public long Steps { get; }

        /// <summary>Number of diagnostics rows written.</summary>
        public int RowCount { get; }

        /// <summary>Total energy at the last recorded diagnostics row (nbody); final signed load for graphlattice.</summary>
        public double FinalTotalEnergy { get; }

        /// <summary>Seed from the configuration.</summary>
        public ulong Seed { get; }

        /// <summary>Simulation module: "nbody" or "graphlattice".</summary>
        public string Module { get; }

        /// <summary>Final signed total load for graphlattice runs; NaN for nbody runs.</summary>
        public double FinalTotalLoad { get; }

        /// <summary>Reproducibility config hash for graphlattice runs; empty for nbody runs.</summary>
        public string ConfigHash { get; }

        /// <summary>Resolved wave-law name for graphlattice runs; empty for nbody runs.</summary>
        public string WaveLaw { get; }

        /// <summary>Resolved routing-cost law name for graphlattice runs; empty for nbody runs.</summary>
        public string RoutingCostLaw { get; }

        /// <summary>Path of the graphlattice metadata sidecar; empty for nbody runs.</summary>
        public string MetadataPath { get; }

        /// <summary>Path of the graphlattice binary snapshot/replay file; empty when snapshots are disabled or for nbody.</summary>
        public string SnapshotPath { get; }

        /// <summary>Number of snapshots written to <see cref="SnapshotPath"/>; zero when disabled or for nbody.</summary>
        public int SnapshotCount { get; }

        /// <summary>
        /// Conservative emergence classification for graphlattice runs ("none", "stable-structure", "traveling-front",
        /// "cyclic", or "mixed"); empty for nbody runs.
        /// </summary>
        public string EmergenceClassification { get; }

        /// <summary>Path of the per-step emergence trace CSV, empty when classification is "none" or for nbody.</summary>
        public string EmergenceTracePath { get; }
    }

    /// <summary>
    /// Runs a simulation from a JSON configuration without any UI. Laws are resolved from the built-in names
    /// ("Newtonian gravity", "Coulomb") or from the <c>lawLookup</c> callback, which returns expression text for a label.
    /// Graph-lattice runs resolve wave and routing-cost laws by name through their registries.
    /// </summary>
    public static class SimRunner
    {
        /// <summary>Runs the configuration at <paramref name="configPath"/>.</summary>
        /// <param name="configPath">Path to the JSON run configuration.</param>
        /// <param name="outputRoot">Root directory. The configured outputDir must resolve to a path inside it.</param>
        /// <param name="lawLookup">Returns law text for a label, or null if unknown. May be null.</param>
        /// <returns>The run result.</returns>
        /// <exception cref="SimConfigException">The configuration, a law, or the output path is invalid.</exception>
        public static SimRunResult Run(string configPath, string outputRoot, Func<string, string?>? lawLookup = null)
        {
            if (configPath is null) throw new ArgumentNullException(nameof(configPath));
            if (outputRoot is null) throw new ArgumentNullException(nameof(outputRoot));

            return RunConfig(LoadConfig(configPath), outputRoot, lawLookup);
        }

        /// <summary>Reads and validates a configuration file.</summary>
        /// <param name="configPath">Path to the JSON configuration.</param>
        /// <returns>The validated configuration.</returns>
        /// <exception cref="SimConfigException">The file is missing, too large, or invalid.</exception>
        public static SimConfig LoadConfig(string configPath)
        {
            if (configPath is null) throw new ArgumentNullException(nameof(configPath));
            FileInfo info = new FileInfo(configPath);
            if (!info.Exists) throw new SimConfigException($"Configuration file not found: {configPath}");
            if (info.Length > SimLimits.MaxConfigBytes) throw new SimConfigException("Configuration file exceeds 1 MiB.");
            return SimConfig.Parse(File.ReadAllText(configPath, Encoding.UTF8));
        }

        /// <summary>Runs a validated configuration and writes its result file.</summary>
        /// <param name="config">Validated configuration.</param>
        /// <param name="outputRoot">Root directory. The configured outputDir must resolve to a path inside it.</param>
        /// <param name="lawLookup">Returns law text for a label, or null if unknown. May be null.</param>
        /// <returns>The run result.</returns>
        /// <exception cref="SimConfigException">The law or the output path is invalid.</exception>
        public static SimRunResult RunConfig(SimConfig config, string outputRoot, Func<string, string?>? lawLookup)
        {
            if (config is null) throw new ArgumentNullException(nameof(config));
            if (outputRoot is null) throw new ArgumentNullException(nameof(outputRoot));

            if (config.Module == "graphlattice") return RunGraphLattice(config, outputRoot);

            string directory = ResolveOutputDirectory(outputRoot, config.OutputDir);
            IPairLaw law = ResolveLaw(config.PairForceLabel, lawLookup);

            NBodySystem system = new NBodySystem(config.Dimensions, law, config.Softening);
            foreach (ParticleDto p in config.Particles)
                system.AddParticle(p.Mass!.Value, new VecN(p.Position!), new VecN(p.Velocity!));

            List<NBodyDiagnostics> diagnostics = system.Simulate(config.Dt, checked((int)config.Steps), config.DiagnosticsEvery);
            SimResultTable table = BuildTable(config.Dimensions, diagnostics);

            Directory.CreateDirectory(directory);
            string filePath = Path.Combine(directory, config.RunName + "." + config.Format);
            if (config.Format == "csv") SimResultFile.WriteCsv(filePath, table);
            else SimResultFile.WriteBinary(filePath, table);

            double finalTotal = diagnostics.Count > 0 ? diagnostics[diagnostics.Count - 1].Total : 0.0;
            return new SimRunResult(config.RunName, filePath, config.Format, config.Steps, diagnostics.Count, finalTotal, config.Seed);
        }

        private static SimRunResult RunGraphLattice(SimConfig config, string outputRoot) =>
            RunGraphLatticeInternal(config, outputRoot, out _, out _, out _, out _);

        internal static SimRunResult RunGraphLatticeInternal(SimConfig config, string outputRoot,
            out GraphLatticeSystem finalSystem, out List<GraphLatticeDiagnostics> diagnostics, out double[] initialAbsLoads,
            out GraphLatticeEmergenceReport emergenceReport)
        {
            GraphLatticeRunConfig latticeConfig = config.GraphLattice
                ?? throw new SimConfigException("Graph-lattice configuration is missing its resolved settings.");
            string directory = ResolveOutputDirectory(outputRoot, config.OutputDir);
            IWaveLaw wave = WaveLawRegistry.Default.Create(latticeConfig.WaveLawName, latticeConfig.WaveParameters);
            IRoutingCostLaw routingCost = RoutingCostLawRegistry.Default.Create(latticeConfig.RoutingCostLawName,
                latticeConfig.RoutingCostParameters);
            GraphLatticeSystem system = new GraphLatticeSystem(latticeConfig.Topology, config.Dimensions, wave, routingCost,
                latticeConfig.Options);

            if (latticeConfig.InitialState is not null)
            {
                for (int node = 0; node < latticeConfig.InitialState.Count; node++)
                    system.SetNodeState(node, new VecN(latticeConfig.InitialState[node]));
            }
            else
            {
                double amplitude = latticeConfig.InitialAmplitude;
                SeededRandom random = new SeededRandom(config.Seed);
                for (int node = 0; node < system.Topology.NodeCount; node++)
                {
                    VecN state = new VecN(config.Dimensions);
                    for (int c = 0; c < config.Dimensions; c++)
                        state[c] = (2.0 * random.NextDouble() - 1.0) * amplitude;
                    system.SetNodeState(node, state);
                }
            }

            initialAbsLoads = new double[system.Topology.NodeCount];
            for (int node = 0; node < system.Topology.NodeCount; node++)
                initialAbsLoads[node] = Math.Abs(system.GetSignedLoad(node));
            GraphLatticeEmergenceAnalyzer emergenceAnalyzer = new GraphLatticeEmergenceAnalyzer(
                latticeConfig.Topology, config.Dt, latticeConfig.Emergence);
            emergenceAnalyzer.Observe(system, 0, system.Time);
            Directory.CreateDirectory(directory);
            string snapshotPath = string.Empty;
            int snapshotCount = 0;
            GraphLatticeSnapshotWriter? snapshotWriter = null;
            try
            {
                if (latticeConfig.SnapshotEvery > 0)
                {
                    snapshotPath = Path.Combine(directory, config.RunName + ".snapshots.bin");
                    GraphLatticeSnapshot firstSnapshot = system.CreateSnapshot(config.Seed);
                    snapshotWriter = new GraphLatticeSnapshotWriter(snapshotPath, firstSnapshot);
                    snapshotWriter.Write(firstSnapshot);
                }
                GraphLatticeSnapshotWriter? writer = snapshotWriter;
                diagnostics = system.Simulate(config.Dt, checked((int)config.Steps), config.DiagnosticsEvery,
                    (currentSystem, completed) =>
                    {
                        emergenceAnalyzer.Observe(currentSystem, completed, currentSystem.Time);
                        if (writer is not null && (completed % latticeConfig.SnapshotEvery == 0 || completed == config.Steps))
                            writer.Write(currentSystem.CreateSnapshot(config.Seed));
                    });
                if (snapshotWriter is not null)
                {
                    snapshotCount = checked((int)snapshotWriter.SnapshotCount);
                    snapshotWriter.Complete();
                    snapshotWriter.Dispose();
                    snapshotWriter = null;
                }
            }
            finally
            {
                snapshotWriter?.Dispose();
            }
            finalSystem = system;
            emergenceReport = emergenceAnalyzer.Finalize(diagnostics, config.Dt * config.DiagnosticsEvery,
                initialAbsLoads, system);
            string emergenceTracePath = string.Empty;
            if (emergenceReport.Classification != "none")
            {
                emergenceTracePath = Path.Combine(directory, config.RunName + ".emergence.csv");
                WriteEmergenceTrace(emergenceTracePath, emergenceReport.Trace);
            }
            SimResultTable table = BuildGraphLatticeTable(diagnostics);
            string filePath = Path.Combine(directory, config.RunName + "." + config.Format);
            if (config.Format == "csv") SimResultFile.WriteCsv(filePath, table);
            else SimResultFile.WriteBinary(filePath, table);
            string metadataPath = Path.Combine(directory, config.RunName + ".meta.json");
            WriteGraphLatticeMetadata(metadataPath, config, latticeConfig, snapshotCount, emergenceReport, emergenceTracePath,
                system.Topology.EdgeCount, system.ShortcutPrunedCount);

            GraphLatticeDiagnostics last = diagnostics[diagnostics.Count - 1];
            return new SimRunResult(config.RunName, filePath, config.Format, config.Steps, diagnostics.Count,
                last.TotalLoad, config.Seed, "graphlattice", last.TotalLoad, latticeConfig.ConfigHash,
                latticeConfig.WaveLawName, latticeConfig.RoutingCostLawName, metadataPath, snapshotPath, snapshotCount,
                emergenceReport.Classification, emergenceTracePath);
        }

        private static void WriteEmergenceTrace(string path, IReadOnlyList<GraphLatticeEmergenceTraceRow> trace)
        {
            List<string> columns = new List<string>
            {
                "step", "time", "orderParameter", "totalAbsoluteLoad", "activeFraction", "clusterCount",
                "largestClusterFraction", "centroidX", "centroidY", "centroidZ", "frontSpeed", "frontWidth",
            };
            List<double[]> rows = new List<double[]>(trace.Count);
            foreach (GraphLatticeEmergenceTraceRow row in trace)
            {
                rows.Add(new[]
                {
                    (double)row.Step, row.Time, row.OrderParameter, row.TotalAbsoluteLoad, row.ActiveFraction,
                    row.ClusterCount, row.LargestClusterFraction, row.CentroidX, row.CentroidY, row.CentroidZ,
                    row.FrontSpeed, row.FrontWidth,
                });
            }
            SimResultFile.WriteCsv(path, new SimResultTable(columns, rows));
        }

        private static SimResultTable BuildGraphLatticeTable(List<GraphLatticeDiagnostics> diagnostics)
        {
            List<string> columns = new List<string>
            {
                "step", "time", "totalLoad", "totalAbsoluteLoad", "conservationError", "peakSaturation",
                "activeCount", "overflowVolume", "overflowRedistributed", "overflowResidual",
                "normSquared", "waveEnergy", "pendingResidual",
            };
            List<double[]> rows = new List<double[]>(diagnostics.Count);
            foreach (GraphLatticeDiagnostics d in diagnostics)
            {
                rows.Add(new[]
                {
                    (double)d.Step, d.Time, d.TotalLoad, d.TotalAbsoluteLoad, d.ConservationError, d.PeakSaturation,
                    d.ActiveCount, d.OverflowVolume, d.OverflowRedistributed, d.OverflowResidual,
                    d.NormSquared, d.WaveEnergy, d.PendingResidual,
                });
            }
            return new SimResultTable(columns, rows);
        }

        private static void WriteGraphLatticeMetadata(string path, SimConfig config, GraphLatticeRunConfig lattice,
            int snapshotCount, GraphLatticeEmergenceReport emergence, string emergenceTracePath, int finalEdgeCount,
            int prunedShortcutCount)
        {
            SortedDictionary<string, object> root = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["module"] = "graphlattice",
                ["runName"] = config.RunName,
                ["dimensions"] = config.Dimensions,
                ["dt"] = config.Dt,
                ["steps"] = config.Steps,
                ["seed"] = config.Seed,
                ["diagnosticsEvery"] = config.DiagnosticsEvery,
                ["format"] = config.Format,
                ["configHash"] = lattice.ConfigHash,
                ["snapshots"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["every"] = lattice.SnapshotEvery,
                    ["file"] = lattice.SnapshotEvery > 0 ? config.RunName + ".snapshots.bin" : string.Empty,
                    ["count"] = snapshotCount,
                },
                ["topology"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["kind"] = lattice.TopologyKind,
                    ["nodes"] = lattice.Topology.NodeCount,
                    ["edges"] = lattice.Topology.EdgeCount,
                },
                ["laws"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["routingCost"] = lattice.RoutingCostLawName,
                    ["wave"] = lattice.WaveLawName,
                },
                ["lawParameters"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["routingCost"] = ToSorted(lattice.RoutingCostParameters),
                    ["wave"] = ToSorted(lattice.WaveParameters),
                },
                ["lattice"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["canonicalLoadChannel"] = lattice.Options.CanonicalLoadChannel ?? (config.Dimensions - 1),
                    ["cMin"] = lattice.Options.CMin,
                    ["cMax"] = lattice.Options.CMax,
                    ["maxCascadeHops"] = lattice.Options.MaxCascadeHops,
                    ["costTiming"] = lattice.Options.CostTiming == GraphLatticeCostTiming.PreWave ? "preWave" : "postWave",
                    ["splashPropagation"] = lattice.Options.SplashPropagation,
                    ["activeThreshold"] = lattice.Options.ActiveThreshold,
                    ["initialStateMode"] = lattice.InitialState is null ? "seeded" : "explicit",
                    ["initialAmplitude"] = lattice.InitialAmplitude,
                    ["parallelWaveThreshold"] = lattice.Options.ParallelWaveThreshold,
                    ["activeEdges"] = finalEdgeCount,
                },
                ["emergence"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["classification"] = emergence.Classification,
                    ["categories"] = emergence.Categories.ToArray(),
                    ["traceFile"] = string.IsNullOrEmpty(emergenceTracePath) ? string.Empty : Path.GetFileName(emergenceTracePath),
                    ["options"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["profile"] = lattice.Emergence.Profile,
                        ["clusterThreshold"] = lattice.Emergence.ClusterThreshold,
                        ["clusterMinSize"] = lattice.Emergence.ClusterMinSize,
                        ["clusterPersistenceSteps"] = lattice.Emergence.ClusterPersistenceSteps,
                        ["frontSpeedThreshold"] = lattice.Emergence.FrontSpeedThreshold,
                        ["frontDirectionalityThreshold"] = lattice.Emergence.FrontDirectionalityThreshold,
                        ["frontPersistenceSteps"] = lattice.Emergence.FrontPersistenceSteps,
                        ["cycleMinSpectralFraction"] = lattice.Emergence.CycleMinSpectralFraction,
                        ["cycleMinAutocorrelation"] = lattice.Emergence.CycleMinAutocorrelation,
                        ["cycleMinPeriodSteps"] = lattice.Emergence.CycleMinPeriodSteps,
                        ["cycleMinCycles"] = lattice.Emergence.CycleMinCycles,
                        ["baselineSteps"] = lattice.Emergence.BaselineSteps,
                        ["precursorSigma"] = lattice.Emergence.PrecursorSigma,
                        ["precursorFraction"] = lattice.Emergence.PrecursorFraction,
                    },
                    ["metrics"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["orderParameterMax"] = emergence.Metrics.OrderParameterMax,
                        ["baselineOrderMean"] = emergence.Metrics.BaselineOrderMean,
                        ["baselineOrderStd"] = emergence.Metrics.BaselineOrderStd,
                        ["precursorStep"] = emergence.Metrics.PrecursorStep,
                        ["emergenceStep"] = emergence.Metrics.EmergenceStep,
                        ["precursorLeadSteps"] = emergence.Metrics.PrecursorLeadSteps,
                        ["precursorGrowthSlope"] = emergence.Metrics.PrecursorGrowthSlope,
                        ["activeClusterCount"] = emergence.Metrics.ActiveClusterCount,
                        ["largestClusterFraction"] = emergence.Metrics.LargestClusterFraction,
                        ["largestClusterLifetime"] = emergence.Metrics.LargestClusterLifetime,
                        ["clusterPersistence"] = emergence.Metrics.ClusterPersistence,
                        ["clusterFormationStep"] = emergence.Metrics.ClusterFormationStep,
                        ["clusterFormationLeadSteps"] = emergence.Metrics.ClusterFormationLeadSteps,
                        ["dominantPeriod"] = emergence.Metrics.DominantPeriod,
                        ["cycleCoherence"] = emergence.Metrics.CycleCoherence,
                        ["cycleLifetime"] = emergence.Metrics.CycleLifetime,
                        ["cycleFormationStep"] = emergence.Metrics.CycleFormationStep,
                        ["cycleFormationLeadSteps"] = emergence.Metrics.CycleFormationLeadSteps,
                        ["frontCentroidSpeed"] = emergence.Metrics.FrontCentroidSpeed,
                        ["frontDirectionality"] = emergence.Metrics.FrontDirectionality,
                        ["frontWidth"] = emergence.Metrics.FrontWidth,
                        ["frontPersistence"] = emergence.Metrics.FrontPersistence,
                        ["frontFormationStep"] = emergence.Metrics.FrontFormationStep,
                        ["frontFormationLeadSteps"] = emergence.Metrics.FrontFormationLeadSteps,
                    },
                },
            };
            if (lattice.Options.ComponentBound is double componentBound)
                root["componentBound"] = componentBound;
            if (lattice.Options.Rewiring is GraphLatticeRewiringOptions rewiring)
            {
                root["rewiring"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["every"] = rewiring.Every,
                    ["addPerPass"] = rewiring.AddPerPass,
                    ["maxAddedEdges"] = rewiring.MaxAddedEdges,
                    ["shortcutWeight"] = rewiring.ShortcutWeight,
                    ["correlation"] = rewiring.Mode switch
                    {
                        GraphLatticeShortcutMode.Clustering => "cluster",
                        GraphLatticeShortcutMode.Spreading => "spread",
                        GraphLatticeShortcutMode.Uniform => "uniform",
                        _ => "auto",
                    },
                    ["forceWeight"] = rewiring.ForceWeight,
                    ["energyWeight"] = rewiring.EnergyWeight,
                    ["pruneThreshold"] = rewiring.PruneThreshold,
                    ["maxAgeTicks"] = rewiring.MaxAgeTicks,
                    ["shortcutEdges"] = finalEdgeCount - lattice.Topology.EdgeCount,
                    ["shortcutPrunedEdges"] = prunedShortcutCount,
                };
            }
            if (lattice.Options.Noise is GraphLatticeNoiseOptions noise)
            {
                root["noise"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["warmupSteps"] = noise.WarmupSteps,
                    ["rampSteps"] = noise.RampSteps,
                    ["nodeState"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["mode"] = NodeNoiseModeText(noise.NodeState.Mode),
                        ["amplitude"] = noise.NodeState.Amplitude,
                        ["every"] = noise.NodeState.Every,
                        ["components"] = noise.NodeState.Components is null ? Array.Empty<int>() : noise.NodeState.Components.ToArray(),
                        ["distribution"] = noise.NodeState.Distribution == GraphLatticeNoiseDistribution.Gaussian ? "gaussian" : "uniform",
                        ["clampLoad"] = noise.NodeState.ClampLoad,
                    },
                    ["edgeCost"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["enabled"] = noise.EdgeCost.Enabled,
                        ["amplitude"] = noise.EdgeCost.Amplitude,
                        ["every"] = noise.EdgeCost.Every,
                        ["multiplicative"] = noise.EdgeCost.Multiplicative,
                        ["distribution"] = noise.EdgeCost.Distribution == GraphLatticeNoiseDistribution.Gaussian ? "gaussian" : "uniform",
                    },
                    ["spatialCorrelation"] = new SortedDictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["enabled"] = noise.SpatialCorrelation.Enabled,
                        ["kind"] = "graph-diffusion",
                        ["correlationLength"] = noise.SpatialCorrelation.CorrelationLength,
                    },
                };
            }
            string json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
            SimResultFile.WriteAtomic(path, stream =>
            {
                using StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
                writer.Write(json);
                writer.Write('\n');
            });
        }

        private static string NodeNoiseModeText(GraphLatticeNodeNoiseMode mode) => mode switch
        {
            GraphLatticeNodeNoiseMode.Initial => "initial",
            GraphLatticeNodeNoiseMode.PerStep => "perStep",
            GraphLatticeNodeNoiseMode.InitialAndPerStep => "initial+perStep",
            _ => "none",
        };

        private static SortedDictionary<string, double> ToSorted(IReadOnlyDictionary<string, double> values)
        {
            SortedDictionary<string, double> result = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, double> pair in values) result[pair.Key] = pair.Value;
            return result;
        }

        /// <summary>
        /// Resolves the configured output directory and requires it to lie inside the output root.
        /// </summary>
        /// <param name="outputRoot">Output root.</param>
        /// <param name="relative">Relative directory from the configuration.</param>
        /// <returns>The full directory path.</returns>
        /// <exception cref="SimConfigException">The resolved path escapes the root.</exception>
        public static string ResolveOutputDirectory(string outputRoot, string relative)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputRoot));
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, relative)));
            bool inside = full.Length > root.Length
                && full.StartsWith(root, StringComparison.Ordinal)
                && (full[root.Length] == Path.DirectorySeparatorChar || full[root.Length] == Path.AltDirectorySeparatorChar);
            if (!inside) throw new SimConfigException("'outputDir' resolves outside the output root.");
            return full;
        }

        /// <summary>Resolves a pair force law by label.</summary>
        /// <param name="label">Law label.</param>
        /// <param name="lawLookup">Callback for labels that are not built in. May be null.</param>
        /// <returns>The law.</returns>
        /// <exception cref="SimConfigException">The label is unknown or its text is invalid.</exception>
        public static IPairLaw ResolveLaw(string label, Func<string, string?>? lawLookup)
        {
            switch (label)
            {
                case "Newtonian gravity": return new NewtonianGravity();
                case "Coulomb": return new Coulomb();
            }
            string? text = lawLookup?.Invoke(label);
            if (text is null) throw new SimConfigException($"Unknown law label '{label}'.");
            return ExpressionPairLaw.Parse(label, text);
        }

        private static SimResultTable BuildTable(int dimensions, List<NBodyDiagnostics> diagnostics)
        {
            List<string> columns = new List<string> { "step", "time", "kinetic", "potential", "total" };
            for (int d = 0; d < dimensions; d++) columns.Add("momentum_" + d);

            List<double[]> rows = new List<double[]>(diagnostics.Count);
            foreach (NBodyDiagnostics diag in diagnostics)
            {
                double[] row = new double[columns.Count];
                row[0] = diag.Step;
                row[1] = diag.Time;
                row[2] = diag.Kinetic;
                row[3] = diag.Potential;
                row[4] = diag.Total;
                for (int d = 0; d < dimensions; d++) row[5 + d] = diag.Momentum[d];
                rows.Add(row);
            }
            return new SimResultTable(columns, rows);
        }
    }
}
