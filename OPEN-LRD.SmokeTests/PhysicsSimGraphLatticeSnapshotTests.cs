using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticeSnapshotTests
    {
        public static void RunAll()
        {
            Run("Graph lattice snapshot contract captures state, saturation, dominant component, costs, and flux", TestSnapshotContract);
            Run("Snapshot binary writer/reader round-trips exactly and rejects corrupt files", TestSnapshotFileRoundTrip);
            Run("Headless graphlattice config writes deterministic snapshot files and metadata", TestHeadlessSnapshots);
            Run("Live graph-lattice session supports pause, single-step, resume, and bounded ring buffer", TestLiveSession);
        }

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lrd-snap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static GraphLatticeSystem SmallSystem()
        {
            GraphLatticeSystem system = new GraphLatticeSystem(GraphLatticeTopology.Chain(3), 2, new LinearWaveLaw(0.5),
                new StaticCostLaw(1.0), new GraphLatticeOptions { CMin = 0.1, CMax = 10.0 });
            system.SetNodeState(0, new VecN(0.4, -0.1));
            system.SetNodeState(1, new VecN(0.1, 0.2));
            system.SetNodeState(2, new VecN(-0.3, 0.05));
            return system;
        }

        private static void TestSnapshotContract()
        {
            GraphLatticeSystem system = SmallSystem();
            GraphLatticeSnapshot before = system.CreateSnapshot(42);
            Assert(before.Tick == 0 && before.Time == 0.0 && before.Seed == 42, "Snapshot header before stepping.");
            Assert(before.NodeCount == 3 && before.EdgeCount == 2 && before.Dimension == 2, "Snapshot counts.");
            Assert(before.GetSaturation(0) == system.GetSignedLoad(0), "Snapshot saturation matches system.");
            AssertEqual(before.GetSaturation(0), 0.3, "Snapshot signed saturation value", 1e-15);
            Assert(before.GetDominantComponent(0) == 0, "Dominant component picks largest magnitude (0).");
            Assert(before.GetDominantComponent(1) == 1, "Dominant component picks component 1.");
            Assert(before.GetDominantComponent(2) == 0, "Dominant component picks negative larger magnitude.");
            for (int node = 0; node < 3; node++)
            {
                VecN a = before.GetNodeState(node), b = system.GetNodeState(node);
                Assert(a[0] == b[0] && a[1] == b[1], "Snapshot node state matches system.");
            }
            Assert(before.GetEdgeCost(0) == system.GetEdgeCost(0), "Snapshot edge cost matches system.");
            Assert(before.EdgeA.SequenceEqual(system.Topology.EdgeA) && before.EdgeB.SequenceEqual(system.Topology.EdgeB),
                "Snapshot retains topology edge endpoints.");
            Assert(before.LayoutDimension == 2 && before.LayoutPositions.Count == 6, "Snapshot retains chain layout positions.");
            Assert(before.Diagnostics.Step == 0, "Snapshot diagnostics tick.");

            system.Step(0.1);
            GraphLatticeSnapshot after = system.CreateSnapshot(42);
            Assert(after.Tick == 1 && after.Time > 0.0, "Snapshot tick/time after step.");
            Assert(after.GetEdgeFlux(0, 0) == system.GetLastEdgeFlux(0, 0), "Snapshot flux matches system.");
            Assert(after.GetEdgeFlux(1, 1) == system.GetLastEdgeFlux(1, 1), "Snapshot component flux matches system.");
            Assert(after.Diagnostics.TotalLoad == system.Diagnostics().TotalLoad, "Snapshot diagnostics total.");

            double[] states = new double[6];
            double[] sats = new double[3];
            int[] dominant = { 0, 0, 0 };
            int[] edgeA = { 0, 1 };
            int[] edgeB = { 1, 2 };
            double[] costs = new double[2];
            double[] fluxes = new double[4];
            double[] layout = { 0, 0, 1, 0, 2, 0 };
            GraphLatticeSnapshot built = new GraphLatticeSnapshot(3, 0.3, 7, 2, 2, states, sats, dominant, edgeA, edgeB,
                costs, fluxes, 2, layout, new GraphLatticeDiagnostics(3, 0.3, 0, 0, 0, 0, 0, 0, 0, 0));
            states[0] = 9.0;
            Assert(built.NodeStates[0] == 0.0, "Snapshot constructor copies node state arrays.");
            Assert(built.EdgeA.SequenceEqual(edgeA) && built.EdgeB.SequenceEqual(edgeB), "Snapshot retains edge endpoints.");
            Assert(built.LayoutDimension == 2 && built.LayoutPositions.SequenceEqual(layout), "Snapshot retains layout positions.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, new double[5], sats, dominant, edgeA, edgeB,
                costs, fluxes, 2, layout, built.Diagnostics), "Snapshot rejects state length mismatch.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, new double[6], sats, new[] { 0, 0, 2 }, edgeA, edgeB,
                costs, fluxes, 2, layout, built.Diagnostics), "Snapshot rejects out-of-range dominant component.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, double.NaN, 1, 2, 2, new double[6], sats, dominant, edgeA, edgeB,
                costs, fluxes, 2, layout, built.Diagnostics), "Snapshot rejects non-finite time.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, new double[6], sats, dominant, edgeA, edgeB,
                costs, fluxes, 2, new double[4], built.Diagnostics), "Snapshot rejects layout length mismatch.");
        }

        private static void TestSnapshotFileRoundTrip()
        {
            string dir = TempDir();
            try
            {
                GraphLatticeSystem system = SmallSystem();
                List<GraphLatticeSnapshot> snapshots = new List<GraphLatticeSnapshot> { system.CreateSnapshot(11) };
                for (int step = 0; step < 4; step++)
                {
                    system.Step(0.05);
                    snapshots.Add(system.CreateSnapshot(11));
                }
                string fileA = Path.Combine(dir, "a.snapshots.bin");
                string fileB = Path.Combine(dir, "b.snapshots.bin");
                GraphLatticeSnapshotFile.Write(fileA, snapshots);
                GraphLatticeSnapshotFile.Write(fileB, snapshots);
                byte[] bytesA = File.ReadAllBytes(fileA);
                Assert(bytesA.AsSpan().SequenceEqual(File.ReadAllBytes(fileB)), "Snapshot file writes are byte-identical.");
                List<GraphLatticeSnapshot> read = GraphLatticeSnapshotFile.ReadAll(fileA);
                Assert(read.Count == snapshots.Count, "Snapshot count round-trips.");
                for (int i = 0; i < snapshots.Count; i++)
                {
                    GraphLatticeSnapshot a = snapshots[i], b = read[i];
                    Assert(a.Tick == b.Tick && a.Time == b.Time && a.Seed == b.Seed && a.NodeCount == b.NodeCount &&
                           a.EdgeCount == b.EdgeCount && a.Dimension == b.Dimension, $"Snapshot {i} header exact.");
                    Assert(a.NodeStates.SequenceEqual(b.NodeStates), $"Snapshot {i} node states exact.");
                    Assert(a.Saturations.SequenceEqual(b.Saturations), $"Snapshot {i} saturations exact.");
                    Assert(a.DominantComponents.SequenceEqual(b.DominantComponents), $"Snapshot {i} dominant exact.");
                    Assert(a.EdgeA.SequenceEqual(b.EdgeA) && a.EdgeB.SequenceEqual(b.EdgeB), $"Snapshot {i} edge endpoints exact.");
                    Assert(a.LayoutDimension == b.LayoutDimension && a.LayoutPositions.SequenceEqual(b.LayoutPositions),
                        $"Snapshot {i} layout positions exact.");
                    Assert(a.EdgeCosts.SequenceEqual(b.EdgeCosts), $"Snapshot {i} edge costs exact.");
                    Assert(a.EdgeFluxes.SequenceEqual(b.EdgeFluxes), $"Snapshot {i} edge fluxes exact.");
                    Assert(a.Diagnostics.TotalLoad == b.Diagnostics.TotalLoad &&
                           a.Diagnostics.TotalAbsoluteLoad == b.Diagnostics.TotalAbsoluteLoad &&
                           a.Diagnostics.ConservationError == b.Diagnostics.ConservationError &&
                           a.Diagnostics.PeakSaturation == b.Diagnostics.PeakSaturation &&
                           a.Diagnostics.OverflowVolume == b.Diagnostics.OverflowVolume &&
                           a.Diagnostics.OverflowRedistributed == b.Diagnostics.OverflowRedistributed &&
                           a.Diagnostics.OverflowResidual == b.Diagnostics.OverflowResidual &&
                           a.Diagnostics.ActiveCount == b.Diagnostics.ActiveCount, $"Snapshot {i} diagnostics exact.");
                }

                string badMagic = Path.Combine(dir, "magic.bin");
                byte[] corrupt = (byte[])bytesA.Clone();
                corrupt[0] = (byte)'X';
                File.WriteAllBytes(badMagic, corrupt);
                AssertThrows<InvalidDataException>(() => GraphLatticeSnapshotFile.ReadAll(badMagic), "Bad snapshot magic rejected.");
                string truncated = Path.Combine(dir, "truncated.bin");
                File.WriteAllBytes(truncated, bytesA.AsSpan(0, bytesA.Length - 8).ToArray());
                AssertThrows<InvalidDataException>(() => GraphLatticeSnapshotFile.ReadAll(truncated), "Truncated snapshot file rejected.");
                string trailing = Path.Combine(dir, "trailing.bin");
                File.WriteAllBytes(trailing, [.. bytesA, 0]);
                AssertThrows<InvalidDataException>(() => GraphLatticeSnapshotFile.ReadAll(trailing), "Trailing snapshot bytes rejected.");
                string badVersion = Path.Combine(dir, "version.bin");
                byte[] versionBytes = (byte[])bytesA.Clone();
                versionBytes[8] = 9;
                File.WriteAllBytes(badVersion, versionBytes);
                AssertThrows<InvalidDataException>(() => GraphLatticeSnapshotFile.ReadAll(badVersion), "Unsupported snapshot version rejected.");
                AssertThrows<ArgumentException>(() => GraphLatticeSnapshotFile.Write(Path.Combine(dir, "empty.bin"), Array.Empty<GraphLatticeSnapshot>()),
                    "Empty snapshot file rejected.");

                string abortedPath = Path.Combine(dir, "aborted.bin");
                using (GraphLatticeSnapshotWriter aborted = new GraphLatticeSnapshotWriter(abortedPath, snapshots[0]))
                {
                    aborted.Write(snapshots[0]);
                }
                Assert(!File.Exists(abortedPath), "Disposing without Complete leaves no target file.");
                string[] tempLeft = Directory.GetFiles(dir, "*.tmp");
                Assert(tempLeft.Length == 0, "Disposed writer deletes its temporary file.");
                using (GraphLatticeSnapshotWriter mismatchWriter = new GraphLatticeSnapshotWriter(Path.Combine(dir, "mismatch.bin"), snapshots[0]))
                {
                    AssertThrows<ArgumentException>(() => mismatchWriter.Write(
                        new GraphLatticeSnapshot(0, 0, 11, 2, 1, new double[6], new double[3], new int[3],
                            new[] { 0 }, new[] { 1 }, new double[1], new double[2], 0, Array.Empty<double>(),
                            new GraphLatticeDiagnostics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0))), "Writer rejects mismatched snapshot header.");
                }
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private const string SnapshotConfig = """
            {
              "module": "graphlattice",
              "dimensions": 2,
              "dt": 0.05,
              "steps": 10,
              "seed": 55,
              "outputDir": "out",
              "runName": "snap",
              "format": "csv",
              "diagnosticsEvery": 5,
              "laws": { "wave": "linear", "routingCost": "static" },
              "topology": { "kind": "chain", "nodes": 5 },
              "lattice": { "initialAmplitude": 0.05 },
              "snapshots": { "every": 5 }
            }
            """;

        private static void TestHeadlessSnapshots()
        {
            string dir = TempDir();
            try
            {
                string configPath = Path.Combine(dir, "config.json");
                File.WriteAllText(configPath, SnapshotConfig);
                SimRunResult result = SimRunner.Run(configPath, dir);
                Assert(result.SnapshotPath.EndsWith("snap.snapshots.bin", StringComparison.Ordinal), "Snapshot path recorded.");
                Assert(result.SnapshotCount == 3, $"Expected tick 0, 5, 10 snapshots, got {result.SnapshotCount}.");
                Assert(File.Exists(result.SnapshotPath), "Snapshot file exists.");
                List<GraphLatticeSnapshot> snapshots = GraphLatticeSnapshotFile.ReadAll(result.SnapshotPath);
                Assert(snapshots.Count == 3 && snapshots[0].Tick == 0 && snapshots[1].Tick == 5 && snapshots[2].Tick == 10,
                    "Snapshots recorded at the configured interval and final step.");
                Assert(snapshots.All(s => s.Seed == 55 && s.NodeCount == 5 && s.Dimension == 2), "Snapshot header matches config.");
                SimResultTable table = SimResultFile.ReadCsv(result.FilePath);
                AssertEqual(snapshots[2].Diagnostics.TotalLoad, table.Rows[table.Rows.Count - 1][2], "Final snapshot total matches diagnostics CSV", 1e-15);
                AssertEqual(snapshots[2].Diagnostics.PeakSaturation, table.Rows[table.Rows.Count - 1][5], "Final snapshot peak matches CSV", 1e-15);
                using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(result.MetadataPath));
                JsonElement snapshotMeta = metadata.RootElement.GetProperty("snapshots");
                Assert(snapshotMeta.GetProperty("every").GetInt32() == 5 && snapshotMeta.GetProperty("count").GetInt32() == 3 &&
                       snapshotMeta.GetProperty("file").GetString() == "snap.snapshots.bin", "Metadata records snapshot settings.");

                string dirB = TempDir();
                try
                {
                    string configPathB = Path.Combine(dirB, "config.json");
                    File.WriteAllText(configPathB, SnapshotConfig);
                    SimRunResult resultB = SimRunner.Run(configPathB, dirB);
                    Assert(File.ReadAllBytes(result.SnapshotPath).AsSpan().SequenceEqual(File.ReadAllBytes(resultB.SnapshotPath)),
                        "Headless snapshot output is byte-identical for the same config.");
                    Assert(File.ReadAllBytes(result.MetadataPath).AsSpan().SequenceEqual(File.ReadAllBytes(resultB.MetadataPath)),
                        "Metadata with snapshot settings is byte-identical.");
                }
                finally
                {
                    Cleanup(dirB);
                }

                string noSnapshots = SnapshotConfig.Replace(",\n  \"snapshots\": { \"every\": 5 }", string.Empty, StringComparison.Ordinal)
                    .Replace(",\r\n  \"snapshots\": { \"every\": 5 }", string.Empty, StringComparison.Ordinal);
                SimConfig baseConfig = SimConfig.Parse(noSnapshots);
                SimConfig snapshotConfig = SimConfig.Parse(SnapshotConfig);
                Assert(baseConfig.GraphLattice!.SnapshotEvery == 0 && snapshotConfig.GraphLattice!.SnapshotEvery == 5,
                    "Parsed snapshot interval.");
                Assert(baseConfig.GraphLattice!.ConfigHash != snapshotConfig.GraphLattice!.ConfigHash, "Config hash includes snapshot interval.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(SnapshotConfig.Replace("\"every\": 5", "\"every\": 0", StringComparison.Ordinal)),
                    "Zero snapshot interval rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(SnapshotConfig.Replace("\"every\": 5", "\"every\": 11", StringComparison.Ordinal)),
                    "Snapshot interval above steps rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestLiveSession()
        {
            GraphLatticeSystem system = SmallSystem();
            using GraphLatticeLiveSession session = new GraphLatticeLiveSession(system, 9, 0.01, capacity: 4);
            Assert(session.Capacity == 4 && session.IsPaused && !session.IsStarted, "Session starts paused and unstarted.");
            Assert(session.LatestSnapshot.Tick == 0 && session.TotalPublished == 1 && session.CopyBufferedSnapshots().Length == 1,
                "Initial tick-0 snapshot published.");
            GraphLatticeSnapshot stepped = session.StepOnce();
            Assert(stepped.Tick == 1 && session.LatestSnapshot.Tick == 1 && session.TotalPublished == 2, "StepOnce advances one tick.");
            AssertThrows<ArgumentOutOfRangeException>(() => new GraphLatticeLiveSession(SmallSystem(), 9, 0.0), "Non-positive dt rejected.");
            AssertThrows<ArgumentOutOfRangeException>(() => new GraphLatticeLiveSession(SmallSystem(), 9, 0.01, 0), "Zero capacity rejected.");

            session.Start();
            Assert(session.IsStarted && !session.IsPaused, "Start launches worker running.");
            AssertThrows<InvalidOperationException>(() => session.StepOnce(), "StepOnce refuses while running.");
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (session.TotalPublished < 40 && DateTime.UtcNow < deadline) Thread.Sleep(1);
            Assert(session.TotalPublished >= 40, "Background worker publishes snapshots.");
            Assert(session.Fault is null, "Background worker has no fault.");
            Assert(session.TotalDropped > 0, "Bounded ring buffer drops old snapshots.");
            session.Pause();
            Assert(session.IsPaused, "Pause reports paused.");
            GraphLatticeSnapshot[] buffered = session.CopyBufferedSnapshots();
            Assert(buffered.Length == 4, "Ring buffer respects capacity.");
            for (int i = 1; i < buffered.Length; i++) Assert(buffered[i].Tick > buffered[i - 1].Tick, "Buffered snapshots are ordered by tick.");
            Assert(buffered[buffered.Length - 1].Tick == session.LatestSnapshot.Tick, "Newest buffered snapshot is latest.");
            long pausedTick = session.LatestSnapshot.Tick;
            Thread.Sleep(25);
            Assert(session.LatestSnapshot.Tick == pausedTick, "Paused session does not advance.");
            GraphLatticeSnapshot single = session.StepOnce();
            Assert(single.Tick == pausedTick + 1, "StepOnce advances exactly once while paused.");
            ulong publishedBeforeResume = session.TotalPublished;
            session.Resume();
            Assert(!session.IsPaused, "Resume unpauses.");
            deadline = DateTime.UtcNow.AddSeconds(5);
            while (session.TotalPublished <= publishedBeforeResume && DateTime.UtcNow < deadline) Thread.Sleep(1);
            Assert(session.TotalPublished > publishedBeforeResume, "Resume continues background stepping.");
            session.Pause();
            long finalTick = session.LatestSnapshot.Tick;
            session.Dispose();
            AssertThrows<ObjectDisposedException>(() => session.StepOnce(), "Disposed session refuses StepOnce.");
            AssertThrows<ObjectDisposedException>(() => session.Start(), "Disposed session refuses Start.");
            Thread.Sleep(15);
            Assert(session.LatestSnapshot.Tick == finalTick, "Disposed session stops stepping.");
        }
    }
}
