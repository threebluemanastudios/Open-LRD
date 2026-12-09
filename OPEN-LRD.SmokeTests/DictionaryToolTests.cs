using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning.Consensus;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class DictionaryToolTests
    {
        private const string V1Json = @"{""version"":1,""tools"":[
  {""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":2}]}";

        private const string V2Json = @"{""version"":2,""tools"":[
  {""function"":""SymbolicSkills.Simplify"",""effect"":""read"",""writesFiles"":false,""maxCallsPerRun"":2}]}";

        public static void RunAll()
        {
            Run("Dictionary tools: read tier is discoverable and non-deterministic", TestRegistry);
            Run("Dictionary tools: argument conversion for Guid, char, enum, and string[]", TestConversion);
            Run("Dictionary tools: allowlist v1 and v2 effects load and validate", TestAllowlistEffects);
            Run("Dictionary tools: effect policy fails closed and gates stage/trust", TestEffectPolicy);
            Run("Dictionary tools: read functions return bounded dictionary views", TestReadTools);
            Run("Dictionary tools: trust tier requires a per-run approval handler", TestTrustGate);
            Run("Dictionary tools: stage and edit tiers mutate only untrusted boxes", TestStageEdit);
        }

        private static void TestRegistry()
        {
            FunctionCapabilityMetadata[] caps = MathFunctionDispatcher.GetFunctionCapabilities()
                .Where(c => c.FunctionKey.StartsWith("DictionarySkills.", StringComparison.Ordinal)).ToArray();
            Assert(caps.Length == 30, $"expected 12 read, 6 stage, 8 edit, and 4 trust functions, got {caps.Length}");
            Assert(caps.All(c => !c.IsDeterministic), "every dictionary function must be non-deterministic");
            Assert(caps.All(c => c.ParameterTypes.All(t => t == typeof(string) || t == typeof(char) ||
                t == typeof(PartOfSpeech) || t == typeof(NodeTargetKind))),
                "dictionary functions take string, char, part-of-speech, or target-kind arguments");
            Assert(!MathFunctionDispatcher.GetScalarExpressionFunctionKeys()
                .Any(k => k.StartsWith("DictionarySkills.", StringComparison.Ordinal)), "dictionary tools stay out of expressions");
            Assert(!MathFunctionDispatcher.GetDiscoveryDiagnostics()
                .Any(d => d.Contains("DictionarySkills", StringComparison.Ordinal)), "no dictionary signature should be rejected");
        }

        private static void TestConversion()
        {
            Guid guid = Guid.NewGuid();
            Assert(ToolRunner.TryConvert(Json("\"" + guid.ToString("D") + "\""), typeof(Guid), out object? parsedGuid)
                && (Guid)parsedGuid! == guid, "valid GUID converts");
            Assert(!ToolRunner.TryConvert(Json("\"00000000-0000-0000-0000-000000000000\""), typeof(Guid), out _), "empty GUID refused");
            Assert(!ToolRunner.TryConvert(Json("\"not-a-guid\""), typeof(Guid), out _), "malformed GUID refused");

            Assert(ToolRunner.TryConvert(Json("\"a\""), typeof(char), out object? parsedChar) && (char)parsedChar! == 'a', "single char converts");
            Assert(!ToolRunner.TryConvert(Json("\"ab\""), typeof(char), out _), "multi-character char refused");

            Assert(ToolRunner.TryConvert(Json("\"noun\""), typeof(PartOfSpeech), out object? parsedEnum)
                && (PartOfSpeech)parsedEnum! == PartOfSpeech.Noun, "enum name converts case-insensitively");
            Assert(!ToolRunner.TryConvert(Json("\"bogus\""), typeof(PartOfSpeech), out _), "unknown enum name refused");
            Assert(!ToolRunner.TryConvert(Json("\"17\""), typeof(PartOfSpeech), out _), "numeric enum string refused");

            Assert(ToolRunner.TryConvert(Json("[\"a\",\"b\"]"), typeof(string[]), out object? parsedArray)
                && ((string[])parsedArray!).SequenceEqual(new[] { "a", "b" }), "string array converts");
            Assert(!ToolRunner.TryConvert(Json("[\"a\",1]"), typeof(string[]), out _), "non-string array element refused");
        }

        private static void TestAllowlistEffects()
        {
            ToolAllowlist v1 = Allow(V1Json);
            Assert(v1.Find("SymbolicSkills.Simplify")!.Effect == DictionaryToolEffect.Read, "version 1 defaults to read");

            ToolAllowlist v2 = Allow(V2Json);
            Assert(v2.Find("SymbolicSkills.Simplify")!.Effect == DictionaryToolEffect.Read, "version 2 read effect loads");

            ToolAllowlist stage = Allow(@"{""version"":2,""tools"":[
  {""function"":""SymbolicSkills.Simplify"",""effect"":""stage"",""writesFiles"":false,""maxCallsPerRun"":2}]}");
            Assert(stage.Find("SymbolicSkills.Simplify")!.Effect == DictionaryToolEffect.Stage, "stage effect loads");

            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":2,""tools"":[
  {""function"":""SymbolicSkills.Simplify"",""writesFiles"":false,""maxCallsPerRun"":2}]}"), "version 2 requires an effect");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":2,""tools"":[
  {""function"":""SymbolicSkills.Simplify"",""effect"":""execute"",""writesFiles"":false,""maxCallsPerRun"":2}]}"), "unknown effect refused");
            AssertThrows<InvalidDataException>(() => Allow(@"{""version"":3,""tools"":[]}"), "unknown version refused");
        }

        private static void TestEffectPolicy()
        {
            const string stageJson = @"{""version"":2,""tools"":[
  {""function"":""SymbolicSkills.Simplify"",""effect"":""stage"",""writesFiles"":false,""maxCallsPerRun"":2}]}";
            ToolAllowlist stage = Allow(stageJson);
            ToolOutcome denied = new ToolRunner(stage).Run(Call("SymbolicSkills.Simplify", "{\"expression\":\"x+x\"}"));
            Assert(!denied.Ok && denied.Payload.Contains("disabled"), "stage is denied without a policy: " + denied.Payload);

            ToolOutcome allowed = new ToolRunner(stage, DictionaryToolPolicy.All)
                .Run(Call("SymbolicSkills.Simplify", "{\"expression\":\"x+x\"}"));
            Assert(allowed.Ok, "stage is allowed with an explicit policy: " + allowed.Payload);

            var trustOnly = new DictionaryToolPolicy(enableStageTools: false, enableTrustTools: true);
            Assert(!trustOnly.EnableTrustTools && !trustOnly.Allows(DictionaryToolEffect.Trust),
                "trust cannot be enabled without stage");
            Assert(!DictionaryToolPolicy.ReadOnly.Allows(DictionaryToolEffect.Stage) &&
                !DictionaryToolPolicy.ReadOnly.Allows(DictionaryToolEffect.Trust),
                "read-only policy denies stage and trust");
            Assert(DictionaryToolPolicy.All.Allows(DictionaryToolEffect.Trust), "all policy allows trust");
        }

        private static void TestReadTools()
        {
            LRD_Core core = LRD_Core.Instance;
            core.ResetCore();
            core.InitializeCore();
            Guid sense = Guid.NewGuid();
            Guid usage = Guid.NewGuid();
            Assert(core.AddTrustedSense(new SenseBox(sense)), "add sense");
            Assert(core.AddTrustedUsage(new UsageBox(usage)), "add usage");
            Guid wordId = AddTrustedWord(core, "hello", sense, usage);
            var sentence = new SentenceBox(Guid.NewGuid(), sense, new List<Guid> { wordId });
            Assert(core.AddTrustedSentence(sentence), "add sentence");
            Guid groupId = Guid.NewGuid();
            Assert(core.AddTrustedGroup(new GroupBox(groupId, "evidence", new[] { sentence.GetSentenceID() })), "add group");

            Guid stagedSymbol = core.GetNewSymbolBox('w', sense).GetSymbolID();
            WordBox stagedWord = new WordBox(Guid.NewGuid(), sense, usage,
                new List<Guid> { stagedSymbol }, PartOfSpeech.Noun);
            Assert(core.SetUntrustedWord(stagedWord), "stage word");
            List<Guid> symbols = core.GetTrustedWordBox(wordId)!.GetSymbols()!;

            Assert(DictionarySkills.GetWord(wordId.ToString()).Contains("[TRUSTED][WORD") &&
                DictionarySkills.GetWord(wordId.ToString()).Contains("text=hello"), "word view is trusted with text");
            Assert(DictionarySkills.GetWord(stagedWord.GetWordID().ToString()).Contains("[STAGED][WORD"), "staged word view is marked staged");
            Assert(DictionarySkills.GetSymbol(symbols[0].ToString()).Contains("char='h'"), "symbol view exposes the character");
            Assert(DictionarySkills.GetSentence(sentence.GetSentenceID().ToString()).Contains("text=hello"), "sentence view reconstructs text");
            Assert(DictionarySkills.GetSense(sense.ToString("D")).Contains("sentences=1"), "sense view reports counts");
            Assert(DictionarySkills.GetUsage(usage.ToString("D")).Contains("definitions=0"), "usage view reports counts");
            Assert(DictionarySkills.GetGroup(groupId.ToString("D")).Contains("count=1"), "group view reports counts");
            Assert(DictionarySkills.ListWordsBySense(sense.ToString("D")).Contains(wordId.ToString("D")), "word list includes trusted word");
            Assert(DictionarySkills.ListSentenceWords(sentence.GetSentenceID().ToString()).Contains("[WORD id="), "sentence word list is present");
            Assert(DictionarySkills.ReconstructText(sentence.GetSentenceID().ToString()) == "hello", "text reconstruction matches");
            Assert(DictionarySkills.GetWord(Guid.NewGuid().ToString("D")) == string.Empty, "missing word returns empty");
            AssertThrows<ArgumentException>(() => DictionarySkills.GetWord("not-a-guid"), "invalid ID throws so the runner reports a failure");
        }

        private static Guid AddTrustedWord(LRD_Core core, string text, Guid sense, Guid usage)
        {
            List<Guid> symbols = new List<Guid>();
            foreach (char character in text)
            {
                SymbolBox symbol = core.GetNewSymbolBox(character, sense);
                if (!symbol.IsIdentityFrozen) Assert(core.AddTrustedSymbol(symbol), "add trusted symbol");
                symbols.Add(symbol.GetSymbolID());
            }
            WordBox word = new WordBox(Guid.NewGuid(), sense, usage, symbols, PartOfSpeech.Noun);
            Assert(core.AddTrustedWord(word), "add trusted word");
            return word.GetWordID();
        }

        private static void TestTrustGate()
        {
            Guid symbolId = Guid.NewGuid();
            const string trustJson = @"{""version"":2,""tools"":[
  {""function"":""DictionarySkills.TrustSymbol"",""effect"":""trust"",""writesFiles"":false,""maxCallsPerRun"":10}]}";
            ToolAllowlist allowlist = Allow(trustJson);

            ToolOutcome denied = new ToolRunner(allowlist).Run(Call("DictionarySkills.TrustSymbol",
                "{\"symbolId\":\"" + symbolId.ToString("D") + "\"}"));
            Assert(!denied.Payload.Contains("PROMOTED", StringComparison.Ordinal), "read-only policy cannot trust");

            ToolOutcome unwired = new ToolRunner(allowlist, DictionaryToolPolicy.All).Run(Call(
                "DictionarySkills.TrustSymbol", "{\"symbolId\":\"" + symbolId.ToString("D") + "\"}"));
            Assert(unwired.Ok && unwired.Payload.Contains("ApprovalUnavailable", StringComparison.Ordinal),
                "missing approval handler fails closed: " + unwired.Payload);

            TrustCandidateKind seenKind = default;
            Guid seenId = Guid.Empty;
            using (DictionaryTrustGate.UseHandler((kind, id) =>
            {
                seenKind = kind;
                seenId = id;
                return new TrustPromotionOutcome
                {
                    Status = TrustPromotionStatus.Promoted,
                    Reason = TrustPromotionReason.Approved,
                    AgreementScore = 0.9,
                    Message = "approved",
                    TrustedIds = new[] { id },
                };
            }))
            {
                ToolOutcome wired = new ToolRunner(allowlist, DictionaryToolPolicy.All).Run(Call(
                    "DictionarySkills.TrustSymbol", "{\"symbolId\":\"" + symbolId.ToString("D") + "\"}"));
                Assert(wired.Ok && wired.Payload.Contains("PROMOTED", StringComparison.Ordinal),
                    "configured handler promotes: " + wired.Payload);
                Assert(seenKind == TrustCandidateKind.Symbol && seenId == symbolId, "handler receives kind and id");
            }

            ToolOutcome restored = new ToolRunner(allowlist, DictionaryToolPolicy.All).Run(Call(
                "DictionarySkills.TrustSymbol", "{\"symbolId\":\"" + symbolId.ToString("D") + "\"}"));
            Assert(restored.Payload.Contains("ApprovalUnavailable", StringComparison.Ordinal),
                "approval scope is restored after dispose");
        }

        private static void TestStageEdit()
        {
            LRD_Core core = LRD_Core.Instance;
            core.ResetCore();
            core.InitializeCore();
            try
            {
                Guid senseA = Guid.NewGuid();
                Guid senseB = Guid.NewGuid();
                Assert(core.AddTrustedSense(new SenseBox(senseA)) && core.AddTrustedSense(new SenseBox(senseB)),
                    "stage test needs two trusted senses");
                const string json = @"{""version"":2,""tools"":[
  {""function"":""DictionarySkills.StageSymbol"",""effect"":""stage"",""writesFiles"":false,""maxCallsPerRun"":50},
  {""function"":""DictionarySkills.EditSymbolSense"",""effect"":""stage"",""writesFiles"":false,""maxCallsPerRun"":50},
  {""function"":""DictionarySkills.RemoveStaged"",""effect"":""stage"",""writesFiles"":false,""maxCallsPerRun"":50}]}";
                ToolAllowlist allowlist = Allow(json);
                var stageOnly = new ToolRunner(allowlist, new DictionaryToolPolicy(enableStageTools: true, enableTrustTools: false));

                ToolOutcome staged = stageOnly.Run(Call("DictionarySkills.StageSymbol",
                    "{\"symbolChar\":\"x\",\"senseId\":\"" + senseA.ToString("D") + "\"}"));
                Assert(staged.Ok && staged.Payload.Contains("[STAGED][SYMBOL", StringComparison.Ordinal),
                    "stage symbol succeeds: " + staged.Payload);
                Guid symbolId = core.GetUntrustedSymbolIds().Single();

                ToolOutcome repeated = stageOnly.Run(Call("DictionarySkills.StageSymbol",
                    "{\"symbolChar\":\"x\",\"senseId\":\"" + senseA.ToString("D") + "\"}"));
                Assert(repeated.Ok && repeated.Payload.Contains(symbolId.ToString("D"), StringComparison.Ordinal),
                    "staging the same identity is idempotent: " + repeated.Payload);
                Assert(core.GetUntrustedSymbolIds().Count == 1, "idempotent staging does not duplicate boxes");

                SymbolBox placeholder = core.GetNewSymbolBox('z', LRD_Core.DefaultSenseId);
                Assert(core.SetUntrustedSymbol(placeholder), "placeholder symbol stages");
                Guid placeholderId = placeholder.GetSymbolID();
                ToolOutcome edited = stageOnly.Run(Call("DictionarySkills.EditSymbolSense",
                    "{\"symbolId\":\"" + placeholderId.ToString("D") + "\",\"senseId\":\"" + senseB.ToString("D") + "\"}"));
                Assert(edited.Ok && edited.Payload.Contains("[EDITED][SYMBOL", StringComparison.Ordinal),
                    "edit fills a placeholder sense: " + edited.Payload);
                Assert(core.GetUntrustedSymbolBox(placeholderId)!.GetSenseID() == senseB, "edit writes the untrusted sense");

                ToolOutcome removed = stageOnly.Run(Call("DictionarySkills.RemoveStaged",
                    "{\"targetKind\":\"Symbol\",\"targetId\":\"" + symbolId.ToString("D") + "\"}"));
                Assert(removed.Ok && removed.Payload.Contains("[REMOVED]", StringComparison.Ordinal),
                    "remove staged succeeds: " + removed.Payload);
                Assert(core.GetUntrustedSymbolBox(symbolId) is null, "removed symbol is gone");
                Assert(!new ToolRunner(allowlist, DictionaryToolPolicy.ReadOnly).Run(Call("DictionarySkills.StageSymbol",
                    "{\"symbolChar\":\"y\",\"senseId\":\"" + senseA.ToString("D") + "\"}")).Payload.Contains("[STAGED]",
                    StringComparison.Ordinal), "read-only policy refuses staging");
            }
            finally
            {
                core.ResetCore();
            }
        }

        private static ToolAllowlist Allow(string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            return ToolAllowlist.Load(bytes, Convert.ToHexString(SHA256.HashData(bytes)),
                new HashSet<string>(MathFunctionDispatcher.GetFunctionCapabilities().Select(c => c.FunctionKey), StringComparer.Ordinal));
        }

        private static JsonElement Json(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        private static ToolCall Call(string name, string argsJson)
        {
            using var document = JsonDocument.Parse("{\"name\":\"" + name + "\",\"args\":" + argsJson + "}");
            var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (JsonProperty property in document.RootElement.GetProperty("args").EnumerateObject()) args[property.Name] = property.Value.Clone();
            return new ToolCall(name, args, 0, 0);
        }
    }
}
