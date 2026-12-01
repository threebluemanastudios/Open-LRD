using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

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
        /// <summary>Simulation module. Only "nbody" is supported.</summary>
        public string? Module { get; set; }

        /// <summary>Dimension of the particle space.</summary>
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

        /// <summary>Softening length. Defaults to 0.</summary>
        public double? Softening { get; set; }

        /// <summary>Law labels by role. Only "pairForce" is supported. Law text is never in the JSON.</summary>
        public Dictionary<string, string>? Laws { get; set; }

        /// <summary>Initial particles.</summary>
        public List<ParticleDto>? Particles { get; set; }

        /// <summary>Graph store directory, relative to the output root. Optional. When set, laws are read from and the run is recorded to this store.</summary>
        public string? GraphDir { get; set; }
    }

    /// <summary>One particle in a run configuration.</summary>
    public sealed class ParticleDto
    {
        /// <summary>Particle mass. Must be finite and positive.</summary>
        public double? Mass { get; set; }

        /// <summary>Initial position. Length must equal the run dimension.</summary>
        public double[]? Position { get; set; }

        /// <summary>Initial velocity. Length must equal the run dimension.</summary>
        public double[]? Velocity { get; set; }
    }

    /// <summary>A validated, immutable run configuration.</summary>
    public sealed class SimConfig
    {
        /// <summary>Module name. Always "nbody" in this version.</summary>
        public string Module { get; }

        /// <summary>Particle space dimension.</summary>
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

        /// <summary>Softening length.</summary>
        public double Softening { get; }

        /// <summary>Label of the pair force law.</summary>
        public string PairForceLabel { get; }

        /// <summary>Validated particles.</summary>
        public IReadOnlyList<ParticleDto> Particles { get; }

        /// <summary>Graph store directory relative to the output root, or null when the run does not use the graph.</summary>
        public string? GraphDir { get; }

        private SimConfig(string module, int dimensions, double dt, long steps, ulong seed, string outputDir,
            string runName, string format, int diagnosticsEvery, double softening, string pairForceLabel,
            IReadOnlyList<ParticleDto> particles, string? graphDir)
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
            if (module != "nbody") throw new SimConfigException($"Unknown module '{module}'. Supported: nbody.");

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

            string? graphDir = dto.GraphDir;
            if (graphDir is not null && (string.IsNullOrWhiteSpace(graphDir) || Path.IsPathRooted(graphDir)))
                throw new SimConfigException("'graphDir' must be a non-empty relative path.");
            if (graphDir is not null && IsSameOrNested(ResolveUnderProbeRoot(outputDir, "outputDir"),
                    ResolveUnderProbeRoot(graphDir, "graphDir")))
                throw new SimConfigException("'outputDir' and 'graphDir' must be disjoint directories.");

            return new SimConfig(module, dimensions, dt, steps, seed, outputDir, runName, format,
                diagnosticsEvery, softening, pairForce, particles.AsReadOnly(), graphDir);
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
