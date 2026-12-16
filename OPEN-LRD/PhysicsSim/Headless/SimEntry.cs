using System;
using System.IO;

namespace OPEN_LRD.PhysicsSim.Headless
{
    /// <summary>Command-line entry for <c>--sim &lt;run.json&gt;</c>. Creates no window and needs no display.</summary>
    public static class SimEntry
    {
        /// <summary>Command-line switch that selects headless mode.</summary>
        public const string SimSwitch = "--sim";

        /// <summary>Returns true when the arguments request headless mode.</summary>
        /// <param name="args">Command-line arguments.</param>
        /// <returns>True when <c>--sim</c> is present.</returns>
        public static bool IsSimMode(string[] args)
        {
            foreach (string arg in args) if (arg == SimSwitch) return true;
            return false;
        }

        /// <summary>Runs <c>--sim &lt;run.json&gt;</c> and returns a process exit code.</summary>
        /// <param name="args">Command-line arguments. Must contain the switch followed by a configuration path.</param>
        /// <param name="outputRoot">Root directory for run outputs.</param>
        /// <param name="stdout">Receives the run summary.</param>
        /// <param name="stderr">Receives error messages.</param>
        /// <param name="lawLookup">Callback for graph law labels. May be null.</param>
        /// <returns>0 on success, 1 on failure.</returns>
        public static int Run(string[] args, string outputRoot, TextWriter stdout, TextWriter stderr, Func<string, string?>? lawLookup = null)
        {
            int index = Array.IndexOf(args, SimSwitch);
            if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
            {
                stderr.WriteLine("Usage: --sim <run.json>");
                return 1;
            }

            try
            {
                SimConfig config = SimRunner.LoadConfig(args[index + 1]);
                SimRunResult result = config.GraphDir is null
                    ? SimRunner.RunConfig(config, outputRoot, lawLookup)
                    : Bridge.SimGraphBridge.RunWithGraph(config, outputRoot);
                if (result.Module == "graphlattice")
                {
                    stdout.WriteLine($"Run '{result.RunName}' wrote {result.RowCount} rows to {result.FilePath} " +
                                     $"(steps {result.Steps}, seed {result.Seed}, final total load {result.FinalTotalLoad:R}, " +
                                     $"config hash {result.ConfigHash}).");
                }
                else
                {
                    stdout.WriteLine($"Run '{result.RunName}' wrote {result.RowCount} rows to {result.FilePath} " +
                                     $"(steps {result.Steps}, seed {result.Seed}, final total energy {result.FinalTotalEnergy:R}).");
                }
                return 0;
            }
            catch (SimConfigException ex)
            {
                stderr.WriteLine("Error: " + ex.Message);
                return 1;
            }
            catch (IOException ex)
            {
                stderr.WriteLine("I/O error: " + ex.Message);
                return 1;
            }
        }
    }
}
