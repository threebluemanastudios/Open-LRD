using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using OPEN_LRD.PhysicsSim.Output;

namespace OPEN_LRD.PhysicsSim.Headless
{
    /// <summary>Outcome of one headless run.</summary>
    public sealed class SimRunResult
    {
        /// <summary>Creates a result record.</summary>
        public SimRunResult(string runName, string filePath, string format, long steps, int rowCount, double finalTotalEnergy, ulong seed)
        {
            RunName = runName;
            FilePath = filePath;
            Format = format;
            Steps = steps;
            RowCount = rowCount;
            FinalTotalEnergy = finalTotalEnergy;
            Seed = seed;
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

        /// <summary>Total energy at the last recorded diagnostics row.</summary>
        public double FinalTotalEnergy { get; }

        /// <summary>Seed from the configuration.</summary>
        public ulong Seed { get; }
    }

    /// <summary>
    /// Runs a simulation from a JSON configuration without any UI. Laws are resolved from the built-in names
    /// ("Newtonian gravity", "Coulomb") or from the <c>lawLookup</c> callback, which returns expression text for a label.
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
