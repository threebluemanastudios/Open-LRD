using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;

namespace OPEN_LRD.SmokeTests
{
    internal static class ScratchpadToolTests
    {
        private static readonly RcPrompts Prompts = new RcPrompts("scratch-1",
            "R:{curr_summary}\n{problem}", "S:{existing_summary}\n{reasoning}\n{problem}");

        private static readonly OutputGate Gate = BuildGate();

        public static void RunAll()
        {
            Program.Run("Scratchpad: registry exposes only Stage as non-deterministic", Registry);
            Program.Run("Scratchpad: normalization, order, count, and duplicate IDs", StoreNormalization);
            Program.Run("Scratchpad: limits, boxed refusal, and fail-closed guard", StoreLimitsAndGuard);
            Program.Run("Scratchpad: snapshot is bounded and marked", SnapshotBounded);
            Program.Run("Scratchpad: decoder injects snapshots and keeps summary pure", DecoderInjection);
            Program.Run("Scratchpad: tool-call boxed text is ignored for stop and extraction", BoxedSafety);
            Program.Run("Scratchpad: sequential runs do not share entries", SequentialRuns);
            Program.Run("Scratchpad: instruction constant and filtered allowlist views", InstructionAndFilter);
        }

        private static void Registry()
        {
            var entries = MathFunctionDispatcher.GetFunctionCapabilities()
                .Where(capability => capability.FunctionKey.StartsWith("ScratchpadSkills.", StringComparison.Ordinal))
                .ToList();
            Program.Assert(entries.Count == 1 && entries[0].FunctionKey == "ScratchpadSkills.Stage", "Only Stage is exposed.");
            Program.Assert(!entries[0].IsDeterministic, "Stage is non-deterministic.");
            Program.Assert(!MathFunctionDispatcher.GetScalarExpressionFunctionKeys().Contains("ScratchpadSkills.Stage"),
                "Stage is not expression-callable.");
            Program.Assert(!MathFunctionDispatcher.GetDiscoveryDiagnostics().Any(line => line.Contains("ScratchpadSkills", StringComparison.Ordinal)),
                "Scratchpad discovery is clean.");
        }

        private static void StoreNormalization()
        {
            var store = new ScratchpadStore();
            Program.Assert(store.Snapshot() == "", "Empty store has no snapshot.");
            ScratchpadStageResult first = store.Stage("  x = 5  ");
            ScratchpadStageResult duplicate = store.Stage("x\t=\r\n5");
            ScratchpadStageResult different = store.Stage("X = 5");
            Program.Assert(first.Id == 1 && first.Count == 1 && !first.Duplicate, "First insert ID and count.");
            Program.Assert(duplicate.Id == 1 && duplicate.Count == 1 && duplicate.Duplicate, "Normalized duplicate returns the original ID.");
            Program.Assert(different.Id == 2 && different.Count == 2, "Duplicate identity is case-sensitive.");
            ScratchpadStageResult third = store.Stage("x=5");
            Program.Assert(third.Id == 3 && third.Count == 3, "Whitespace changes remain distinct.");
            string snapshot = store.Snapshot();
            Program.Assert(snapshot.StartsWith("Staged answers: 3", StringComparison.Ordinal) &&
                           snapshot.Contains("[1] x = 5", StringComparison.Ordinal) &&
                           snapshot.IndexOf("[2] X = 5", StringComparison.Ordinal) < snapshot.IndexOf("[3] x=5", StringComparison.Ordinal),
                "Snapshot preserves insertion order.");
        }

