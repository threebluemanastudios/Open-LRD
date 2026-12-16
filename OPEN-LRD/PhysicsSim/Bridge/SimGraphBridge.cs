using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.PhysicsSim.Bridge
{
    /// <summary>
    /// Stores pair-law text and run records in the trusted graph.
    /// <list type="bullet">
    /// <item>A law is a Source node with a labeled node. The label is <c>law|name|force|potential</c>, so the law text lives in the graph.</item>
    /// <item>A run is one Source node. Its parameters and summaries are Custom self-links with Reasoning origin. The labels carry the values.</item>
    /// </list>
    /// Writes are batched: one batch for a law, and two batches per run (the run node must be committed before its links).
    /// </summary>
    internal static class SimGraphBridge
    {
        /// <summary>Label prefix that marks a law node.</summary>
        internal const string LawPrefix = "law|";

        /// <summary>Author recorded on run links.</summary>
        internal const string RunAuthor = "sim";

        private static readonly Regex LawNamePattern = new Regex("^[^|\\r\\n]{1,64}$", RegexOptions.CultureInvariant);
        private static readonly HashSet<string> BuiltInLawNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Newtonian gravity", "Coulomb"
        };

        /// <summary>
        /// Registers a pair-law text under a label. Registering the same name with the same text is a no-op.
        /// </summary>
        /// <param name="core">Initialized core.</param>
        /// <param name="name">Law label.</param>
        /// <param name="text">Two lines: force, then potential.</param>
        /// <exception cref="SimConfigException">The name or text is invalid, the name collides with a built-in law, or the name exists with different text.</exception>
        internal static void RegisterLaw(LRD_Core core, string name, string text)
        {
            if (core is null) throw new ArgumentNullException(nameof(core));
            if (name is null || !LawNamePattern.IsMatch(name) || name.Trim() != name)
                throw new SimConfigException("Law name must be 1-64 characters, without '|' or line breaks, and without leading or trailing spaces.");
            if (BuiltInLawNames.Contains(name))
                throw new SimConfigException($"Law name '{name}' is reserved by a built-in law.");

            _ = ExpressionPairLaw.Parse(name, text);
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            string force = lines[0].Trim();
            string potential = lines[1].Trim();
            if (force.Contains('|') || potential.Contains('|'))
                throw new SimConfigException($"Law '{name}' text must not contain '|'.");

            string? existing = FindLawText(core, name);
            if (existing is not null)
            {
                if (existing == force + "\n" + potential) return;
                throw new SimConfigException($"Law '{name}' is already registered with different text.");
            }

            Guid lawId = Guid.NewGuid();
            using LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch();
            batch.StageSource(new SourceBox(lawId, name));
            batch.StageNode(new Node(NodeTargetKind.Source, lawId, LawPrefix + name + "|" + force + "|" + potential));
            batch.Commit();
        }

        /// <summary>Returns the law text (force line, newline, potential line) for a registered label, or null.</summary>
        /// <param name="core">Initialized core.</param>
        /// <param name="name">Law label.</param>
        /// <returns>The law text, or null when no law has this label.</returns>
        internal static string? FindLawText(LRD_Core core, string name)
        {
            string probe = LawPrefix + name + "|";
            foreach (Node node in core.FindTrustedNodes(NodeTargetKind.Source, probe))
            {
                string? label = node.GetLabel();
                if (label is null || !label.StartsWith(probe, StringComparison.Ordinal)) continue;
                string[] parts = label.Split('|');
                if (parts.Length != 4) continue;
                return parts[2] + "\n" + parts[3];
            }
            return null;
        }

        /// <summary>
        /// Runs a configuration that has a graph directory. Loads the graph, runs the simulation (laws resolve from the graph),
        /// records the run, and saves the graph. The run uses a private, isolated core and never touches the process-wide
        /// singleton, so it cannot reset the host application's graph, sessions, or gate.
        /// </summary>
        /// <param name="config">Validated configuration with a graph directory.</param>
        /// <param name="outputRoot">Output root.</param>
        /// <returns>The run result.</returns>
        /// <exception cref="SimConfigException">A law, path, or configuration is invalid. The graph on disk is unchanged in that case.</exception>
        internal static SimRunResult RunWithGraph(SimConfig config, string outputRoot)
        {
            if (config.GraphDir is null) throw new ArgumentException("Configuration has no graphDir.", nameof(config));
            string graphDirectory = SimRunner.ResolveOutputDirectory(outputRoot, config.GraphDir);

            // A dedicated instance owns all mutation. The shared LRD_Core.Instance is never reset or written here.
            LRD_Core core = LRD_Core.CreateIsolated();
            try
            {
                core.InitializeCore();
                if (Directory.Exists(graphDirectory))
                {
                    core.StreamTrustedDictionariesFromDisk(graphDirectory);
                    // A store loaded from disk is read-only until materialized; the run must write to it.
                    core.MaterializeDiskStore();
                }

                SimRunResult result = SimRunner.RunConfig(config, outputRoot, name => FindLawText(core, name));
                RecordRun(core, config, result);
                core.StreamTrustedDictionariesToDisk(graphDirectory);
                return result;
            }
            finally
            {
                // Release this instance's disk readers; it is discarded and the singleton is untouched.
                core.ClearAllDictionaries();
            }
        }

        private static void RecordRun(LRD_Core core, SimConfig config, SimRunResult result)
        {
            Guid runId = Guid.NewGuid();
            using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
            {
                batch.StageSource(new SourceBox(runId, config.RunName));
                batch.Commit();
            }

            Node runNode = core.GetTrustedNodeByTarget(NodeTargetKind.Source, runId)
                ?? throw new InvalidOperationException("The run node was not created.");
            Guid nodeId = runNode.GetNodeID();

            using LRD_Core.ReasoningWriteBatch links = core.BeginReasoningWriteBatch();
            foreach (string label in RunLabels(config, result))
                links.AddReasoningLink(nodeId, nodeId, NodeRelationType.Custom, 1.0, label, RunAuthor);
            links.Commit();
        }

        private static IEnumerable<string> RunLabels(SimConfig config, SimRunResult result)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (config.Module == "graphlattice" && config.GraphLattice is GraphLatticeRunConfig lattice)
            {
                yield return "param|module|graphlattice";
                yield return "param|dimensions|" + config.Dimensions.ToString(inv);
                yield return "param|dt|" + config.Dt.ToString("R", inv);
                yield return "param|steps|" + config.Steps.ToString(inv);
                yield return "param|seed|" + config.Seed.ToString(inv);
                yield return "param|diagnosticsEvery|" + config.DiagnosticsEvery.ToString(inv);
                yield return "param|format|" + config.Format;
                yield return "param|topology|" + lattice.TopologyKind + "|" + lattice.Topology.NodeCount.ToString(inv) +
                              "|" + lattice.Topology.EdgeCount.ToString(inv);
                yield return "param|waveLaw|" + lattice.WaveLawName;
                yield return "param|waveParameters|" + LawParameterResolver.CanonicalForm(lattice.WaveParameters);
                yield return "param|routingCostLaw|" + lattice.RoutingCostLawName;
                yield return "param|routingCostParameters|" + LawParameterResolver.CanonicalForm(lattice.RoutingCostParameters);
                yield return "param|configHash|" + lattice.ConfigHash;
                yield return "summary|rows|" + result.RowCount.ToString(inv);
                yield return "summary|finalTotalLoad|" + result.FinalTotalLoad.ToString("R", inv);
                yield return "file|" + result.FilePath;
                yield break;
            }

            yield return "param|dimensions|" + config.Dimensions.ToString(inv);
            yield return "param|dt|" + config.Dt.ToString("R", inv);
            yield return "param|steps|" + config.Steps.ToString(inv);
            yield return "param|seed|" + config.Seed.ToString(inv);
            yield return "param|softening|" + config.Softening.ToString("R", inv);
            yield return "param|diagnosticsEvery|" + config.DiagnosticsEvery.ToString(inv);
            yield return "param|particles|" + config.Particles.Count.ToString(inv);
            yield return "param|format|" + config.Format;
            yield return "param|pairForce|" + config.PairForceLabel;
            yield return "summary|rows|" + result.RowCount.ToString(inv);
            yield return "summary|finalTotalEnergy|" + result.FinalTotalEnergy.ToString("R", inv);
            yield return "file|" + result.FilePath;
        }
    }
}
