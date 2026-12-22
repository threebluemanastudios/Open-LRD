using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.PhysicsSim.Headless
{
    /// <summary>Thrown when a run configuration is missing, malformed, or outside the allowed limits.</summary>
    public sealed class SimConfigException : Exception
    {
        /// <summary>Creates an exception with a message that names the failing field.</summary>
        /// <param name="message">Description of the problem.</param>
        public SimConfigException(string message) : base(message) { }
    }

    /// <summary>Size and count limits for headless runs.</summary>
    public static class SimLimits
    {
        /// <summary>Maximum number of particles per run.</summary>
        public const int MaxParticles = 100_000;

        /// <summary>Maximum number of graph-lattice nodes per run.</summary>
        public const int MaxGraphNodes = 100_000;

        /// <summary>Maximum number of integration steps per run.</summary>
        public const long MaxSteps = 10_000_000;

        /// <summary>Maximum dimension of the particle space.</summary>
        public const int MaxDimensions = 16;

        /// <summary>Maximum output size estimate per run, in bytes.</summary>
        public const long MaxOutputBytes = 1L << 30;

        /// <summary>Maximum size of a configuration file, in bytes.</summary>
        public const long MaxConfigBytes = 1L << 20;

        /// <summary>Upper bound on the bytes one value takes in CSV (sign, 17 digits, exponent, separator).</summary>
        public const int CsvBytesPerValue = 24;

        /// <summary>Accepted run name pattern.</summary>
        public static readonly Regex RunNamePattern = new Regex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant);
    }

    /// <summary>Raw JSON shape of a run configuration. Use <see cref="SimConfig.Parse"/> to validate it.</summary>
    public sealed class SimConfigDto
    {
        /// <summary>Simulation module: "nbody" or "graphlattice".</summary>
        public string? Module { get; set; }

        /// <summary>Dimension of the particle space (nbody) or node vector dimension (graphlattice).</summary>
        public int? Dimensions { get; set; }

        /// <summary>Time step. Must be finite and positive.</summary>
        public double? Dt { get; set; }

        /// <summary>Number of integration steps.</summary>
        public long? Steps { get; set; }

        /// <summary>Seed for the run's random generator. Required.</summary>
        public ulong? Seed { get; set; }

        /// <summary>Output directory, relative to the output root.</summary>
        public string? OutputDir { get; set; }

        /// <summary>Run name, used as the result file name.</summary>
        public string? RunName { get; set; }

        /// <summary>Result format: "csv" or "bin".</summary>
        public string? Format { get; set; }

        /// <summary>Record diagnostics every this many steps. Defaults to 1.</summary>
        public int? DiagnosticsEvery { get; set; }

        /// <summary>Softening length (nbody only). Defaults to 0.</summary>
        public double? Softening { get; set; }

        /// <summary>Law labels by role. nbody uses only "pairForce"; graphlattice uses "wave" and "routingCost".</summary>
        public Dictionary<string, string>? Laws { get; set; }

        /// <summary>Parameter overrides by law role for graphlattice runs, for example {"wave": {"rate": 0.5}}.</summary>
        public Dictionary<string, Dictionary<string, double>>? LawParameters { get; set; }

        /// <summary>Graph-lattice topology specification (graphlattice only).</summary>
        public GraphLatticeTopologyDto? Topology { get; set; }

        /// <summary>Graph-lattice options and optional initial states (graphlattice only).</summary>
        public GraphLatticeSettingsDto? Lattice { get; set; }

        /// <summary>Optional snapshot/replay settings (graphlattice only).</summary>
        public GraphLatticeSnapshotSettingsDto? Snapshots { get; set; }

        /// <summary>Optional deterministic noise injection settings (graphlattice only).</summary>
        public GraphLatticeNoiseDto? Noise { get; set; }

        /// <summary>Optional emergence analysis/classification thresholds (graphlattice only).</summary>
        public GraphLatticeEmergenceDto? Emergence { get; set; }

        /// <summary>Initial particles (nbody only).</summary>
        public List<ParticleDto>? Particles { get; set; }

        /// <summary>Graph store directory, relative to the output root. Optional. When set, laws are read from and the run is recorded to this store.</summary>
        public string? GraphDir { get; set; }
    }

    /// <summary>One particle in an nbody run configuration.</summary>
    public sealed class ParticleDto
    {
        /// <summary>Particle mass. Must be finite and positive.</summary>
        public double? Mass { get; set; }

        /// <summary>Initial position. Length must equal the run dimension.</summary>
        public double[]? Position { get; set; }

        /// <summary>Initial velocity. Length must equal the run dimension.</summary>
        public double[]? Velocity { get; set; }
    }

    /// <summary>Graph-lattice topology selection in a run configuration.</summary>
    public sealed class GraphLatticeTopologyDto
    {
        /// <summary>Topology kind: "chain", "ring", "square", "triangular", "cubic", "octahedron", "dodecahedron", "icosahedron", "random-geometric", "poisson-disc", or "explicit".</summary>
        public string? Kind { get; set; }

        /// <summary>Node count for chain, ring, random-geometric, or explicit topologies.</summary>
        public int? Nodes { get; set; }

        /// <summary>Row count for square, triangular, or cubic lattices.</summary>
        public int? Rows { get; set; }

        /// <summary>Column count for square, triangular, or cubic lattices.</summary>
        public int? Columns { get; set; }

        /// <summary>Depth/layer count for a 3D cubic lattice.</summary>
        public int? Depth { get; set; }

        /// <summary>Geodesic subdivision frequency for octahedron or icosahedron. Defaults to 1 (exact skeleton).</summary>
        public int? Frequency { get; set; }

        /// <summary>True for periodic wrap-around on a square lattice.</summary>
        public bool? Periodic { get; set; }

        /// <summary>Connection radius for random-geometric, or minimum point spacing for poisson-disc.</summary>
        public double? Radius { get; set; }

        /// <summary>Optional connection radius for poisson-disc; defaults to 1.8 * radius.</summary>
        public double? ConnectionRadius { get; set; }

        /// <summary>Layout dimension for random-geometric or poisson-disc topology. Defaults to 2.</summary>
        public int? LayoutDimensions { get; set; }

        /// <summary>True to connect disconnected random-geometric components. Defaults to true.</summary>
        public bool? EnsureConnected { get; set; }

        /// <summary>Base edge weight. Defaults to 1.</summary>
        public double? Weight { get; set; }

        /// <summary>Explicit edges for the "explicit" topology kind.</summary>
        public List<GraphLatticeEdgeDto>? Edges { get; set; }
    }

    /// <summary>One explicit graph-lattice edge.</summary>
    public sealed class GraphLatticeEdgeDto
    {
        /// <summary>First endpoint node index.</summary>
        public int? A { get; set; }

        /// <summary>Second endpoint node index.</summary>
        public int? B { get; set; }

        /// <summary>Optional positive base weight. Defaults to 1.</summary>
        public double? Weight { get; set; }
    }

    /// <summary>Deterministic noise injection settings for graph-lattice runs.</summary>
    public sealed class GraphLatticeNoiseDto
    {
        /// <summary>Initial ticks during which scheduled noise injection is muted. Defaults to 0.</summary>
        public int? WarmupSteps { get; set; }

        /// <summary>Ramp length in ticks from zero to full noise amplitude. Defaults to 0.</summary>
        public int? RampSteps { get; set; }

        /// <summary>Node-state noise settings.</summary>
        public GraphLatticeNodeStateNoiseDto? NodeState { get; set; }

        /// <summary>Immediate edge/route-cost noise settings.</summary>
        public GraphLatticeEdgeCostNoiseDto? EdgeCost { get; set; }

        /// <summary>Spatial correlation settings.</summary>
        public GraphLatticeSpatialCorrelationDto? SpatialCorrelation { get; set; }
    }

    /// <summary>Node-state noise settings DTO.</summary>
    public sealed class GraphLatticeNodeStateNoiseDto
    {
        /// <summary>Enable node-state noise. Defaults to true when the section is present.</summary>
        public bool? Enabled { get; set; }

        /// <summary>Injection mode: "none", "initial", "perStep", or "initial+perStep". Defaults to "perStep".</summary>
        public string? Mode { get; set; }

        /// <summary>Noise amplitude. Defaults to 0.</summary>
        public double? Amplitude { get; set; }

        /// <summary>Per-step injection interval. Defaults to 1.</summary>
        public int? Every { get; set; }

        /// <summary>Optional component indices to perturb; omitted applies to all components.</summary>
        public List<int>? Components { get; set; }

        /// <summary>Distribution: "uniform" (default) or "gaussian".</summary>
        public string? Distribution { get; set; }

        /// <summary>Clamp signed load into [-1, 1] after injection. Defaults to true.</summary>
        public bool? ClampLoad { get; set; }
    }

    /// <summary>Edge/route-cost noise settings DTO.</summary>
    public sealed class GraphLatticeEdgeCostNoiseDto
    {
        /// <summary>Enable edge-cost noise. Defaults to true when the section is present.</summary>
        public bool? Enabled { get; set; }

        /// <summary>Noise amplitude. Defaults to 0.</summary>
        public double? Amplitude { get; set; }

        /// <summary>Injection interval. Defaults to 1.</summary>
        public int? Every { get; set; }

        /// <summary>True for multiplicative perturbation (default); false for additive.</summary>
        public bool? Multiplicative { get; set; }

        /// <summary>Distribution: "uniform" (default) or "gaussian".</summary>
        public string? Distribution { get; set; }
    }

    /// <summary>Spatial correlation settings DTO.</summary>
    public sealed class GraphLatticeSpatialCorrelationDto
    {
        /// <summary>Enable spatially correlated noise. Defaults to true when the section is present.</summary>
        public bool? Enabled { get; set; }

        /// <summary>Correlation kind: "graph-diffusion" (default).</summary>
        public string? Kind { get; set; }

        /// <summary>Correlation length in graph-diffusion smoothing steps. Defaults to 1.</summary>
        public double? CorrelationLength { get; set; }
    }

    /// <summary>Emergence analysis/classification thresholds for graph-lattice runs.</summary>
    public sealed class GraphLatticeEmergenceDto
    {
        /// <summary>Named experiment profile. Defaults to "noise-mesh-emergence".</summary>
        public string? Profile { get; set; }

        /// <summary>Absolute saturation threshold for active cluster membership. Defaults to 0.25.</summary>
        public double? ClusterThreshold { get; set; }

        /// <summary>Minimum node count of a qualifying cluster. Defaults to 3.</summary>
        public int? ClusterMinSize { get; set; }

        /// <summary>Consecutive steps a qualifying cluster must persist. Defaults to 5.</summary>
        public int? ClusterPersistenceSteps { get; set; }

        /// <summary>Minimum centroid speed for a traveling front, layout units per time. Defaults to 0.02.</summary>
        public double? FrontSpeedThreshold { get; set; }

        /// <summary>Minimum directional coherence of centroid motion, in [0, 1]. Defaults to 0.5.</summary>
        public double? FrontDirectionalityThreshold { get; set; }

        /// <summary>Consecutive steps above speed threshold required for a persistent front. Defaults to 4.</summary>
        public int? FrontPersistenceSteps { get; set; }

        /// <summary>Minimum fraction of non-DC spectral power in the dominant period pair. Defaults to 0.5.</summary>
        public double? CycleMinSpectralFraction { get; set; }

        /// <summary>Minimum normalized autocorrelation at the dominant period, in [0, 1]. Defaults to 0.4.</summary>
        public double? CycleMinAutocorrelation { get; set; }

        /// <summary>Minimum dominant period in steps. Defaults to 4.</summary>
        public int? CycleMinPeriodSteps { get; set; }

        /// <summary>Minimum observed cycles in the run window. Defaults to 2.</summary>
        public double? CycleMinCycles { get; set; }

        /// <summary>Number of initial steps used to estimate the noise baseline. Defaults to 10.</summary>
        public int? BaselineSteps { get; set; }

        /// <summary>Early precursor threshold in baseline standard deviations. Defaults to 2.</summary>
        public double? PrecursorSigma { get; set; }

        /// <summary>Early precursor threshold as a fraction of the maximum order-parameter rise. Defaults to 0.2.</summary>
        public double? PrecursorFraction { get; set; }
    }

    /// <summary>Headless snapshot/replay output settings for graph-lattice runs.</summary>
    public sealed class GraphLatticeSnapshotSettingsDto
    {
        /// <summary>Write a snapshot every this many ticks (at least 1). Omitting the section disables snapshots.</summary>
        public int? Every { get; set; }
    }

    /// <summary>Graph-lattice options and optional explicit initial states.</summary>
    public sealed class GraphLatticeSettingsDto
    {
        /// <summary>Canonical scalar load component index. Defaults to the last component.</summary>
        public int? CanonicalLoadChannel { get; set; }

        /// <summary>Lower routing-cost clamp, strictly positive. Defaults to 0.1.</summary>
        public double? CMin { get; set; }

        /// <summary>Upper routing-cost clamp. Defaults to 10.</summary>
        public double? CMax { get; set; }

        /// <summary>Maximum overflow cascade hops. Defaults to 8.</summary>
        public int? MaxCascadeHops { get; set; }

        /// <summary>Cost-update timing: "preWave" (default) or "postWave".</summary>
        public string? CostTiming { get; set; }

        /// <summary>True (default) for splash propagation; false for inert ballast on the canonical channel.</summary>
        public bool? SplashPropagation { get; set; }

        /// <summary>Per-component half-width for seeded initial states. Defaults to 0.1 / dimensions.</summary>
        public double? InitialAmplitude { get; set; }

        /// <summary>Active-node threshold. Defaults to 1e-12.</summary>
        public double? ActiveThreshold { get; set; }

        /// <summary>
        /// Optional positive per-component magnitude bound for non-canonical components. Clamped excess moves into
        /// the canonical load channel, conserving total load. Omit for the default signed-sum-only contract.
        /// </summary>
        public double? ComponentBound { get; set; }

        /// <summary>
        /// Node count at or above which the wave application pass runs in parallel. Results are bit-identical to the
        /// serial path. Defaults to 8192.
        /// </summary>
        public int? ParallelWaveThreshold { get; set; }

        /// <summary>Optional dynamic shortcut-edge injection settings.</summary>
        public GraphLatticeRewiringDto? Rewiring { get; set; }

        /// <summary>Optional explicit per-node initial state vectors; each signed load must lie in [-1, 1].</summary>
        public List<double[]>? InitialState { get; set; }
    }

    /// <summary>Dynamic shortcut-edge injection settings for graph-lattice runs.</summary>
    public sealed class GraphLatticeRewiringDto
    {
        /// <summary>Enable dynamic shortcut edges. Defaults to true when the section is present.</summary>
        public bool? Enabled { get; set; }

        /// <summary>Rewiring pass interval in ticks. Defaults to 10.</summary>
        public int? Every { get; set; }

        /// <summary>Maximum shortcut edges added per pass. Defaults to 1.</summary>
        public int? AddPerPass { get; set; }

        /// <summary>Total cap on shortcut edges for the run. Defaults to 64.</summary>
        public int? MaxAddedEdges { get; set; }

        /// <summary>Positive base weight for each shortcut edge. Defaults to 1.</summary>
        public double? ShortcutWeight { get; set; }

        /// <summary>Optional shortcut-selection mode: "uniform", "cluster", or "spread". Omit to use law affinities.</summary>
        public string? Correlation { get; set; }

        /// <summary>Weight of the local net force magnitude in endpoint selection. Defaults to 1.</summary>
        public double? ForceWeight { get; set; }

        /// <summary>Weight of the local energy density in endpoint selection. Defaults to 1.</summary>
        public double? EnergyWeight { get; set; }

        /// <summary>Flux activity threshold below which a shortcut is pruned. Zero disables flux pruning.</summary>
        public double? PruneThreshold { get; set; }

        /// <summary>Maximum shortcut age in ticks before pruning. Zero disables age pruning.</summary>
        public int? MaxAgeTicks { get; set; }
    }

    /// <summary>A validated, immutable run configuration.</summary>
    public sealed class SimConfig
    {
        /// <summary>Module name: "nbody" or "graphlattice".</summary>
        public string Module { get; }

        /// <summary>Particle space dimension (nbody) or node component dimension (graphlattice).</summary>
        public int Dimensions { get; }

        /// <summary>Time step.</summary>
        public double Dt { get; }

        /// <summary>Number of steps.</summary>
        public long Steps { get; }

        /// <summary>Run seed.</summary>
        public ulong Seed { get; }

        /// <summary>Output directory relative to the output root.</summary>
        public string OutputDir { get; }

        /// <summary>Run name.</summary>
        public string RunName { get; }

        /// <summary>Result format: "csv" or "bin".</summary>
        public string Format { get; }

        /// <summary>Diagnostics interval in steps.</summary>
        public int DiagnosticsEvery { get; }

        /// <summary>Softening length (nbody only; zero for graphlattice).</summary>
        public double Softening { get; }

        /// <summary>Label of the pair force law (nbody only; empty for graphlattice).</summary>
        public string PairForceLabel { get; }

        /// <summary>Validated particles (empty for graphlattice).</summary>
        public IReadOnlyList<ParticleDto> Particles { get; }

        /// <summary>Graph store directory relative to the output root, or null when the run does not use the graph.</summary>
        public string? GraphDir { get; }

        /// <summary>Validated graph-lattice settings, or null for nbody runs.</summary>
        public GraphLatticeRunConfig? GraphLattice { get; }

        private SimConfig(string module, int dimensions, double dt, long steps, ulong seed, string outputDir,
            string runName, string format, int diagnosticsEvery, double softening, string pairForceLabel,
            IReadOnlyList<ParticleDto> particles, string? graphDir, GraphLatticeRunConfig? graphLattice)
        {
            GraphDir = graphDir;
            Module = module;
            Dimensions = dimensions;
            Dt = dt;
            Steps = steps;
            Seed = seed;
            OutputDir = outputDir;
            RunName = runName;
            Format = format;
            DiagnosticsEvery = diagnosticsEvery;
            Softening = softening;
            PairForceLabel = pairForceLabel;
            Particles = particles;
            GraphLattice = graphLattice;
        }

        /// <summary>
        /// Parses and validates a JSON run configuration. Unknown fields are rejected.
        /// </summary>
        /// <param name="json">JSON text.</param>
        /// <returns>The validated configuration.</returns>
        /// <exception cref="SimConfigException">The JSON is malformed or any field is invalid.</exception>
        public static SimConfig Parse(string json)
        {
            if (json is null) throw new SimConfigException("Configuration is null.");
            SimConfigDto dto;
            try
            {
                JsonSerializerOptions options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                };
                dto = JsonSerializer.Deserialize<SimConfigDto>(json, options)
                    ?? throw new SimConfigException("Configuration is empty.");
            }
            catch (JsonException ex)
            {
                throw new SimConfigException("Malformed configuration: " + ex.Message);
            }
            return FromDto(dto);
        }

        /// <summary>Validates a parsed DTO.</summary>
        /// <param name="dto">Raw configuration.</param>
        /// <returns>The validated configuration.</returns>
        /// <exception cref="SimConfigException">A field is missing or invalid.</exception>
        public static SimConfig FromDto(SimConfigDto dto)
        {
            if (dto is null) throw new SimConfigException("Configuration is null.");

            string module = dto.Module ?? throw new SimConfigException("Missing 'module'.");
            if (module != "nbody" && module != "graphlattice")
                throw new SimConfigException($"Unknown module '{module}'. Supported: nbody, graphlattice.");

            int dimensions = dto.Dimensions ?? throw new SimConfigException("Missing 'dimensions'.");
            if (dimensions < 1 || dimensions > SimLimits.MaxDimensions)
                throw new SimConfigException($"'dimensions' must be between 1 and {SimLimits.MaxDimensions}.");

            double dt = dto.Dt ?? throw new SimConfigException("Missing 'dt'.");
            if (!double.IsFinite(dt) || dt <= 0) throw new SimConfigException("'dt' must be finite and positive.");

            long steps = dto.Steps ?? throw new SimConfigException("Missing 'steps'.");
            if (steps < 1 || steps > SimLimits.MaxSteps)
                throw new SimConfigException($"'steps' must be between 1 and {SimLimits.MaxSteps}.");

            ulong seed = dto.Seed ?? throw new SimConfigException("Missing 'seed'.");

            string outputDir = dto.OutputDir ?? throw new SimConfigException("Missing 'outputDir'.");
            if (string.IsNullOrWhiteSpace(outputDir) || Path.IsPathRooted(outputDir))
                throw new SimConfigException("'outputDir' must be a non-empty relative path.");

            string runName = dto.RunName ?? throw new SimConfigException("Missing 'runName'.");
            if (!SimLimits.RunNamePattern.IsMatch(runName))
                throw new SimConfigException("'runName' must match [A-Za-z0-9_-]{1,64}.");

            string format = dto.Format ?? "csv";
            if (format != "csv" && format != "bin")
                throw new SimConfigException("'format' must be 'csv' or 'bin'.");

            int diagnosticsEvery = dto.DiagnosticsEvery ?? 1;
            if (diagnosticsEvery < 1 || diagnosticsEvery > steps)
                throw new SimConfigException("'diagnosticsEvery' must be between 1 and 'steps'.");

            if (module == "graphlattice")
            {
                return BuildGraphLatticeConfig(dto, dimensions, dt, steps, seed, outputDir, runName, format, diagnosticsEvery);
            }

            if (dto.Topology is not null || dto.Lattice is not null || dto.LawParameters is not null || dto.Snapshots is not null ||
                dto.Noise is not null || dto.Emergence is not null)
                throw new SimConfigException("'topology', 'lattice', 'lawParameters', 'snapshots', 'noise', and 'emergence' are only valid for module 'graphlattice'.");

            double softening = dto.Softening ?? 0.0;
            if (!double.IsFinite(softening) || softening < 0)
                throw new SimConfigException("'softening' must be finite and non-negative.");

            if (dto.Laws is null || !dto.Laws.TryGetValue("pairForce", out string? pairForce) || string.IsNullOrWhiteSpace(pairForce))
                throw new SimConfigException("Missing law label 'laws.pairForce'.");
            if (dto.Laws.Keys.Any(k => k != "pairForce"))
                throw new SimConfigException("Unknown law role. Only 'pairForce' is supported.");

            List<ParticleDto> particles = dto.Particles ?? throw new SimConfigException("Missing 'particles'.");
            if (particles.Count < 1 || particles.Count > SimLimits.MaxParticles)
                throw new SimConfigException($"'particles' must contain between 1 and {SimLimits.MaxParticles} entries.");

            for (int i = 0; i < particles.Count; i++)
            {
                ParticleDto p = particles[i];
                if (p.Mass is not double mass || !double.IsFinite(mass) || mass <= 0)
                    throw new SimConfigException($"particles[{i}].mass must be finite and positive.");
                if (p.Position is null || p.Position.Length != dimensions)
                    throw new SimConfigException($"particles[{i}].position must have {dimensions} values.");
                if (p.Velocity is null || p.Velocity.Length != dimensions)
                    throw new SimConfigException($"particles[{i}].velocity must have {dimensions} values.");
                if (p.Position.Any(v => !double.IsFinite(v)) || p.Velocity.Any(v => !double.IsFinite(v)))
                    throw new SimConfigException($"particles[{i}] has a non-finite value.");
            }

            long rows = steps / diagnosticsEvery + 2;
            long columns = 5 + dimensions;
            long estimate = rows * columns * SimLimits.CsvBytesPerValue;
            if (estimate > SimLimits.MaxOutputBytes)
                throw new SimConfigException("Estimated output exceeds the 1 GiB limit. Increase 'diagnosticsEvery' or reduce 'steps'.");

            string? graphDir = ValidateGraphDir(dto.GraphDir, outputDir);

            return new SimConfig(module, dimensions, dt, steps, seed, outputDir, runName, format,
                diagnosticsEvery, softening, pairForce, particles.AsReadOnly(), graphDir, null);
        }

        private static SimConfig BuildGraphLatticeConfig(SimConfigDto dto, int dimensions, double dt, long steps, ulong seed,
            string outputDir, string runName, string format, int diagnosticsEvery)
        {
            if (dto.Particles is not null)
                throw new SimConfigException("'particles' is not supported for module 'graphlattice'.");
            if (dto.Softening.HasValue)
                throw new SimConfigException("'softening' is not supported for module 'graphlattice'.");

            GraphLatticeTopology topology = ParseTopology(dto.Topology, seed, out string topologyKind);

            GraphLatticeSettingsDto? settings = dto.Lattice;
            int canonicalLoadChannel = settings?.CanonicalLoadChannel ?? (dimensions - 1);
            if (canonicalLoadChannel < 0 || canonicalLoadChannel >= dimensions)
                throw new SimConfigException($"'lattice.canonicalLoadChannel' must be between 0 and {dimensions - 1}.");

            double cMin = settings?.CMin ?? 0.1;
            if (!double.IsFinite(cMin) || cMin <= 0.0)
                throw new SimConfigException("'lattice.cMin' must be finite and positive.");
            double cMax = settings?.CMax ?? 10.0;
            if (!double.IsFinite(cMax) || cMax < cMin)
                throw new SimConfigException("'lattice.cMax' must be finite and at least 'lattice.cMin'.");
            if (cMin < 1e-150 || cMax > 1e150)
                throw new SimConfigException("'lattice.cMin' and 'lattice.cMax' must lie within [1e-150, 1e150].");
            int maxCascadeHops = settings?.MaxCascadeHops ?? 8;
            if (maxCascadeHops < 1 || maxCascadeHops > 10_000)
                throw new SimConfigException("'lattice.maxCascadeHops' must be between 1 and 10000.");
            string timingText = settings?.CostTiming ?? "preWave";
            GraphLatticeCostTiming timing;
            if (timingText == "preWave") timing = GraphLatticeCostTiming.PreWave;
            else if (timingText == "postWave") timing = GraphLatticeCostTiming.PostWave;
            else throw new SimConfigException("'lattice.costTiming' must be 'preWave' or 'postWave'.");
            bool splash = settings?.SplashPropagation ?? true;
            double activeThreshold = settings?.ActiveThreshold ?? 1e-12;
            if (!double.IsFinite(activeThreshold) || activeThreshold < 0.0)
                throw new SimConfigException("'lattice.activeThreshold' must be finite and non-negative.");
            double? componentBound = settings?.ComponentBound;
            if (componentBound.HasValue && (!double.IsFinite(componentBound.Value) || componentBound.Value <= 0.0))
                throw new SimConfigException("'lattice.componentBound' must be finite and positive when set.");
            int parallelWaveThreshold = settings?.ParallelWaveThreshold ?? 8192;
            if (parallelWaveThreshold < 0)
                throw new SimConfigException("'lattice.parallelWaveThreshold' must be non-negative.");
            GraphLatticeRewiringOptions? rewiring = ParseRewiring(settings?.Rewiring, topology.EdgeCount, seed);
            double initialAmplitude = settings?.InitialAmplitude ?? (0.1 / dimensions);
            if (!double.IsFinite(initialAmplitude) || initialAmplitude < 0.0 || initialAmplitude * dimensions > 1.0)
                throw new SimConfigException("'lattice.initialAmplitude' must be finite, non-negative, and at most 1 / dimensions.");

            GraphLatticeNoiseOptions? noise = ParseNoise(dto.Noise, dimensions, seed);
            GraphLatticeEmergenceOptions emergence = ParseEmergence(dto.Emergence);
            GraphLatticeOptions options = new GraphLatticeOptions
            {
                CanonicalLoadChannel = canonicalLoadChannel,
                CMin = cMin,
                CMax = cMax,
                MaxCascadeHops = maxCascadeHops,
                CostTiming = timing,
                SplashPropagation = splash,
                ActiveThreshold = activeThreshold,
                Noise = noise,
                ComponentBound = componentBound,
                ParallelWaveThreshold = parallelWaveThreshold,
                Rewiring = rewiring,
            };

            if (dto.Laws is null) throw new SimConfigException("Missing 'laws'.");
            foreach (string role in dto.Laws.Keys)
            {
                if (role != "wave" && role != "routingCost")
                    throw new SimConfigException($"Unknown law role '{role}'. Supported for graphlattice: wave, routingCost.");
            }
            if (!dto.Laws.TryGetValue("wave", out string? waveName) || string.IsNullOrWhiteSpace(waveName))
                throw new SimConfigException("Missing law label 'laws.wave'.");
            if (!dto.Laws.TryGetValue("routingCost", out string? costName) || string.IsNullOrWhiteSpace(costName))
                throw new SimConfigException("Missing law label 'laws.routingCost'.");

            Dictionary<string, double>? waveOverrides = null;
            Dictionary<string, double>? costOverrides = null;
            if (dto.LawParameters is not null)
            {
                foreach (string role in dto.LawParameters.Keys)
                {
                    if (role != "wave" && role != "routingCost")
                        throw new SimConfigException($"Unknown law parameter role '{role}'. Supported: wave, routingCost.");
                }
                if (dto.LawParameters.TryGetValue("wave", out Dictionary<string, double>? waveValues) && waveValues is not null)
                    waveOverrides = waveValues;
                if (dto.LawParameters.TryGetValue("routingCost", out Dictionary<string, double>? costValues) && costValues is not null)
                    costOverrides = costValues;
            }

            IWaveLaw wave;
            IRoutingCostLaw cost;
            try
            {
                wave = WaveLawRegistry.Default.Create(waveName, waveOverrides);
                cost = RoutingCostLawRegistry.Default.Create(costName, costOverrides);
                if (wave is IDimensionValidatedLaw waveValidation) waveValidation.ValidateDimension(dimensions);
                if (cost is IDimensionValidatedLaw costValidation) costValidation.ValidateDimension(dimensions);
            }
            catch (SimConfigException) { throw; }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                throw new SimConfigException(ex.Message);
            }

            IReadOnlyList<double[]>? initialState = null;
            if (settings?.InitialState is List<double[]> stateList)
            {
                if (stateList.Count != topology.NodeCount)
                    throw new SimConfigException($"'lattice.initialState' must contain {topology.NodeCount} node vectors.");
                double[][] copy = new double[stateList.Count][];
                for (int node = 0; node < stateList.Count; node++)
                {
                    double[]? values = stateList[node];
                    if (values is null || values.Length != dimensions)
                        throw new SimConfigException($"lattice.initialState[{node}] must have {dimensions} values.");
                    double load = 0.0;
                    for (int c = 0; c < dimensions; c++)
                    {
                        if (!double.IsFinite(values[c]))
                            throw new SimConfigException($"lattice.initialState[{node}] has a non-finite value.");
                        load += values[c];
                    }
                    if (!double.IsFinite(load) || load < -1.0 || load > 1.0)
                        throw new SimConfigException($"lattice.initialState[{node}] signed load must lie in [-1, 1].");
                    copy[node] = (double[])values.Clone();
                }
                initialState = Array.AsReadOnly(copy);
            }

            int snapshotEvery = 0;
            if (dto.Snapshots is not null)
            {
                if (dto.Snapshots.Every is not int every || every < 1 || every > steps)
                    throw new SimConfigException("'snapshots.every' must be between 1 and 'steps'.");
                snapshotEvery = every;
            }

            // Validate the configured time step against the active wave law's CFL bound using the same initial
            // state the headless runner will use.
            try
            {
                GraphLatticeSystem stabilityProbe = new GraphLatticeSystem(topology, dimensions, wave, cost, options);
                if (initialState is not null)
                {
                    for (int node = 0; node < initialState.Count; node++)
                        stabilityProbe.SetNodeState(node, new VecN(initialState[node]));
                }
                else
                {
                    SeededRandom random = new SeededRandom(seed);
                    for (int node = 0; node < topology.NodeCount; node++)
                    {
                        VecN state = new VecN(dimensions);
                        for (int c = 0; c < dimensions; c++)
                            state[c] = (2.0 * random.NextDouble() - 1.0) * initialAmplitude;
                        stabilityProbe.SetNodeState(node, state);
                    }
                }
                stabilityProbe.ValidateStability(dt);
            }
            catch (SimulationException ex)
            {
                throw new SimConfigException("'dt' violates the wave stability bound: " + ex.Message);
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                throw new SimConfigException(ex.Message);
            }

            long rows = steps / diagnosticsEvery + 2;
            const long columns = 13;
            long estimate = rows * columns * SimLimits.CsvBytesPerValue;
            if (estimate > SimLimits.MaxOutputBytes)
                throw new SimConfigException("Estimated output exceeds the 1 GiB limit. Increase 'diagnosticsEvery' or reduce 'steps'.");

            string? graphDir = ValidateGraphDir(dto.GraphDir, outputDir);
            string hash = GraphLatticeRunConfig.ComputeConfigHash(topologyKind, topology, dimensions, dt, steps, seed,
                diagnosticsEvery, snapshotEvery, waveName, wave.Parameters, costName, cost.Parameters, options, emergence,
                initialAmplitude, initialState);
            GraphLatticeRunConfig latticeConfig = new GraphLatticeRunConfig(topologyKind, topology, dimensions, waveName,
                wave.Parameters, costName, cost.Parameters, options, emergence, initialAmplitude, initialState, snapshotEvery, hash);
            return new SimConfig("graphlattice", dimensions, dt, steps, seed, outputDir, runName, format, diagnosticsEvery,
                0.0, string.Empty, Array.Empty<ParticleDto>(), graphDir, latticeConfig);
        }

        private static GraphLatticeTopology ParseTopology(GraphLatticeTopologyDto? dto, ulong seed, out string kind)
        {
            if (dto is null) throw new SimConfigException("Missing 'topology'.");
            if (string.IsNullOrWhiteSpace(dto.Kind)) throw new SimConfigException("Missing 'topology.kind'.");
            kind = dto.Kind;
            double weight = dto.Weight ?? 1.0;
            if (!double.IsFinite(weight) || weight <= 0.0)
                throw new SimConfigException("'topology.weight' must be finite and positive.");

            try
            {
                switch (kind)
                {
                    case "chain":
                        return GraphLatticeTopology.Chain(RequireNodeCount(dto.Nodes), weight);
                    case "ring":
                        return GraphLatticeTopology.Ring(RequireNodeCount(dto.Nodes), weight);
                    case "square":
                    {
                        if (dto.Rows is not int rows || dto.Columns is not int columns)
                            throw new SimConfigException("'topology.rows' and 'topology.columns' are required for a square topology.");
                        if (rows < 2 || columns < 2)
                            throw new SimConfigException("Square topology rows and columns must be at least 2.");
                        if ((long)rows * columns > SimLimits.MaxGraphNodes)
                            throw new SimConfigException($"Square topology exceeds {SimLimits.MaxGraphNodes} nodes.");
                        return GraphLatticeTopology.SquareLattice(rows, columns, dto.Periodic ?? false, weight);
                    }
                    case "triangular":
                    {
                        if (dto.Rows is not int rows || dto.Columns is not int columns)
                            throw new SimConfigException("'topology.rows' and 'topology.columns' are required for a triangular topology.");
                        ValidateGridSize(rows, columns, "Triangular");
                        return GraphLatticeTopology.Triangular(rows, columns, dto.Periodic ?? false, weight);
                    }
                    case "cubic":
                    {
                        if (dto.Rows is not int rows || dto.Columns is not int columns || dto.Depth is not int depth)
                            throw new SimConfigException("'topology.rows', 'topology.columns', and 'topology.depth' are required for a cubic topology.");
                        if (rows < 2 || columns < 2 || depth < 2)
                            throw new SimConfigException("Cubic topology rows, columns, and depth must be at least 2.");
                        if ((long)rows * columns * depth > SimLimits.MaxGraphNodes)
                            throw new SimConfigException($"Cubic topology exceeds {SimLimits.MaxGraphNodes} nodes.");
                        return GraphLatticeTopology.Cubic(rows, columns, depth, dto.Periodic ?? false, weight);
                    }
                    case "octahedron":
                    {
                        int frequency = dto.Frequency ?? 1;
                        if (frequency < 1 || frequency > 64 ||
                            (long)4 * frequency * frequency + 2 > SimLimits.MaxGraphNodes)
                            throw new SimConfigException("Octahedron frequency is out of range.");
                        return GraphLatticeTopology.Octahedron(frequency, weight);
                    }
                    case "icosahedron":
                    {
                        int frequency = dto.Frequency ?? 1;
                        if (frequency < 1 || frequency > 64 ||
                            (long)10 * frequency * frequency + 2 > SimLimits.MaxGraphNodes)
                            throw new SimConfigException("Icosahedron frequency is out of range.");
                        return GraphLatticeTopology.Icosahedron(frequency, weight);
                    }
                    case "dodecahedron":
                    {
                        if (dto.Frequency.HasValue && dto.Frequency.Value != 1)
                            throw new SimConfigException("Dodecahedron supports only the exact skeleton (frequency 1).");
                        return GraphLatticeTopology.Dodecahedron(weight);
                    }
                    case "random-geometric":
                    {
                        int nodes = RequireNodeCount(dto.Nodes);
                        if (dto.Radius is not double radius || !double.IsFinite(radius) || radius <= 0.0)
                            throw new SimConfigException("'topology.radius' must be finite and positive for a random-geometric topology.");
                        int layoutDimensions = dto.LayoutDimensions ?? 2;
                        if (layoutDimensions < 1 || layoutDimensions > 8)
                            throw new SimConfigException("'topology.layoutDimensions' must be between 1 and 8.");
                        return GraphLatticeTopology.RandomGeometric(nodes, radius, seed, layoutDimensions,
                            dto.EnsureConnected ?? true, weight);
                    }
                    case "poisson-disc":
                    {
                        int nodes = RequireNodeCount(dto.Nodes);
                        if (dto.Radius is not double radius || !double.IsFinite(radius) || radius <= 0.0)
                            throw new SimConfigException("'topology.radius' must be finite and positive for a poisson-disc topology.");
                        int layoutDimensions = dto.LayoutDimensions ?? 2;
                        if (layoutDimensions != 2 && layoutDimensions != 3)
                            throw new SimConfigException("Poisson-disc 'topology.layoutDimensions' must be 2 or 3.");
                        double connectionRadius = dto.ConnectionRadius ?? 0.0;
                        if (dto.ConnectionRadius is not null && (!double.IsFinite(connectionRadius) || connectionRadius <= 0.0))
                            throw new SimConfigException("'topology.connectionRadius' must be finite and positive when provided.");
                        return GraphLatticeTopology.PoissonDisc(nodes, radius, seed, layoutDimensions,
                            dto.EnsureConnected ?? true, weight, connectionRadius);
                    }
                    case "explicit":
                    {
                        int nodes = RequireNodeCount(dto.Nodes);
                        if (dto.Edges is null)
                            throw new SimConfigException("'topology.edges' is required for an explicit topology.");
                        if (dto.Edges.Count > 2_000_000)
                            throw new SimConfigException("'topology.edges' exceeds the 2,000,000 edge limit.");
                        List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>(dto.Edges.Count);
                        for (int i = 0; i < dto.Edges.Count; i++)
                        {
                            GraphLatticeEdgeDto edge = dto.Edges[i];
                            if (edge.A is not int a || edge.B is not int b)
                                throw new SimConfigException($"topology.edges[{i}] requires integer 'a' and 'b'.");
                            double edgeWeight = edge.Weight ?? 1.0;
                            if (!double.IsFinite(edgeWeight) || edgeWeight <= 0.0)
                                throw new SimConfigException($"topology.edges[{i}].weight must be finite and positive.");
                            edges.Add(new GraphLatticeEdge(a, b, edgeWeight));
                        }
                        return new GraphLatticeTopology(nodes, edges);
                    }
                    default:
                        throw new SimConfigException($"Unknown topology kind '{kind}'. Supported: chain, ring, square, triangular, cubic, octahedron, dodecahedron, icosahedron, random-geometric, poisson-disc, explicit.");
                }
            }
            catch (SimConfigException) { throw; }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                throw new SimConfigException("Invalid topology: " + ex.Message);
            }
        }

        private static GraphLatticeNoiseOptions? ParseNoise(GraphLatticeNoiseDto? dto, int dimensions, ulong seed)
        {
            if (dto is null) return null;
            int warmup = dto.WarmupSteps ?? 0;
            int ramp = dto.RampSteps ?? 0;
            if (warmup < 0) throw new SimConfigException("'noise.warmupSteps' must be non-negative.");
            if (ramp < 0) throw new SimConfigException("'noise.rampSteps' must be non-negative.");

            GraphLatticeNodeStateNoiseOptions nodeState = new GraphLatticeNodeStateNoiseOptions();
            if (dto.NodeState is not null)
            {
                GraphLatticeNodeStateNoiseDto node = dto.NodeState;
                bool enabled = node.Enabled ?? true;
                string modeText = node.Mode ?? "perStep";
                GraphLatticeNodeNoiseMode mode;
                if (!enabled || modeText == "none") mode = GraphLatticeNodeNoiseMode.None;
                else if (modeText == "initial") mode = GraphLatticeNodeNoiseMode.Initial;
                else if (modeText == "perStep") mode = GraphLatticeNodeNoiseMode.PerStep;
                else if (modeText == "initial+perStep") mode = GraphLatticeNodeNoiseMode.InitialAndPerStep;
                else throw new SimConfigException("'noise.nodeState.mode' must be 'none', 'initial', 'perStep', or 'initial+perStep'.");
                double amplitude = node.Amplitude ?? 0.0;
                if (!double.IsFinite(amplitude) || amplitude < 0.0)
                    throw new SimConfigException("'noise.nodeState.amplitude' must be finite and non-negative.");
                int every = node.Every ?? 1;
                if (every < 1) throw new SimConfigException("'noise.nodeState.every' must be at least 1.");
                if (node.Components is not null)
                {
                    foreach (int component in node.Components)
                        if (component < 0 || component >= dimensions)
                            throw new SimConfigException("'noise.nodeState.components' contains an index outside dimension.");
                }
                GraphLatticeNoiseDistribution distribution = ParseDistribution(node.Distribution, "noise.nodeState.distribution");
                nodeState = new GraphLatticeNodeStateNoiseOptions
                {
                    Mode = mode,
                    Amplitude = amplitude,
                    Every = every,
                    Components = node.Components is not null ? node.Components.AsReadOnly() : null,
                    Distribution = distribution,
                    ClampLoad = node.ClampLoad ?? true,
                };
            }

            GraphLatticeEdgeCostNoiseOptions edgeCost = new GraphLatticeEdgeCostNoiseOptions();
            if (dto.EdgeCost is not null)
            {
                GraphLatticeEdgeCostNoiseDto edge = dto.EdgeCost;
                double amplitude = edge.Amplitude ?? 0.0;
                if (!double.IsFinite(amplitude) || amplitude < 0.0)
                    throw new SimConfigException("'noise.edgeCost.amplitude' must be finite and non-negative.");
                int every = edge.Every ?? 1;
                if (every < 1) throw new SimConfigException("'noise.edgeCost.every' must be at least 1.");
                edgeCost = new GraphLatticeEdgeCostNoiseOptions
                {
                    Enabled = edge.Enabled ?? true,
                    Amplitude = amplitude,
                    Every = every,
                    Multiplicative = edge.Multiplicative ?? true,
                    Distribution = ParseDistribution(edge.Distribution, "noise.edgeCost.distribution"),
                };
            }

            GraphLatticeSpatialCorrelationOptions spatial = new GraphLatticeSpatialCorrelationOptions();
            if (dto.SpatialCorrelation is not null)
            {
                GraphLatticeSpatialCorrelationDto spatialDto = dto.SpatialCorrelation;
                string kindText = spatialDto.Kind ?? "graph-diffusion";
                if (kindText != "graph-diffusion")
                    throw new SimConfigException("'noise.spatialCorrelation.kind' must be 'graph-diffusion'.");
                double length = spatialDto.CorrelationLength ?? 1.0;
                if (!double.IsFinite(length) || length <= 0.0)
                    throw new SimConfigException("'noise.spatialCorrelation.correlationLength' must be finite and positive.");
                spatial = new GraphLatticeSpatialCorrelationOptions
                {
                    Enabled = spatialDto.Enabled ?? true,
                    Kind = GraphLatticeSpatialCorrelationKind.GraphDiffusion,
                    CorrelationLength = length,
                };
            }

            return new GraphLatticeNoiseOptions
            {
                Seed = seed,
                WarmupSteps = warmup,
                RampSteps = ramp,
                NodeState = nodeState,
                EdgeCost = edgeCost,
                SpatialCorrelation = spatial,
            };
        }

        private static GraphLatticeRewiringOptions? ParseRewiring(GraphLatticeRewiringDto? dto, int baseEdgeCount, ulong seed)
        {
            if (dto is null) return null;
            bool enabled = dto.Enabled ?? true;
            if (!enabled) return null;
            int every = dto.Every ?? 10;
            int addPerPass = dto.AddPerPass ?? 1;
            int maxAddedEdges = dto.MaxAddedEdges ?? 64;
            double shortcutWeight = dto.ShortcutWeight ?? 1.0;
            GraphLatticeShortcutMode? mode = null;
            if (dto.Correlation is not null)
            {
                string text = dto.Correlation.Trim().ToLowerInvariant();
                mode = text switch
                {
                    "uniform" => GraphLatticeShortcutMode.Uniform,
                    "cluster" or "clustering" => GraphLatticeShortcutMode.Clustering,
                    "spread" or "spreading" => GraphLatticeShortcutMode.Spreading,
                    _ => throw new SimConfigException("'lattice.rewiring.correlation' must be 'uniform', 'cluster', or 'spread'."),
                };
            }
            GraphLatticeRewiringOptions options = new GraphLatticeRewiringOptions
            {
                Seed = seed,
                Every = every,
                AddPerPass = addPerPass,
                MaxAddedEdges = maxAddedEdges,
                ShortcutWeight = shortcutWeight,
                Mode = mode,
                ForceWeight = dto.ForceWeight ?? 1.0,
                EnergyWeight = dto.EnergyWeight ?? 1.0,
                PruneThreshold = dto.PruneThreshold ?? 0.0,
                MaxAgeTicks = dto.MaxAgeTicks ?? 0,
            };
            try
            {
                options.Validate(baseEdgeCount);
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                throw new SimConfigException("Invalid 'lattice.rewiring' settings: " + ex.Message);
            }
            return options;
        }

        private static GraphLatticeEmergenceOptions ParseEmergence(GraphLatticeEmergenceDto? dto)
        {
            GraphLatticeEmergenceOptions options = new GraphLatticeEmergenceOptions();
            if (dto is not null)
            {
                if (dto.Profile is not null) options.Profile = dto.Profile;
                if (dto.ClusterThreshold is double clusterThreshold) options.ClusterThreshold = clusterThreshold;
                if (dto.ClusterMinSize is int clusterMinSize) options.ClusterMinSize = clusterMinSize;
                if (dto.ClusterPersistenceSteps is int clusterPersistenceSteps) options.ClusterPersistenceSteps = clusterPersistenceSteps;
                if (dto.FrontSpeedThreshold is double frontSpeedThreshold) options.FrontSpeedThreshold = frontSpeedThreshold;
                if (dto.FrontDirectionalityThreshold is double frontDirectionalityThreshold)
                    options.FrontDirectionalityThreshold = frontDirectionalityThreshold;
                if (dto.FrontPersistenceSteps is int frontPersistenceSteps) options.FrontPersistenceSteps = frontPersistenceSteps;
                if (dto.CycleMinSpectralFraction is double cycleMinSpectralFraction)
                    options.CycleMinSpectralFraction = cycleMinSpectralFraction;
                if (dto.CycleMinAutocorrelation is double cycleMinAutocorrelation)
                    options.CycleMinAutocorrelation = cycleMinAutocorrelation;
                if (dto.CycleMinPeriodSteps is int cycleMinPeriodSteps) options.CycleMinPeriodSteps = cycleMinPeriodSteps;
                if (dto.CycleMinCycles is double cycleMinCycles) options.CycleMinCycles = cycleMinCycles;
                if (dto.BaselineSteps is int baselineSteps) options.BaselineSteps = baselineSteps;
                if (dto.PrecursorSigma is double precursorSigma) options.PrecursorSigma = precursorSigma;
                if (dto.PrecursorFraction is double precursorFraction) options.PrecursorFraction = precursorFraction;
            }
            try
            {
                options.Validate();
            }
            catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
            {
                throw new SimConfigException("Invalid emergence settings: " + ex.Message);
            }
            return options;
        }

        private static GraphLatticeNoiseDistribution ParseDistribution(string? text, string field)
        {
            if (text is null || text == "uniform") return GraphLatticeNoiseDistribution.Uniform;
            if (text == "gaussian") return GraphLatticeNoiseDistribution.Gaussian;
            throw new SimConfigException($"'{field}' must be 'uniform' or 'gaussian'.");
        }

        private static int RequireNodeCount(int? nodes)
        {
            if (nodes is not int value)
                throw new SimConfigException("'topology.nodes' is required.");
            if (value < 1 || value > SimLimits.MaxGraphNodes)
                throw new SimConfigException($"'topology.nodes' must be between 1 and {SimLimits.MaxGraphNodes}.");
            return value;
        }

        private static void ValidateGridSize(int rows, int columns, string name)
        {
            if (rows < 2 || columns < 2)
                throw new SimConfigException($"{name} topology rows and columns must be at least 2.");
            if ((long)rows * columns > SimLimits.MaxGraphNodes)
                throw new SimConfigException($"{name} topology exceeds {SimLimits.MaxGraphNodes} nodes.");
        }

        private static string? ValidateGraphDir(string? graphDir, string outputDir)
        {
            if (graphDir is not null && (string.IsNullOrWhiteSpace(graphDir) || Path.IsPathRooted(graphDir)))
                throw new SimConfigException("'graphDir' must be a non-empty relative path.");
            if (graphDir is not null && IsSameOrNested(ResolveUnderProbeRoot(outputDir, "outputDir"),
                    ResolveUnderProbeRoot(graphDir, "graphDir")))
                throw new SimConfigException("'outputDir' and 'graphDir' must be disjoint directories.");
            return graphDir;
        }

        private static string ResolveUnderProbeRoot(string relative, string field)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "sim-root-probe")));
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, relative)));
            string prefix = root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, PathComparison))
                throw new SimConfigException($"'{field}' resolves outside the output root.");
            return full;
        }

        private static bool IsSameOrNested(string first, string second)
        {
            if (string.Equals(first, second, PathComparison)) return true;
            return second.StartsWith(first + Path.DirectorySeparatorChar, PathComparison) ||
                   first.StartsWith(second + Path.DirectorySeparatorChar, PathComparison);
        }

        private static StringComparison PathComparison => OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }
}