        private static void StoreLimitsAndGuard()
        {
            Program.AssertThrows<InvalidOperationException>(() => ScratchpadSkills.Stage("no store"), "No active store must fail closed.");
            var store = new ScratchpadStore();
            using (ScratchpadStore.Use(store))
            {
                Program.Assert(ScratchpadSkills.Stage("x").StartsWith("staged id=1 count=1", StringComparison.Ordinal), "Stage result format.");
                Program.Assert(ScratchpadSkills.Stage("x").StartsWith("duplicate id=1 count=1", StringComparison.Ordinal), "Duplicate result format.");
                Program.AssertThrows<ArgumentException>(() => ScratchpadSkills.Stage("   "), "Whitespace is refused.");
                Program.AssertThrows<ArgumentException>(() => ScratchpadSkills.Stage("\\boxed{1}"), "Boxed content is refused.");
                Program.AssertThrows<ArgumentException>(() => ScratchpadSkills.Stage(new string('a', 1001)), "Overlong content is refused.");
            }
            Program.AssertThrows<InvalidOperationException>(() => ScratchpadSkills.Stage("after scope"), "Scope clears after disposal.");

            var full = new ScratchpadStore();
            for (int i = 1; i <= ScratchpadStore.MaximumEntries; i++) full.Stage("entry " + i);
            Program.AssertThrows<InvalidOperationException>(() => full.Stage("entry 33"), "The 33rd distinct entry is refused.");
            Program.Assert(full.Stage("entry 1").Duplicate, "Duplicates still work at capacity and do not consume a slot.");
        }

        private static void SnapshotBounded()
        {
            var store = new ScratchpadStore();
            string content = new string('x', 250);
            for (int i = 0; i < ScratchpadStore.MaximumEntries; i++) store.Stage(content + i);
            string snapshot = store.Snapshot();
            Program.Assert(snapshot.Length <= ScratchpadStore.MaximumSnapshotCharacters, "Snapshot stays under 4,000 characters.");
            Program.Assert(snapshot.Contains("[TRUNCATED entries=", StringComparison.Ordinal), "Truncated snapshot is marked.");
        }

