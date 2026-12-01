using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Bridge;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.PhysicsSim.Output;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimHeadlessTests
    {
        private const string BaseConfig = """
            {
              "module": "nbody",
              "dimensions": 2,
              "dt": 0.01,
              "steps": 200,
              "seed": 7,
              "outputDir": "out",
              "runName": "run1",
              "format": "csv",
              "diagnosticsEvery": 10,
              "laws": { "pairForce": "Newtonian gravity" },
              "particles": [
                { "mass": 1.0, "position": [1.0, 0.0], "velocity": [0.0, 0.5] },
                { "mass": 1.0, "position": [-1.0, 0.0], "velocity": [0.0, -0.5] }
              ]
            }
            """;

        // Same sign convention as NewtonianGravity: force is attractive (negative), potential is -m1*m2/r.
        private const string GravityText = "-m1*m2/r^2\n-m1*m2/r";

        public static void RunAll()
        {
            Run("SeededRandom reproduces and Sampler matches it (PS-1 item 7)", TestSeededRandom);
            Run("Run config validation rejects bad fields (PS-1 item 12)", TestConfigValidation);
            Run("Headless run matches direct simulation after CSV read-back (PS-1 items 7, 10)", TestCsvRunReadBack);
            Run("Headless run matches direct simulation after binary read-back (PS-1 item 10)", TestBinaryRunReadBack);
            Run("Same config gives byte-identical output (PS-1 item 7)", TestRunReproducible);
            Run("Output directory cannot escape the output root (PS-1 item 10)", TestOutputPathEscape);
            Run("Binary reader rejects bad magic and truncation (PS-1 item 10)", TestBinaryCorruption);
            Run("Atomic write leaves no temporary files (PS-1 item 10)", TestAtomicWriteNoTemp);
            Run("Expression law matches built-in gravity (PS-1 item 8)", TestExpressionLawMatchesGravity);
            Run("Expression law rejects bad text (PS-1 item 8)", TestExpressionLawRejectsBadText);
            Run("Expression law rejects singularities at sampled radii", TestExpressionLawSampling);
            Run("Run resolves expression law through lookup and rejects unknown labels (PS-1 item 8)", TestRunWithExpressionLaw);
            Run("--sim entry returns error codes without a window (PS-1 item 13)", TestSimEntryExitCodes);
            Run("Long multi-byte node label survives disk round trip (PS-1 Option A)", TestLongLabelPersists);
            Run("Node label over the 1 MiB serializer cap fails loudly on save (PS-1 Option A)", TestOverLimitLabelFails);
            Run("Failed save over the cap leaves the previous store intact (PS-1 Option A)", TestFailedSaveKeepsStore);
            Run("Law text registers in the graph and persists (PS-1 item 8)", TestGraphLaw);
            Run("Built-in law names cannot be registered as graph laws", TestBuiltInLawNameCollision);
            Run("Graph run records parameters and summaries as links and persists (PS-1 items 9, 11)", TestGraphRunRecordsAndPersists);
            Run("Identical runs register separately (PS-1 item 9)", TestIdenticalGraphRuns);
            Run("graphDir cannot escape the output root (PS-1 item 10)", TestGraphDirEscape);
            Run("Graph outputDir and graphDir must be disjoint", TestGraphOutputOverlap);
        }

        // ---------- helpers ----------

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lrd-ps1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Cleanup(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static string WriteConfig(string dir, string json, string name = "config.json")
        {
            string path = Path.Combine(dir, name);
            File.WriteAllText(path, json);
            return path;
        }

        private static string Mutate(string from, string to)
        {
            if (!BaseConfig.Contains(from, StringComparison.Ordinal)) throw new InvalidOperationException("Test fixture does not contain: " + from);
            return BaseConfig.Replace(from, to, StringComparison.Ordinal);
        }

        private static NBodySystem BuildBaseSystem(IPairLaw law)
        {
            NBodySystem system = new NBodySystem(2, law);
            system.AddParticle(1.0, new VecN(1.0, 0.0), new VecN(0.0, 0.5));
            system.AddParticle(1.0, new VecN(-1.0, 0.0), new VecN(0.0, -0.5));
            return system;
        }

        private static List<double[]> ExpectedRows(List<NBodyDiagnostics> diagnostics)
        {
            List<double[]> rows = new List<double[]>();
            foreach (NBodyDiagnostics d in diagnostics)
                rows.Add(new[] { (double)d.Step, d.Time, d.Kinetic, d.Potential, d.Total, d.Momentum[0], d.Momentum[1] });
            return rows;
        }

        private static void AssertRowsEqual(IReadOnlyList<double[]> actual, List<double[]> expected, string label)
        {
            Assert(actual.Count == expected.Count, $"{label}: row count {actual.Count} != {expected.Count}.");
            for (int r = 0; r < expected.Count; r++)
                for (int c = 0; c < expected[r].Length; c++)
                    Assert(actual[r][c] == expected[r][c], $"{label}: row {r} column {c} differs ({actual[r][c]} vs {expected[r][c]}).");
        }

        // ---------- tests ----------

        private static void TestSeededRandom()
        {
            SeededRandom a = new SeededRandom(42);
            SeededRandom b = new SeededRandom(42);
            SeededRandom c = new SeededRandom(43);
            bool differs = false;
            for (int i = 0; i < 100; i++)
            {
                ulong x = a.NextUInt64();
                Assert(x == b.NextUInt64(), "Same seed must give the same sequence.");
                if (x != c.NextUInt64()) differs = true;
            }
            Assert(differs, "Different seeds should give different sequences.");

            Sampler sampler = new Sampler(42);
            SeededRandom shared = new SeededRandom(42);
            for (int i = 0; i < 100; i++)
                Assert(sampler.NextUInt64() == shared.NextUInt64(), "Sampler must match SeededRandom output bit for bit.");
        }

        private static void TestConfigValidation()
        {
            SimConfig valid = SimConfig.Parse(BaseConfig);
            Assert(valid.Dimensions == 2 && valid.Steps == 200 && valid.Seed == 7, "Valid config should parse.");

            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"module\": \"nbody\"", "\"module\": \"fluid\"")), "Unknown module.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"dimensions\": 2", "\"dimensions\": 0")), "Dimension zero.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"dt\": 0.01", "\"dt\": 0")), "Non-positive dt.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"steps\": 200", "\"steps\": 0")), "Zero steps.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"steps\": 200", "\"steps\": 20000000")), "Steps over limit.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"seed\": 7,", "")), "Missing seed.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"seed\": 7,", "\"seed\": 7, \"bogus\": 1,")), "Unknown field.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"outputDir\": \"out\"", "\"outputDir\": \"/abs/out\"")), "Rooted outputDir.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"runName\": \"run1\"", "\"runName\": \"../x\"")), "Bad run name.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"format\": \"csv\"", "\"format\": \"xml\"")), "Bad format.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"diagnosticsEvery\": 10", "\"diagnosticsEvery\": 0")), "Zero diagnostics interval.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"dimensions\": 2,", "\"dimensions\": 2, \"softening\": -1,")), "Negative softening.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"laws\": { \"pairForce\": \"Newtonian gravity\" },", "")), "Missing law.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"pairForce\"", "\"drag\"")), "Unknown law role.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("[1.0, 0.0]", "[1.0]")), "Position length mismatch.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(Mutate("\"dimensions\": 2", "\"dimensions\": 3")), "Dimension mismatch with particles.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse("{ not json"), "Malformed JSON.");
        }

        private static void TestCsvRunReadBack()
        {
            string dir = TempDir();
            try
            {
                string config = WriteConfig(dir, BaseConfig);
                SimRunResult result = SimRunner.Run(config, dir);
                Assert(result.Format == "csv" && result.RowCount == 21, $"Expected 21 rows (200 steps every 10), got {result.RowCount}.");

                SimResultTable table = SimResultFile.ReadCsv(result.FilePath);
                Assert(table.Columns.Count == 7 && table.Columns[0] == "step" && table.Columns[6] == "momentum_1", "CSV header is wrong.");

                List<NBodyDiagnostics> direct = BuildBaseSystem(new NewtonianGravity()).Simulate(0.01, 200, 10);
                AssertRowsEqual(table.Rows, ExpectedRows(direct), "CSV");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestBinaryRunReadBack()
        {
            string dir = TempDir();
            try
            {
                string config = WriteConfig(dir, BaseConfig.Replace("\"format\": \"csv\"", "\"format\": \"bin\"", StringComparison.Ordinal));
                SimRunResult result = SimRunner.Run(config, dir);
                Assert(result.FilePath.EndsWith("run1.bin", StringComparison.Ordinal), "Binary result should use the .bin extension.");

                SimResultTable table = SimResultFile.ReadBinary(result.FilePath);
                List<NBodyDiagnostics> direct = BuildBaseSystem(new NewtonianGravity()).Simulate(0.01, 200, 10);
                AssertRowsEqual(table.Rows, ExpectedRows(direct), "binary");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestRunReproducible()
        {
            string dir = TempDir();
            try
            {
                string configA = WriteConfig(dir, BaseConfig.Replace("\"runName\": \"run1\"", "\"runName\": \"a\"", StringComparison.Ordinal), "a.json");
                string configB = WriteConfig(dir, BaseConfig.Replace("\"runName\": \"run1\"", "\"runName\": \"b\"", StringComparison.Ordinal), "b.json");
                SimRunResult a = SimRunner.Run(configA, dir);
                SimRunResult b = SimRunner.Run(configB, dir);
                Assert(File.ReadAllBytes(a.FilePath).AsSpan().SequenceEqual(File.ReadAllBytes(b.FilePath)),
                    "The same configuration must produce byte-identical output.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestOutputPathEscape()
        {
            string root = Path.Combine(TempDir(), "root");
            try
            {
                Directory.CreateDirectory(root);
                AssertThrows<SimConfigException>(() => SimRunner.ResolveOutputDirectory(root, "../escape"), "Parent escape must be rejected.");
                AssertThrows<SimConfigException>(() => SimRunner.ResolveOutputDirectory(root, "a/../../escape"), "Nested escape must be rejected.");
                AssertThrows<SimConfigException>(() => SimRunner.ResolveOutputDirectory(root, "../rootX"), "Sibling with a shared name prefix must be rejected.");
                AssertThrows<SimConfigException>(() => SimRunner.ResolveOutputDirectory(root, "."), "Root itself must be rejected.");
                string inside = SimRunner.ResolveOutputDirectory(root, "sub/dir");
                Assert(inside.StartsWith(Path.GetFullPath(root), StringComparison.Ordinal), "Inside path must stay under the root.");
            }
            finally
            {
                Cleanup(Path.GetDirectoryName(root)!);
            }
        }

        private static void TestBinaryCorruption()
        {
            string dir = TempDir();
            try
            {
                string path = Path.Combine(dir, "good.bin");
                SimResultFile.WriteBinary(path, new SimResultTable(new[] { "a", "b" }, new List<double[]> { new[] { 1.0, 2.0 }, new[] { 3.0, 4.0 } }));
                byte[] bytes = File.ReadAllBytes(path);

                byte[] badMagic = (byte[])bytes.Clone();
                badMagic[0] = (byte)'X';
                string badMagicPath = Path.Combine(dir, "magic.bin");
                File.WriteAllBytes(badMagicPath, badMagic);
                AssertThrows<InvalidDataException>(() => SimResultFile.ReadBinary(badMagicPath), "Bad magic must be rejected.");

                string truncatedPath = Path.Combine(dir, "truncated.bin");
                File.WriteAllBytes(truncatedPath, bytes.AsSpan(0, bytes.Length - 8).ToArray());
                AssertThrows<InvalidDataException>(() => SimResultFile.ReadBinary(truncatedPath), "Truncated data must be rejected.");

                string trailingPath = Path.Combine(dir, "trailing.bin");
                File.WriteAllBytes(trailingPath, [.. bytes, 0]);
                AssertThrows<InvalidDataException>(() => SimResultFile.ReadBinary(trailingPath), "Trailing bytes must be rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestAtomicWriteNoTemp()
        {
            string dir = TempDir();
            try
            {
                string config = WriteConfig(dir, BaseConfig);
                SimRunner.Run(config, dir);
                string[] files = Directory.GetFiles(Path.Combine(dir, "out"));
                Assert(files.Length == 1 && Path.GetFileName(files[0]) == "run1.csv", "Only the result file should remain after a run.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestExpressionLawMatchesGravity()
        {
            ExpressionPairLaw expr = ExpressionPairLaw.Parse("expr-gravity", GravityText);
            NewtonianGravity builtin = new NewtonianGravity();
            double[][] points = { new[] { 2.0, 1.5, 0.5 }, new[] { 0.3, 1.0, 2.0 }, new[] { 10.0, 0.7, 0.9 } };
            foreach (double[] p in points)
            {
                AssertEqual(expr.Force(p[0], p[1], p[2]), builtin.Force(p[0], p[1], p[2]), "Expression force must match built-in gravity.", 1e-12);
                AssertEqual(expr.Potential(p[0], p[1], p[2]), builtin.Potential(p[0], p[1], p[2]), "Expression potential must match built-in gravity.", 1e-12);
            }
        }

        private static void TestExpressionLawRejectsBadText()
        {
            AssertThrows<SimConfigException>(() => ExpressionPairLaw.Parse("one-line", "m1*m2/r^2"), "One line must be rejected.");
            AssertThrows<SimConfigException>(() => ExpressionPairLaw.Parse("empty-line", "m1*m2/r^2\n   "), "Blank potential line must be rejected.");
            AssertThrows<SimConfigException>(() => ExpressionPairLaw.Parse("unknown-var", "m1*q/r^2\n-m1*m2/r"), "Unknown variable must be rejected.");
            AssertThrows<SimConfigException>(() => ExpressionPairLaw.Parse("bad-syntax", "m1*m2/(r^2\n-m1*m2/r"), "Syntax error must be rejected.");
        }

        private static void TestExpressionLawSampling()
        {
            AssertThrows<SimConfigException>(() => ExpressionPairLaw.Parse("singular", "-1/(r-2)^2\n-1/(r-2)"),
                "A law with a singularity at the second sampled radius must be rejected.");
            ExpressionPairLaw valid = ExpressionPairLaw.Parse("sampled-gravity", GravityText);
            Assert(double.IsFinite(valid.Force(2.0, 1.0, 1.0)), "Valid laws are finite at every sampled radius.");
        }

        private static void TestRunWithExpressionLaw()
        {
            string dir = TempDir();
            try
            {
                string exprConfig = WriteConfig(dir, Mutate("\"Newtonian gravity\"", "\"expr-gravity\""), "expr.json");
                string builtinConfig = WriteConfig(dir, BaseConfig.Replace("\"runName\": \"run1\"", "\"runName\": \"builtin\"", StringComparison.Ordinal), "builtin.json");

                SimRunResult exprRun = SimRunner.Run(exprConfig, dir, label => label == "expr-gravity" ? GravityText : null);
                SimRunResult builtinRun = SimRunner.Run(builtinConfig, dir);

                SimResultTable fromExpr = SimResultFile.ReadCsv(exprRun.FilePath);
                SimResultTable fromBuiltin = SimResultFile.ReadCsv(builtinRun.FilePath);
                AssertRowsEqual(fromExpr.Rows, new List<double[]>(fromBuiltin.Rows), "expression law run");

                AssertThrows<SimConfigException>(() => SimRunner.Run(exprConfig, dir, _ => null), "Unknown law label must be rejected.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestLongLabelPersists()
        {
            string dir = TempDir();
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                Guid senseId = Guid.NewGuid();
                core.AddTrustedSense(new SenseBox(senseId));

                // 200,000 ASCII characters plus delimiters, a BMP multi-byte character, and a surrogate pair (4-byte UTF-8).
                string label = "law|gravity|" + new string('x', 200_000) + "|é€𝄞";
                Guid nodeId = Guid.NewGuid();
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.StageNode(new Node(nodeId, NodeTargetKind.Sense, senseId, label));
                    batch.Commit();
                }

                core.StreamTrustedDictionariesToDisk(dir);
                core.ResetCore();
                core.InitializeCore();
                core.StreamTrustedDictionariesFromDisk(dir);

                Node? reloaded = core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseId, label);
                Assert(reloaded != null, "A long labeled node should be found by its exact label after reload.");
                Assert(reloaded!.GetNodeID() == nodeId, "The reloaded node should keep its ID.");
                Assert(reloaded.GetLabel() == label, "The reloaded label should match byte for byte.");
            }
            finally
            {
                core.ResetCore();
                Cleanup(dir);
            }
        }

        private static void TestOverLimitLabelFails()
        {
            string dir = TempDir();
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                Guid senseId = Guid.NewGuid();
                core.AddTrustedSense(new SenseBox(senseId));
                string label = new string('y', 1_048_577);
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.StageNode(new Node(Guid.NewGuid(), NodeTargetKind.Sense, senseId, label));
                    batch.Commit();
                }

                bool threw = false;
                try
                {
                    core.StreamTrustedDictionariesToDisk(dir);
                }
                catch (Exception)
                {
                    threw = true;
                }
                Assert(threw, "A label above 1 MiB must not be saved silently.");
            }
            finally
            {
                core.ResetCore();
                Cleanup(dir);
            }
        }

        private static void TestFailedSaveKeepsStore()
        {
            string dir = TempDir();
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                Guid goodSense = Guid.NewGuid();
                core.AddTrustedSense(new SenseBox(goodSense));
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.StageNode(new Node(Guid.NewGuid(), NodeTargetKind.Sense, goodSense, "good-label"));
                    batch.Commit();
                }
                core.StreamTrustedDictionariesToDisk(dir);

                // Second state: an oversized label that cannot be saved.
                Guid badSense = Guid.NewGuid();
                core.AddTrustedSense(new SenseBox(badSense));
                using (LRD_Core.ReasoningWriteBatch batch = core.BeginReasoningWriteBatch())
                {
                    batch.StageNode(new Node(Guid.NewGuid(), NodeTargetKind.Sense, badSense, new string('z', 1_048_577)));
                    batch.Commit();
                }
                bool threw = false;
                try
                {
                    core.StreamTrustedDictionariesToDisk(dir);
                }
                catch (Exception)
                {
                    threw = true;
                }
                Assert(threw, "The oversized save must fail.");

                // Reload from disk: the earlier store must still be there, and the failed state must not be.
                core.ResetCore();
                core.InitializeCore();
                core.StreamTrustedDictionariesFromDisk(dir);
                Assert(core.GetTrustedNodeByTarget(NodeTargetKind.Sense, goodSense, "good-label") != null,
                    "The previous store must still load after a failed save.");
                Assert(core.GetTrustedSenseBox(badSense) == null,
                    "Data from the failed save must not appear on disk.");
            }
            finally
            {
                core.ResetCore();
                Cleanup(dir);
            }
        }

        private static string GraphConfig(string runName, string graphDir = "graph")
        {
            return BaseConfig
                .Replace("\"runName\": \"run1\"", "\"runName\": \"" + runName + "\"", StringComparison.Ordinal)
                .Replace("\"outputDir\": \"out\",", "\"outputDir\": \"out\", \"graphDir\": \"" + graphDir + "\",", StringComparison.Ordinal)
                .Replace("\"Newtonian gravity\"", "\"gravity-expr\"", StringComparison.Ordinal);
        }

        private static List<NodeLink> ParamLinks(LRD_Core core, string label)
        {
            return core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning, SimGraphBridge.RunAuthor, 0.0, null)
                .Where(link => link.Label == label).ToList();
        }

        private static void TestGraphLaw()
        {
            string dir = TempDir();
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                SimGraphBridge.RegisterLaw(core, "gravity-expr", GravityText);
                Assert(SimGraphBridge.FindLawText(core, "gravity-expr") == GravityText, "A registered law should be found with its text.");
                SimGraphBridge.RegisterLaw(core, "gravity-expr", GravityText);
                AssertThrows<SimConfigException>(() => SimGraphBridge.RegisterLaw(core, "gravity-expr", "-m1/r^2\n-m1/r"),
                    "A name cannot be re-registered with different text.");
                AssertThrows<SimConfigException>(() => SimGraphBridge.RegisterLaw(core, "bad|name", GravityText), "'|' is not allowed in a law name.");
                AssertThrows<SimConfigException>(() => SimGraphBridge.RegisterLaw(core, "pipe-text", "m1|m2/r^2\n-m1*m2/r"), "'|' is not allowed in law text.");
                Assert(SimGraphBridge.FindLawText(core, "absent") == null, "An unknown law should not be found.");

                core.StreamTrustedDictionariesToDisk(dir);
                core.ResetCore();
                core.InitializeCore();
                core.StreamTrustedDictionariesFromDisk(dir);
                Assert(SimGraphBridge.FindLawText(core, "gravity-expr") == GravityText, "The law should persist through the store.");
            }
            finally
            {
                core.ResetCore();
                Cleanup(dir);
            }
        }

        private static void TestBuiltInLawNameCollision()
        {
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                AssertThrows<SimConfigException>(() => SimGraphBridge.RegisterLaw(core, "Newtonian gravity", GravityText),
                    "The Newtonian gravity label must stay reserved.");
                AssertThrows<SimConfigException>(() => SimGraphBridge.RegisterLaw(core, "Coulomb", GravityText),
                    "The Coulomb label must stay reserved.");
                SimGraphBridge.RegisterLaw(core, "newtonian gravity", GravityText);
            }
            finally
            {
                core.ResetCore();
            }
        }

        private static void TestGraphRunRecordsAndPersists()
        {
            string dir = TempDir();
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                SimGraphBridge.RegisterLaw(core, "gravity-expr", GravityText);
                core.StreamTrustedDictionariesToDisk(Path.Combine(dir, "graph"));
                core.ResetCore();

                SimRunResult result = SimGraphBridge.RunWithGraph(SimConfig.Parse(GraphConfig("g1")), dir);
                Assert(result.RowCount == 21, "The graph run should write the same 21 rows.");

                core.InitializeCore();
                core.StreamTrustedDictionariesFromDisk(Path.Combine(dir, "graph"));
                List<NodeLink> links = core.GetAllTrustedLinks(NodeRelationType.Custom, NodeLinkOrigin.Reasoning, SimGraphBridge.RunAuthor, 0.0, null);
                Assert(links.Count == 12, $"Expected 12 run links (9 parameters, 3 summaries), got {links.Count}.");
                Assert(links.All(link => link.SourceNodeId == link.TargetNodeId), "Run links should be self-links on the run node.");
                Assert(links.All(link => link.Weight == 1.0), "Run link weights should be 1.0.");
                Assert(ParamLinks(core, "param|dt|0.01").Count == 1, "The dt parameter should be recorded once.");
                Assert(ParamLinks(core, "param|pairForce|gravity-expr").Count == 1, "The law label should be recorded.");
                Assert(ParamLinks(core, "summary|rows|21").Count == 1, "The row count summary should be recorded.");
                NodeLink fileLink = links.Single(link => link.Label != null && link.Label.StartsWith("file|", StringComparison.Ordinal));
                Assert(fileLink.Label!.EndsWith("g1.csv", StringComparison.Ordinal), "The result file path should be recorded.");
                Assert(File.Exists(fileLink.Label.Substring("file|".Length)), "The recorded result file path should still exist after the graph save.");
                Assert(SimGraphBridge.FindLawText(core, "gravity-expr") == GravityText, "The law should still resolve after the graph run.");
            }
            finally
            {
                core.ResetCore();
                Cleanup(dir);
            }
        }

        private static void TestIdenticalGraphRuns()
        {
            string dir = TempDir();
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                SimGraphBridge.RegisterLaw(core, "gravity-expr", GravityText);
                core.StreamTrustedDictionariesToDisk(Path.Combine(dir, "graph"));
                core.ResetCore();

                SimGraphBridge.RunWithGraph(SimConfig.Parse(GraphConfig("g2")), dir);
                SimGraphBridge.RunWithGraph(SimConfig.Parse(GraphConfig("g3")), dir);

                core.InitializeCore();
                core.StreamTrustedDictionariesFromDisk(Path.Combine(dir, "graph"));
                List<NodeLink> dt = ParamLinks(core, "param|dt|0.01");
                Assert(dt.Count == 2, "Two identical runs should record two dt links.");
                Assert(dt[0].SourceNodeId != dt[1].SourceNodeId, "Each run needs its own run node.");
            }
            finally
            {
                core.ResetCore();
                Cleanup(dir);
            }
        }

        private static void TestGraphDirEscape()
        {
            string dir = TempDir();
            try
            {
                AssertThrows<SimConfigException>(() => SimGraphBridge.RunWithGraph(SimConfig.Parse(GraphConfig("g4", "../graph")), dir),
                    "A graphDir outside the output root must be rejected.");
                AssertThrows<SimConfigException>(() => SimConfig.Parse(GraphConfig("g5", "/abs/graph")),
                    "A rooted graphDir must be rejected at parse time.");
            }
            finally
            {
                Cleanup(dir);
            }
        }

        private static void TestGraphOutputOverlap()
        {
            AssertThrows<SimConfigException>(() => SimConfig.Parse(GraphConfig("g6", "out")),
                "The graph directory must not equal the result directory.");
            AssertThrows<SimConfigException>(() => SimConfig.Parse(GraphConfig("g7", "out/nested")),
                "The graph directory must not sit inside the result directory.");
            string nestedOutput = GraphConfig("g8").Replace("\"outputDir\": \"out\",", "\"outputDir\": \"graph/nested\",", StringComparison.Ordinal);
            AssertThrows<SimConfigException>(() => SimConfig.Parse(nestedOutput),
                "The result directory must not sit inside the graph directory.");
        }

        private static void TestSimEntryExitCodes()
        {
            using StringWriter stdout = new StringWriter();
            using StringWriter stderr = new StringWriter();
            Assert(SimEntry.IsSimMode(new[] { "--sim", "x.json" }), "--sim must select headless mode.");
            Assert(!SimEntry.IsSimMode(Array.Empty<string>()), "No arguments must open the window.");

            Assert(SimEntry.Run(new[] { "--sim" }, Path.GetTempPath(), stdout, stderr) == 1, "Missing path must fail.");

            string dir = TempDir();
            try
            {
                string config = WriteConfig(dir, BaseConfig);
                int ok = SimEntry.Run(new[] { "--sim", config }, dir, stdout, stderr);
                Assert(ok == 0 && File.Exists(Path.Combine(dir, "out", "run1.csv")), "A valid run must return 0 and write the file.");

                int bad = SimEntry.Run(new[] { "--sim", Path.Combine(dir, "missing.json") }, dir, stdout, stderr);
                Assert(bad == 1 && stderr.ToString().Contains("not found", StringComparison.Ordinal), "A missing config must return 1 with a message.");
            }
            finally
            {
                Cleanup(dir);
            }
        }
    }
}
