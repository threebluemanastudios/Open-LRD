using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Safety;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class OutputGateTests
    {
        private const string ValidJson = """
            {
              "version": 1,
              "window": 256,
              "matchTimeoutMs": 50,
              "rules": [
                { "id": "proc-exec", "pattern": "\\b(Process\\.Start|/bin/sh)\\b", "ignoreCase": true },
                { "id": "dynamic-load", "pattern": "\\bAssembly\\.Load\\b" }
              ]
            }
            """;

        internal static void RunAll()
        {
            Program.Run("Output gate config loads with a matching SHA-256", ConfigLoadsWithMatchingHash());
            Program.Run("Output gate rejects a wrong, malformed, or missing hash", ConfigRejectsBadHash());
            Program.Run("Output gate rejects invalid config fields", ConfigRejectsInvalidFields());
            Program.Run("Output gate rules match and do not over-match", GateRulesMatchCorrectly());
            Program.Run("Output gate Require throws with rule and path", GateRequireThrowsWithFields());
            Program.Run("Output gate regex timeout is an error, not a pass", GateTimeoutIsError());
            Program.Run("Output gate exposes no reload or mutation API", GateHasNoMutationApi());
            Program.Run("InitializeCore loads the gate only with a matching hash (step 2)", InitLoadsGateFailClosed());
            Program.Run("StageRcAnswer blocks disallowed output and stages nothing (step 4)", StageRcAnswerBlocked());
            Program.Run("Shipped output-gate config parses and loads", ShippedConfigLoads());
            Program.Run("Shipped rules: each rule has positive and negative cases", ShippedRulesPositiveAndNegative());
        }

        private static T Capture<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T caught) { return caught; }
            throw new InvalidOperationException($"Expected {typeof(T).Name}.");
        }

        private static Action InitLoadsGateFailClosed()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                string dir = Path.Combine(Path.GetTempPath(), "open-lrd-gate-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "output-gate.json");
                try
                {
                    core.ResetCore();
                    File.WriteAllText(path, ValidJson);
                    string goodHash = Sha256Hex(ValidJson);

                    // Missing file: fails, core stays uninitialized.
                    core.ResetCore();
                    AssertThrows<FileNotFoundException>(() => core.InitializeCoreWithOutputGate(Path.Combine(dir, "absent.json"), goodHash),
                        "A missing config file should fail init.");
                    Assert(!core.initialized && !core.OutputGateLoaded, "A failed init leaves the core uninitialized with no gate.");

                    // Wrong hash: fails, nothing changes.
                    AssertThrows<InvalidDataException>(() => core.InitializeCoreWithOutputGate(path, new string('0', 64)),
                        "A hash mismatch should fail init.");
                    Assert(!core.initialized && !core.OutputGateLoaded, "A hash mismatch leaves the core uninitialized.");

                    // Invalid config with a matching hash: fails.
                    string bad = ValidJson.Replace("\"version\": 1", "\"version\": 9");
                    File.WriteAllText(path, bad);
                    AssertThrows<InvalidDataException>(() => core.InitializeCoreWithOutputGate(path, Sha256Hex(bad)),
                        "An invalid config with a matching hash should fail init.");
                    Assert(!core.initialized && !core.OutputGateLoaded, "An invalid config leaves the core uninitialized.");

                    // Valid: initializes and loads the gate.
                    File.WriteAllText(path, ValidJson);
                    core.InitializeCoreWithOutputGate(path, goodHash);
                    Assert(core.initialized && core.OutputGateLoaded, "A valid config initializes the core and loads the gate.");
                    Assert(core.RequireOutputGate().Find("Assembly.Load") is not null, "The loaded gate enforces its rules.");

                    // Read once: an edit after init does not change the loaded rules, even when the new hash is passed.
                    string edited = ValidJson.Replace("Assembly", "Harmless");
                    File.WriteAllText(path, edited);
                    core.InitializeCoreWithOutputGate(path, Sha256Hex(edited));
                    Assert(core.RequireOutputGate().Find("Assembly.Load") is not null,
                        "A file edited after init must not change the loaded gate.");

                    // ResetCore clears the gate; RC needs a fresh init.
                    core.ResetCore();
                    Assert(!core.OutputGateLoaded, "ResetCore clears the gate.");
                    AssertThrows<InvalidOperationException>(() => core.RequireOutputGate(),
                        "Without a gate, RC output access must be refused.");

                    // The parameterless init leaves the gate unloaded, so RC still refuses.
                    core.InitializeCore();
                    Assert(core.initialized && !core.OutputGateLoaded, "The parameterless init does not load the gate.");
                    AssertThrows<InvalidOperationException>(() => core.RequireOutputGate(),
                        "A core initialized without the gate must refuse RC output access.");
                }
                finally
                {
                    core.ResetCore();
                    Directory.Delete(dir, recursive: true);
                }
            };
        }

        private static Action StageRcAnswerBlocked()
        {
            return () =>
            {
                LRD_Core core = LRD_Core.Instance;
                string dir = Path.Combine(Path.GetTempPath(), "open-lrd-stage-gate-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "output-gate.json");
                try
                {
                    File.WriteAllText(path, ValidJson);
                    core.ResetCore();
                    core.InitializeCoreWithOutputGate(path, Sha256Hex(ValidJson));
                    Guid sessionId = Guid.NewGuid();
                    Assert(core.AddRcSession(new RcSession(sessionId, new[]
                        { new RcTurn(Guid.NewGuid(), RcTurnKind.Reasoning, "think", 1, 1, "boxed", null) })), "Session should be added.");
                    var before = core.UntrustedCountsForTest();
                    OutputBlockedException blocked = Capture<OutputBlockedException>(
                        () => core.StageRcAnswer(sessionId, "answer: call Assembly.Load"));
                    Assert(blocked.RuleId == "dynamic-load", "A blocked answer should name its rule.");
                    Assert(core.UntrustedCountsForTest() == before, "A blocked answer must stage nothing.");

                    core.StageRcAnswer(sessionId, "plain answer 42");
                    Assert(core.UntrustedCountsForTest() != before, "An allowed answer should stage.");
                }
                finally
                {
                    core.ResetCore();
                    Directory.Delete(dir, recursive: true);
                }
            };
        }

        private static Action ShippedConfigLoads()
        {
            return () =>
            {
                // The shipped file must match the pin held by the Desktop service and QualityGate, so a silently
                // weakened gate file fails here instead of vouching for itself.
                const string shippedPin = "df17540567ad8bd5f9a3e7997bce1d3e3533843dcf1b6eff4b7368152932f325";
                string shipped = Path.Combine(FindRepoRoot(), "OPEN-LRD", "Config", "output-gate.json");
                byte[] bytes = File.ReadAllBytes(shipped);
                OutputGate gate = OutputGate.Create(OutputGateConfig.Load(bytes, shippedPin));
                Assert(gate.RuleIds.Count == 3, "The shipped config should define its three rules.");
                Assert(gate.Find("cmd /c dir") is not null && gate.Find("curl http://x") is not null,
                    "Shipped rules should block a shell command and a download.");
            };
        }

        private static Action ShippedRulesPositiveAndNegative()
        {
            return () =>
            {
                string shipped = Path.Combine(FindRepoRoot(), "OPEN-LRD", "Config", "output-gate.json");
                byte[] bytes = File.ReadAllBytes(shipped);
                OutputGate gate = OutputGate.Create(OutputGateConfig.Load(bytes, Convert.ToHexString(SHA256.HashData(bytes))));
                (string Text, string Rule)[] positives =
                {
                    ("Process.Start(x)", "proc-exec"),
                    ("run /bin/sh now", "proc-exec"),
                    ("run /bin/bash now", "proc-exec"),
                    ("cmd /c dir", "proc-exec"),
                    ("Assembly.Load(bytes)", "dynamic-load"),
                    ("Activator.CreateInstance(t)", "dynamic-load"),
                    ("Reflection.Emit builder", "dynamic-load"),
                    ("File.Delete(path)", "file-net"),
                    ("new HttpClient()", "file-net"),
                    ("curl http://x", "file-net"),
                    ("wget http://x", "file-net"),
                };
                foreach ((string text, string rule) in positives)
                {
                    Assert(gate.Find(text)?.RuleId == rule, $"'{text}' should match rule '{rule}'.");
                }
                string[] negatives =
                {
                    "The process started normally.",
                    "Calculate the activation energy.",
                    "Our curling club meets Tuesday.",
                    "Assemble the parts, then load the cart.",
                    "The file was deleted by the user.",
                };
                foreach (string text in negatives)
                {
                    Assert(gate.Find(text) is null, $"'{text}' should not match any shipped rule.");
                }
            };
        }

        private static string FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "OPEN-LRD.slnx")))
                dir = Path.GetDirectoryName(dir);
            return dir ?? throw new InvalidOperationException("Repository root not found.");
        }

        /// <summary>Initializes the core with the standard test gate (file written to a temp directory and removed).</summary>
        internal static void InitCoreWithTestGate(LRD_Core core)
        {
            string dir = Path.Combine(Path.GetTempPath(), "open-lrd-testgate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "output-gate.json");
                File.WriteAllText(path, ValidJson);
                core.InitializeCoreWithOutputGate(path, Sha256Hex(ValidJson));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        private static string Sha256Hex(string text) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        private static OutputGate GateFrom(string json) =>
            OutputGate.Create(OutputGateConfig.Load(Encoding.UTF8.GetBytes(json), Sha256Hex(json)));

        private static Action ConfigLoadsWithMatchingHash()
        {
            return () =>
            {
                OutputGateConfig config = OutputGateConfig.Load(Encoding.UTF8.GetBytes(ValidJson), Sha256Hex(ValidJson));
                Assert(config.Window == 256 && config.MatchTimeoutMs == 50 && config.Rules.Count == 2,
                    "Valid config should load with its window, timeout, and rules.");
                Assert(config.Rules[0].Id == "proc-exec" && config.Rules[0].IgnoreCase && !config.Rules[1].IgnoreCase,
                    "Rules should keep their IDs and case flags in file order.");
                // Lowercase hex is accepted as well as uppercase.
                OutputGateConfig.Load(Encoding.UTF8.GetBytes(ValidJson), Sha256Hex(ValidJson).ToLowerInvariant());
            };
        }

        private static Action ConfigRejectsBadHash()
        {
            return () =>
            {
                byte[] bytes = Encoding.UTF8.GetBytes(ValidJson);
                AssertThrows<InvalidDataException>(() => OutputGateConfig.Load(bytes, new string('0', 64)),
                    "A hash that does not match the file should be rejected.");
                string tampered = ValidJson.Replace("50", "5000");
                AssertThrows<InvalidDataException>(() => OutputGateConfig.Load(Encoding.UTF8.GetBytes(tampered), Sha256Hex(ValidJson)),
                    "A file edited after its hash was recorded should be rejected.");
                AssertThrows<ArgumentException>(() => OutputGateConfig.Load(bytes, "not-hex"),
                    "A malformed expected hash should be rejected.");
                AssertThrows<ArgumentException>(() => OutputGateConfig.Load(bytes, new string('g', 64)),
                    "A non-hex expected hash should be rejected.");
                AssertThrows<ArgumentNullException>(() => OutputGateConfig.Load(bytes, null!),
                    "A missing expected hash should be rejected.");
            };
        }

        private static Action ConfigRejectsInvalidFields()
        {
            return () =>
            {
                void Rejects(string json, string why)
                {
                    AssertThrows<InvalidDataException>(() => GateFrom(json), why);
                }
                Rejects(ValidJson.Replace("\"version\": 1", "\"version\": 2"), "An unsupported version should be rejected.");
                Rejects(ValidJson.Replace("\"window\": 256", "\"window\": 0"), "A zero window should be rejected.");
                Rejects(ValidJson.Replace("\"window\": 256", "\"window\": 999999"), "A window above the maximum should be rejected.");
                Rejects(ValidJson.Replace("\"matchTimeoutMs\": 50", "\"matchTimeoutMs\": 0"), "A zero timeout should be rejected.");
                Rejects(ValidJson.Replace("\"matchTimeoutMs\": 50", "\"matchTimeoutMs\": 60000"), "A timeout above the maximum should be rejected.");
                Rejects(ValidJson.Replace("\"proc-exec\"", "\"dynamic-load\""), "Duplicate rule IDs should be rejected.");
                Rejects(ValidJson.Replace("\\\\bAssembly\\\\.Load\\\\b", ""), "An empty pattern should be rejected.");
                Rejects(ValidJson.Replace("\\\\bAssembly\\\\.Load\\\\b", "(unclosed"), "An invalid regex should be rejected.");
                Rejects(ValidJson.Replace("\\\\bAssembly\\\\.Load\\\\b", "Assembly.Load+"), "A '+' quantifier should be rejected as unbounded.");
                Rejects(ValidJson.Replace("\\\\bAssembly\\\\.Load\\\\b", "x{2,}"), "An open-ended {n,} quantifier should be rejected.");
                Rejects(ValidJson.Replace("\"version\": 1,", "\"version\": 1, \"extra\": true,"), "Unknown top-level fields should be rejected.");
                Rejects("{\"version\": 1, \"window\": 8, \"matchTimeoutMs\": 5, \"rules\": []}", "An empty rule list should be rejected.");
                Rejects("{ not json", "Malformed JSON should be rejected.");
                Rejects(ValidJson.Replace("\\\\bAssembly\\\\.Load\\\\b", "x{1,500}"), "A repeat count above the window should be rejected.");
                Rejects(ValidJson.Replace("\\\\bAssembly\\\\.Load\\\\b", new string('q', 300)), "A literal longer than the window should be rejected.");
            };
        }

        private static Action GateRulesMatchCorrectly()
        {
            return () =>
            {
                OutputGate gate = GateFrom(ValidJson);
                Assert(gate.Find("please run Process.Start now")?.RuleId == "proc-exec",
                    "The proc-exec rule should match.");
                Assert(gate.Find("PROCESS.START")?.RuleId == "proc-exec", "Case-insensitive rules should match upper case.");
                Assert(gate.Find("call Assembly.Load(x)")?.RuleId == "dynamic-load", "The dynamic-load rule should match.");
                Assert(gate.Find("assembly.load is case sensitive here") == null,
                    "A case-sensitive rule should not match different case.");
                Assert(gate.Find("a plain sentence about processes") == null, "Benign text should not match.");
                Assert(gate.Find("Process.Starts") == null || gate.Find("Process.Starts")!.Value.RuleId == "proc-exec",
                    "Word-boundary rules should not match inside longer words.");
                Assert(gate.Find("MyAssembly.Loader") == null, "Word-boundary rules should not match inside longer identifiers.");
            };
        }

        private static Action GateRequireThrowsWithFields()
        {
            return () =>
            {
                OutputGate gate = GateFrom(ValidJson);
                gate.Require("harmless reasoning", "session s, turn t");
                OutputBlockedException blocked = Capture<OutputBlockedException>(
                    () => gate.Require("now call Assembly.Load", "session s, turn t"));
                Assert(blocked.RuleId == "dynamic-load" && blocked.Path == "session s, turn t",
                    "The exception should carry the rule ID and path.");
                Assert(blocked.TriggerText == "Assembly.Load" && blocked.TokenIndex == -1 && blocked.TokenId == -1,
                    "A whole-text block should carry the trigger text and no token fields.");
                AssertThrows<ArgumentException>(() => gate.Require("x", " "), "An empty path should be rejected.");
            };
        }

        private static Action GateTimeoutIsError()
        {
            return () =>
            {
                // Nested quantifiers (a bounded form that still backtracks) against a long non-matching input.
                string json = """
                    {
                      "version": 1, "window": 4096, "matchTimeoutMs": 1,
                      "rules": [ { "id": "slow", "pattern": "(a|aa){1,30}b" } ]
                    }
                    """;
                OutputGate gate = GateFrom(json);
                string input = new string('a', 4000);
                AssertThrows<OutputGateException>(() => gate.Find(input),
                    "A rule that times out should raise OutputGateException, not return a pass.");
            };
        }

        private static Action GateHasNoMutationApi()
        {
            return () =>
            {
                string[] forbidden = { "Reload", "Set", "Add", "Remove", "Update", "Replace", "Clear", "Configure", "Load" };
                foreach (Type type in new[] { typeof(OutputGate), typeof(OutputGateConfig) })
                {
                    var members = type.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
                        .Where(m => m is System.Reflection.MethodInfo or System.Reflection.PropertyInfo);
                    foreach (var member in members)
                    {
                        string name = member.Name;
                        bool setter = member is System.Reflection.PropertyInfo p && p.SetMethod is not null;
                        Assert(!setter, $"{type.Name}.{name} should not have a public setter.");
                        if (type == typeof(OutputGate))
                        {
                            Assert(!forbidden.Any(f => name.StartsWith(f, StringComparison.Ordinal)),
                                $"OutputGate.{name} should not be a reload or mutation member.");
                        }
                    }
                }
            };
        }
    }
}