        private static void DecoderInjection()
        {
            string toolCall = "<tool_call>{\"name\":\"ScratchpadSkills.Stage\",\"args\":{\"content\":\"x = 5\"}}</tool_call>";
            var model = new ScriptedModel(new[] { toolCall + "R1@", "S1@", "R2@", "S2@" });
            var allowlist = ToolAllowlist.Parse(Encoding.UTF8.GetBytes(
                "{\"version\":2,\"tools\":[{\"function\":\"ScratchpadSkills.Stage\",\"effect\":\"read\",\"writesFiles\":false,\"maxCallsPerRun\":32}]}"),
                MathFunctionDispatcher.GetFunctionCapabilities().Select(capability => capability.FunctionKey).ToHashSet(StringComparer.Ordinal));
            var runner = new ToolRunner(allowlist);
            var config = new RcConfig(2, 300, 60, null, 0.7, 0.8);
            var decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()), config, Prompts, Gate, runner);
            RcOutcome outcome = decoder.Run("P@", 7);
            List<string> contexts = model.Contexts;
            Program.Assert(contexts.Count == 4, "Two rounds produce four generations.");
            Program.Assert(!contexts[0].Contains("Staged answers", StringComparison.Ordinal), "First reasoning turn has no snapshot.");
            Program.Assert(!contexts[1].Contains("Staged answers", StringComparison.Ordinal), "Summary prompt never receives the snapshot.");
            Program.Assert(contexts[2].Contains("Staged answers: 1", StringComparison.Ordinal) &&
                           contexts[2].Contains("[1] x = 5", StringComparison.Ordinal), "Second reasoning turn receives the snapshot.");
            Program.Assert(contexts[3].Contains("S1", StringComparison.Ordinal) &&
                           !contexts[3].Contains("Staged answers", StringComparison.Ordinal), "Existing summary stays pure.");
            Program.Assert(outcome.Session.Turns.All(turn => !turn.Text.Contains("Staged answers", StringComparison.Ordinal)),
                "Snapshot is not stored in turn text.");
        }

        private static void BoxedSafety()
        {
            Program.Assert(RcDecoder.ExtractLastBoxed("real \\boxed{42}") == "42", "Normal boxed extraction still works.");
            Program.Assert(RcDecoder.ExtractLastBoxed("<tool_call>{\"content\":\"\\boxed{9}\"}</tool_call>") is null,
                "Complete tool-call boxed text is ignored.");
            Program.Assert(RcDecoder.ExtractLastBoxed("<tool_call>{\"content\":\"\\boxed{9}\"") is null,
                "Unterminated tool-call boxed text is ignored.");
            Program.Assert(RcDecoder.ExtractLastBoxed("<tool_call>{\"content\":\"\\boxed{9}\"}</tool_call>\\boxed{real}") == "real",
                "Real boxed text outside a call still wins.");

            var model = new ScriptedModel(new[] { "<tool_call>{\"content\":\"\\boxed{9}\"}</tool_call>tail@" });
            var decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()),
                new RcConfig(1, 300, 20, null, 0.7, 0.8), Prompts, Gate);
            RcOutcome outcome = decoder.Run("P@", 3);
            Program.Assert(outcome.Session.Turns[0].FinishReason != "boxed", "Tool-call boxed text must not stop the turn.");
        }

        private static void SequentialRuns()
        {
            const string toolCall = "<tool_call>{\"name\":\"ScratchpadSkills.Stage\",\"args\":{\"content\":\"carry me\"}}</tool_call>";
            var allowlist = ToolAllowlist.Parse(Encoding.UTF8.GetBytes(
                "{\"version\":2,\"tools\":[{\"function\":\"ScratchpadSkills.Stage\",\"effect\":\"read\",\"writesFiles\":false,\"maxCallsPerRun\":32}]}"),
                MathFunctionDispatcher.GetFunctionCapabilities().Select(capability => capability.FunctionKey).ToHashSet(StringComparer.Ordinal));
            var runner = new ToolRunner(allowlist);
            var config = new RcConfig(1, 300, 20, null, 0.7, 0.8);
            var first = new RcDecoder(new ScriptedModel(new[] { toolCall + "R@" }),
                new BpeTokenizer(Array.Empty<(int, int)>()), config, Prompts, Gate, runner);
            first.Run("P@", 1);
            Program.AssertThrows<InvalidOperationException>(() => ScratchpadSkills.Stage("after run"), "Store is cleared after a run.");
            var second = new RcDecoder(new ScriptedModel(new[] { toolCall + "R@" }),
                new BpeTokenizer(Array.Empty<(int, int)>()), config, Prompts, Gate, runner);
            second.Run("P@", 1);
            Program.Assert(ScratchpadStore.Current is null, "No store leaks after the second run.");
        }

        private static void InstructionAndFilter()
        {
            Program.Assert(PromptTemplates.ScratchpadToolInstruction.Contains("ScratchpadSkills.Stage", StringComparison.Ordinal) &&
                           PromptTemplates.ScratchpadToolInstruction.Contains("\\boxed", StringComparison.Ordinal),
                "Scratchpad instruction advertises the tool and boxed rule.");
            string root = FindRepoRoot();
            byte[] bytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(root, "OPEN-LRD", "Config", "tool-allowlist.json"));
            HashSet<string> registered = MathFunctionDispatcher.GetFunctionCapabilities()
                .Select(capability => capability.FunctionKey).ToHashSet(StringComparer.Ordinal);
            string pin = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            ToolAllowlist full = ToolAllowlist.Load(bytes, pin, registered);
            Program.Assert(full.Find("ScratchpadSkills.Stage") is not null, "Shipped allowlist contains Stage.");
            Program.Assert(full.Excluding("ScratchpadSkills.Stage").Find("ScratchpadSkills.Stage") is null, "Excluding removes Stage.");
            ToolAllowlist only = full.Only("ScratchpadSkills.Stage");
            Program.Assert(only.Count == 1 && only.Find("ScratchpadSkills.Stage") is not null, "Only keeps just Stage.");
            Program.Assert(full.Count <= ToolAllowlist.MaximumEntries, "Allowlist stays under capacity.");
        }

        private static OutputGate BuildGate()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(@"{
  ""version"": 1, ""window"": 64, ""matchTimeoutMs"": 50,
  ""rules"": [ { ""id"": ""dynamic-load"", ""pattern"": ""\\bAssembly\\.Load\\b"" } ]
}");
            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            return OutputGate.Create(OutputGateConfig.Load(bytes, hash));
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { System.IO.Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var directory = new System.IO.DirectoryInfo(start);
                while (directory is not null)
                {
                    if (System.IO.File.Exists(System.IO.Path.Combine(directory.FullName, "OPEN-LRD.slnx")))
                        return directory.FullName;
                    directory = directory.Parent;
                }
            }
            throw new System.IO.DirectoryNotFoundException("Could not find OPEN-LRD.slnx.");
        }
    }
}
