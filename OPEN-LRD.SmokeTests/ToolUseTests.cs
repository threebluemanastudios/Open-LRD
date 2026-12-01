using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // Tool use: allowlist loading, the call protocol, the runner's refusals and limits, and the RC decoder path.
    internal static class ToolUseTests
    {
        private const string AllowJson = @"{""version"":1,""tools"":[
  {""function"":""SymbolicSkills.Differentiate"",""writesFiles"":false,""maxCallsPerRun"":3},
  {""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":2}]}";

        private static IReadOnlySet<string> Registered() =>
            new HashSet<string>(MathFunctionDispatcher.GetFunctionCapabilities().Select(c => c.FunctionKey), StringComparer.Ordinal);

        private static ToolAllowlist Allow(string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            return ToolAllowlist.Load(bytes, hash, Registered());
        }

        public static void RunAll()
        {
            Run("Tool allowlist: hash must match, fail closed", TestAllowlistHash);
            Run("Tool allowlist: unknown, duplicate, or incomplete entries refused", TestAllowlistEntries);
            Run("Tool protocol: complete blocks found, malformed blocks refused", TestProtocol);
            Run("Tool runner: allowlist, per-run limit, and argument checks", TestRunnerRefusals);
            Run("Tool runner: dispatches an allowed call and formats the result", TestRunnerDispatch);
            Run("Tool runner: results are capped in size", TestResultCap);
            Run("RC decoder: tool result from a turn enters the summary context", TestDecoderFeedsResult);
            Run("RC decoder: without a runner, tool blocks are plain text", TestDecoderWithoutRunner);
        }

        private static void TestAllowlistHash()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(AllowJson);
            AssertThrows<InvalidDataException>(() => ToolAllowlist.Load(bytes, new string('0', 64), Registered()), "wrong hash refused");
            AssertThrows<ArgumentException>(() => ToolAllowlist.Load(bytes, "short", Registered()), "malformed hash refused");
            ToolAllowlist ok = Allow(AllowJson);
            Assert(ok.Count == 2, "two entries load");
            Assert(ok.Find("SymbolicSkills.Differentiate")!.MaxCallsPerRun == 3, "limit is read");
            Assert(ok.Find("SymbolicSkills.Integrate") is null, "unlisted function is absent");
        }

        private static void TestAllowlistEntries()
        {
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":1,""tools"":[{""function"":""Nope.Missing"",""writesFiles"":false,""maxCallsPerRun"":1}]}"), "unregistered function refused");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":1,""tools"":[{""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":1},{""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":1}]}"), "duplicate refused");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":1,""tools"":[{""function"":""SymbolicSkills.Simplify"",""writesFiles"":false}]}"), "missing limit refused");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":1,""tools"":[{""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":1,""extra"":1}]}"), "unknown field refused");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":2,""tools"":[{""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":1}]}"), "wrong version refused");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":1,""tools"":[]}"), "empty list refused");
        }

        private static void TestProtocol()
        {
            IReadOnlyList<ToolCall> calls = ToolCallProtocol.Find("text <tool_call>{\"name\":\"SymbolicSkills.Simplify\",\"args\":{\"expression\":\"x+x\"}}</tool_call> more");
            Assert(calls.Count == 1 && calls[0].Name == "SymbolicSkills.Simplify", "one call parsed");
            Assert(ToolCallProtocol.Find("no calls here").Count == 0, "text without blocks has no calls");
            Assert(ToolCallProtocol.Find("<tool_call>{\"name\":\"a\"").Count == 0, "unterminated short block is pending, not a call");
            AssertThrows<FormatException>(() => ToolCallProtocol.Find("<tool_call>not json</tool_call>"), "invalid JSON refused");
            AssertThrows<FormatException>(() => ToolCallProtocol.Find("<tool_call>{\"args\":{}}</tool_call>"), "missing name refused");
            AssertThrows<FormatException>(() => ToolCallProtocol.Find("<tool_call>{\"name\":\"a\",\"x\":1}</tool_call>"), "unknown field refused");
            AssertThrows<FormatException>(() => ToolCallProtocol.Find("<tool_call>{\"name\":\"a\"<tool_call>{}</tool_call>"), "nested block refused");
        }

        private static void TestRunnerRefusals()
        {
            ToolRunner runner = new ToolRunner(Allow(AllowJson));
            ToolOutcome notListed = runner.Run(Call("SymbolicSkills.Integrate", "{\"expression\":\"x\",\"variable\":\"x\"}"));
            Assert(!notListed.Ok && notListed.Payload.Contains("allowlist"), "unlisted function refused");
            ToolOutcome missing = runner.Run(Call("SymbolicSkills.Simplify", "{}"));
            Assert(!missing.Ok && missing.Payload.Contains("missing argument"), "missing argument refused");
            ToolOutcome wrongType = runner.Run(Call("SymbolicSkills.Simplify", "{\"expression\":3}"));
            Assert(!wrongType.Ok && wrongType.Payload.Contains("must be a string"), "wrong argument type refused");
            ToolOutcome extra = runner.Run(Call("SymbolicSkills.Differentiate", "{\"expression\":\"x\",\"variable\":\"x\",\"order\":1,\"junk\":1}"));
            Assert(!extra.Ok && extra.Payload.Contains("unknown argument"), "unknown argument refused: got " + extra.Payload);
            runner.Run(Call("SymbolicSkills.Simplify", "{\"expression\":\"x+x\"}"));
            ToolOutcome third = runner.Run(Call("SymbolicSkills.Simplify", "{\"expression\":\"x+x\"}"));
            Assert(!third.Ok && third.Payload.Contains("per-run call limit"), "per-run limit enforced");
        }

        private static void TestRunnerDispatch()
        {
            ToolRunner runner = new ToolRunner(Allow(AllowJson));
            ToolOutcome d = runner.Run(Call("SymbolicSkills.Differentiate", "{\"expression\":\"x^3\",\"variable\":\"x\",\"order\":1}"));
            Assert(d.Ok, "allowed call dispatches: " + d.Payload);
            Assert(d.Payload.Contains("3"), "derivative payload contains the coefficient");
            string line = ToolRunner.Format(1, d);
            Assert(line.StartsWith("<tool_result id=\"1\">", StringComparison.Ordinal) && line.EndsWith("</tool_result>", StringComparison.Ordinal), "result block is framed");
        }

        private static void TestResultCap()
        {
            string big = new string('a', ToolRunner.MaximumResultChars + 500);
            string line = ToolCallProtocol.FormatResult(1, true, big, ToolRunner.MaximumResultChars);
            Assert(line.Contains("\"truncated\":true"), "oversized payload is marked truncated");
            Assert(line.Length < ToolRunner.MaximumResultChars + 200, "result is bounded");
        }

        private static void TestDecoderFeedsResult()
        {
            // First turn emits an allowed call. The summary turn's context must contain the result block.
            // Scripted plans must end with '@' (see ScriptedModel); the call block sits before it.
            string call = "<tool_call>{\"name\":\"SymbolicSkills.Simplify\",\"args\":{\"expression\":\"x+x\"}}</tool_call>@";
            ScriptedModel model = new ScriptedModel(new[] { call, "S-OUT@" }, 4096);
            RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()),
                new RcConfig(1, 400, 40, null, 0.7, 0.8),
                new RcPrompts("t", "R:{curr_summary}\n{problem}", "S:{existing_summary}\n{reasoning}\n{problem}"),
                BuildGate(), new ToolRunner(Allow(AllowJson)));
            decoder.Run("problem@", 1);
            string summaryContext = model.Contexts.First(c => c.Contains("S:"));
            Assert(summaryContext.Contains("<tool_result id=\"1\">"), "summary context contains the tool result. Contexts: " + string.Join(" || ", model.Contexts.Select(c => c.Replace("\n", "/"))));
            Assert(summaryContext.Contains("\"ok\":true"), "result reports success");
        }

        private static void TestDecoderWithoutRunner()
        {
            string call = "<tool_call>{\"name\":\"SymbolicSkills.Simplify\",\"args\":{\"expression\":\"x+x\"}}</tool_call>@";
            ScriptedModel model = new ScriptedModel(new[] { call, "S-OUT@" }, 4096);
            RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()),
                new RcConfig(1, 400, 40, null, 0.7, 0.8),
                new RcPrompts("t", "R:{curr_summary}\n{problem}", "S:{existing_summary}\n{reasoning}\n{problem}"),
                BuildGate());
            decoder.Run("problem@", 1);
            string summaryContext = model.Contexts.First(c => c.Contains("S:"));
            Assert(!summaryContext.Contains("<tool_result"), "no runner means no results are added");
        }

        private static ToolCall Call(string name, string argsJson)
        {
            using var doc = System.Text.Json.JsonDocument.Parse("{\"name\":\"" + name + "\",\"args\":" + argsJson + "}");
            var args = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.GetProperty("args").EnumerateObject()) args[p.Name] = p.Value.Clone();
            return new ToolCall(name, args, 0, 0);
        }

        private static OutputGate BuildGate()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(@"{ ""version"": 1, ""window"": 64, ""matchTimeoutMs"": 50,
  ""rules"": [ { ""id"": ""dynamic-load"", ""pattern"": ""\\bAssembly\\.Load\\b"" } ] }");
            return OutputGate.Create(OutputGateConfig.Load(bytes, Convert.ToHexString(SHA256.HashData(bytes))));
        }
    }
}
