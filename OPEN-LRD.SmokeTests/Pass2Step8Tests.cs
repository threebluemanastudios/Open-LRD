using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;

namespace OPEN_LRD.SmokeTests
{
    internal static class Pass2Step8Tests
    {
        internal static void RunAll()
        {
            Program.Run("Step 8 PartOfSpeech ordinals preserve persisted values", PartOfSpeechOrdinals);
            Program.Run("Step 8 placeholder replacement is prevalidated and final fields freeze", PlaceholderReplacement);
            Program.Run("Step 8 reconstruction preserves exact whitespace and punctuation", ExactReconstruction);
            Program.Run("Step 8 staged metrics use documented normalized positions and spread", StagedMetrics);
            Program.Run("Step 8 retriever enforces trust bounds and reports provenance", RetrieverTrustBounds);
            Program.Run("Step 8 knowledge skills dispatch as non-deterministic bounded tools", KnowledgeSkillsDispatch);
            Program.Run("Step 8 combined promotion prevalidates classification before mutation", CombinedPromotionPrevalidation);
            Program.Run("Step 8 RC decoder executes an allowlisted knowledge tool", RcDecoderKnowledgeTool);
        }

        private static void PartOfSpeechOrdinals()
        {
            int[] expected = { 11, 12, 13, 14, 15, 16, 17 };
            PartOfSpeech[] values = { PartOfSpeech.Whitespace, PartOfSpeech.Image, PartOfSpeech.Audio,
                PartOfSpeech.Video, PartOfSpeech.Model, PartOfSpeech.Punctuation, PartOfSpeech.Text };
            Program.Assert(values.Select(value => (int)value).SequenceEqual(expected), "Appended POS ordinals changed.");
            Program.Assert((int)PartOfSpeech.Unknown == 10 && (int)PartOfSpeech.Text == 17 &&
                           Enum.GetValues<PartOfSpeech>().Length == 18,
                "Existing POS values must remain compatible.");
        }

        private static void PlaceholderReplacement()
        {
            LRD_Core core = Reset();
            Guid sense = AddSense(core);
            Guid otherSense = AddSense(core);
            Guid usage = AddUsage(core);
            SymbolBox symbol = new SymbolBox(Guid.NewGuid(), 'x');
            symbol.SetSenseID(LRD_Core.DefaultSenseId);
            Program.Assert(core.SetUntrustedSymbol(symbol), "Stage symbol placeholder.");
            Program.Assert(core.UpdateUntrustedSymbol(symbol.GetSymbolID(), sense), "Replace default symbol sense.");
            Program.Assert(!core.UpdateUntrustedSymbol(symbol.GetSymbolID(), otherSense) && symbol.GetSenseID() == sense,
                "Final symbol sense is immutable.");

            WordBox word = new WordBox(new List<Guid> { symbol.GetSymbolID() });
            word.SetSenseID(LRD_Core.DefaultSenseId);
            word.SetUsageID(LRD_Core.DefaultUsageId);
            word.SetPartOfSpeech(PartOfSpeech.Unknown);
            Program.Assert(core.SetUntrustedWord(word), "Stage word placeholders.");
            Program.Assert(!core.UpdateUntrustedWord(word.GetWordID(), LRD_Core.DefaultSenseId, usage, PartOfSpeech.Noun),
                "Reject placeholder sense before changing any word field.");
            Program.Assert(!core.UpdateUntrustedWord(word.GetWordID(), sense, usage, PartOfSpeech.Unknown),
                "Reject Unknown final classification.");
            Program.Assert(core.UpdateUntrustedWord(word.GetWordID(), sense, usage, PartOfSpeech.Noun),
                "Replace all word placeholders.");
            Program.AssertThrows<InvalidOperationException>(() => word.SetPartOfSpeech(PartOfSpeech.Verb),
                "Final POS cannot be replaced.");

            SentenceBox sentence = new SentenceBox(new List<Guid> { word.GetWordID() });
            sentence.SetSenseID(LRD_Core.DefaultSenseId);
            Program.Assert(core.SetUntrustedSentence(sentence), "Stage sentence placeholder.");
            Program.Assert(core.UpdateUntrustedSentence(sentence.GetSentenceID(), sense), "Replace default sentence sense.");
            Program.Assert(core.GetUntrustedSentenceBoxByIdentity(new[] { word.GetWordID() }, sense) == sentence,
                "Sentence update must refresh its identity index.");
            Program.Assert(core.GetUntrustedSymbolIds().SequenceEqual(new[] { symbol.GetSymbolID() }) &&
                core.GetTrustedSenseIds(limit: 1, offset: 0).Count == 1 && core.GetTextConversationIds().Count == 0,
                "Enumeration helpers return deterministic paged snapshots.");
        }

        private static void ExactReconstruction()
        {
            LRD_Core core = Reset();
            Guid sense = AddSense(core);
            Guid usage = AddUsage(core);
            List<Guid> words = new List<Guid>();
            foreach ((string text, PartOfSpeech pos) in new[]
            {
                ("Hi", PartOfSpeech.Interjection), (",", PartOfSpeech.Punctuation), (" ", PartOfSpeech.Whitespace),
                ("world", PartOfSpeech.Noun), ("!", PartOfSpeech.Punctuation)
            })
            {
                words.Add(AddTrustedWord(core, text, sense, usage, pos));
            }
            SentenceBox sentence = new SentenceBox(Guid.NewGuid(), sense, words);
            Program.Assert(core.AddTrustedSentence(sentence), "Trust exact reconstruction sentence.");
            Program.Assert(core.ReconstructSentenceText(sentence.GetSentenceID()) == "Hi, world!",
                "No synthetic spaces may be inserted.");
            Program.Assert(core.ReconstructWordText(words[2]) == " ", "Whitespace word must survive exactly.");
        }

        private static void StagedMetrics()
        {
            LRD_Core core = Reset();
            Guid sense = AddSense(core);
            Guid usage = AddUsage(core);
            WordBox target = CreateStagedWord(core, "a", sense, usage);
            WordBox other = CreateStagedWord(core, "b", sense, usage);
            SentenceBox first = CreateStagedSentence(core, sense, target, other, target);
            SentenceBox second = CreateStagedSentence(core, sense, target);
            StagedSenseMetrics metrics = core.CalculateStagedSenseMetrics(target.GetWordID(), NodeTargetKind.Word);
            Program.Assert(metrics.MatchingSentenceCount == 2 && metrics.OccurrenceCount == 3, "Metric counts are incorrect.");
            Program.AssertEqual(metrics.AverageWordPosition, 0.25, "Average normalized word position");
            Program.AssertEqual(metrics.AverageSentencePosition, 0.5, "Average normalized sentence position");
            Program.AssertEqual(metrics.AverageSpread, 0.5, "Average normalized spread");
            Guid symbolId = target.GetSymbols()![0];
            StagedSenseMetrics symbolMetrics = core.CalculateStagedSenseMetrics(symbolId, NodeTargetKind.Symbol);
            Program.AssertEqual(symbolMetrics.AverageSpread, 0.5, "Symbol metrics traverse staged words");
            Program.Assert(core.CalculateStagedSenseMetrics(first.GetSentenceID(), NodeTargetKind.Sentence).MatchingSentenceCount == 1 &&
                core.CalculateStagedSenseMetrics(second.GetSentenceID(), NodeTargetKind.Sentence).AverageWordPosition == 0.0,
                "Sentence targets have zero word-position metrics.");
        }

        private static void RetrieverTrustBounds()
        {
            (LRD_Core core, Guid groupId, Guid trustedSentenceId) = CreateRetrievalFixture(out Guid stagedSentenceId);
            KnowledgeRetriever retriever = new KnowledgeRetriever(core);
            string trusted = retriever.Retrieve("shared", includeUntrusted: false);
            Program.Assert(trusted.Contains("[TRUSTED]") && trusted.Contains("trusted shared text") &&
                trusted.Contains("GROUP") && trusted.Contains("SOURCE") && trusted.Contains("CONVERSATION"),
                "Trusted retrieval lacks text or provenance: " + trusted);
            Program.Assert(!trusted.Contains("UNTRUSTED/STAGED") && !trusted.Contains("staged shared text"),
                "Staged text must be opt-in.");
            string both = retriever.Retrieve("staged shared", includeUntrusted: true);
            Program.Assert(both.Contains("[UNTRUSTED/STAGED]") && both.Contains(stagedSentenceId.ToString("D")),
                "Opt-in staged retrieval must be labelled.");
            Program.Assert(retriever.Retrieve("shared", true, maxResults: 1, maxCharacters: 80).Length <= 80,
                "Retriever output must respect its character bound.");
            string trustedOnlyTool = KnowledgeSkills.SearchSentences("staged shared");
            Program.Assert(!trustedOnlyTool.Contains("staged shared text") && !trustedOnlyTool.Contains("UNTRUSTED/STAGED"),
                "Knowledge sentence tool must not expose staged text.");
            _ = groupId;
            _ = trustedSentenceId;
        }

        private static void KnowledgeSkillsDispatch()
        {
            (LRD_Core core, Guid groupId, Guid sentenceId) = CreateRetrievalFixture(out _);
            string groupText = KnowledgeSkills.GetGroupSentences(groupId.ToString());
            Program.Assert(groupText.Contains(sentenceId.ToString("D")) && groupText.Contains("[TRUSTED]"),
                "Group skill should return trusted sentence IDs and text.");
            Node node = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, sentenceId)!;
            Program.Assert(KnowledgeSkills.SearchGraphNodes("trusted shared").Contains(node.GetNodeID().ToString("D")),
                "Node search should search reconstructed sentence text.");
            Program.Assert(KnowledgeSkills.GetNodeLinks(node.GetNodeID().ToString()).Contains("LINK"),
                "Node links should include structural provenance.");
            FunctionCapabilityMetadata[] capabilities = MathFunctionDispatcher.GetFunctionCapabilities()
                .Where(capability => capability.FunctionKey.StartsWith("KnowledgeSkills.", StringComparison.Ordinal)).ToArray();
            Program.Assert(capabilities.Length == 5 && capabilities.All(capability => !capability.IsDeterministic) &&
                capabilities.All(capability => capability.ParameterTypes.All(type => type == typeof(string))),
                "All five knowledge functions need string arguments and non-deterministic metadata.");
            byte[] bytes = File.ReadAllBytes(FindRepositoryFile("OPEN-LRD/Config/tool-allowlist.json"));
            ToolAllowlist allowlist = ToolAllowlist.Load(bytes, Convert.ToHexString(SHA256.HashData(bytes)),
                new HashSet<string>(MathFunctionDispatcher.GetFunctionCapabilities().Select(c => c.FunctionKey), StringComparer.Ordinal));
            Program.Assert(capabilities.All(capability => allowlist.Find(capability.FunctionKey) != null),
                "The shipped allowlist must contain every knowledge skill.");
            ToolOutcome outcome = new ToolRunner(allowlist).Run(Call("KnowledgeSkills.SearchSentences",
                "{\"query\":\"trusted shared\"}"));
            Program.Assert(outcome.Ok && outcome.Payload.Contains("trusted shared text"),
                "ToolRunner should execute KnowledgeSkills: " + outcome.Payload);
            Program.Assert(KnowledgeSkills.FindBestGraphPath(node.GetNodeID().ToString(), node.GetNodeID().ToString()).Length == 0,
                "Same-node path has no assertion path.");
        }

        private static void CombinedPromotionPrevalidation()
        {
            LRD_Core core = Reset();
            Guid sense = AddSense(core);
            Guid usage = AddUsage(core);
            Guid groupId = Guid.NewGuid();
            Program.Assert(core.AddTrustedGroup(new GroupBox(groupId, "reviewed", Array.Empty<Guid>())), "Create destination group.");
            WordBox word = CreateStagedWord(core, "z", sense, usage, PartOfSpeech.Unknown);
            SentenceBox sentence = CreateStagedSentence(core, sense, word);
            Guid symbolId = word.GetSymbols()![0];
            Program.Assert(core.ResolveOrPromoteUntrustedSentenceAndAddToTrustedGroup(sentence.GetSentenceID(), groupId) == null,
                "Unknown POS must fail combined promotion.");
            Program.Assert(core.GetUntrustedSymbolBox(symbolId) != null && core.GetUntrustedSentenceBox(sentence.GetSentenceID()) != null &&
                core.GetTrustedGroupBox(groupId)!.GetSentenceCount() == 0,
                "Normal classification failure must not partially promote or add membership.");
            Program.Assert(core.UpdateUntrustedWord(word.GetWordID(), sense, usage, PartOfSpeech.Noun), "Resolve classification.");
            Guid? canonical = core.ResolveOrPromoteUntrustedSentenceAndAddToTrustedGroup(sentence.GetSentenceID(), groupId);
            Program.Assert(canonical.HasValue && core.GetTrustedGroupBox(groupId)!.ContainsSentence(canonical.Value),
                "Valid combined operation must add canonical sentence.");
            Program.Assert(core.ResolveOrPromoteUntrustedSentenceAndAddToTrustedGroup(sentence.GetSentenceID(), groupId) == canonical,
                "Repeated canonical membership should be idempotent.");
        }

        private static void RcDecoderKnowledgeTool()
        {
            CreateRetrievalFixture(out _);
            const string json = "{\"version\":1,\"tools\":[{\"function\":\"KnowledgeSkills.SearchSentences\",\"writesFiles\":false,\"maxCallsPerRun\":1}]}";
            byte[] allowBytes = Encoding.UTF8.GetBytes(json);
            ToolAllowlist allowlist = ToolAllowlist.Load(allowBytes, Convert.ToHexString(SHA256.HashData(allowBytes)),
                new HashSet<string>(MathFunctionDispatcher.GetFunctionCapabilities().Select(c => c.FunctionKey), StringComparer.Ordinal));
            string call = "<tool_call>{\"name\":\"KnowledgeSkills.SearchSentences\",\"args\":{\"query\":\"trusted shared\"}}</tool_call>@";
            ScriptedModel model = new ScriptedModel(new[] { call, "S-OUT@" }, 4096);
            byte[] gateBytes = Encoding.UTF8.GetBytes("{\"version\":1,\"window\":64,\"matchTimeoutMs\":50,\"rules\":[{\"id\":\"dynamic-load\",\"pattern\":\"\\\\bAssembly\\\\.Load\\\\b\"}]}");
            OutputGate gate = OutputGate.Create(OutputGateConfig.Load(gateBytes, Convert.ToHexString(SHA256.HashData(gateBytes))));
            RcDecoder decoder = new RcDecoder(model, new BpeTokenizer(Array.Empty<(int, int)>()),
                new RcConfig(1, 400, 40, null, 0.7, 0.8),
                new RcPrompts("step8", "R:{curr_summary}\n{problem}", "S:{existing_summary}\n{reasoning}\n{problem}"),
                gate, new ToolRunner(allowlist));
            decoder.Run("problem@", 1);
            string summary = model.Contexts.First(context => context.Contains("S:"));
            Program.Assert(summary.Contains("<tool_result") && summary.Contains("trusted shared text") && summary.Contains("\"ok\":true"),
                "RC summary should contain successful knowledge tool output.");
        }

        private static (LRD_Core Core, Guid GroupId, Guid SentenceId) CreateRetrievalFixture(out Guid stagedSentenceId)
        {
            LRD_Core core = Reset();
            Guid sense = AddSense(core);
            Guid usage = AddUsage(core);
            Guid wordId = AddTrustedWord(core, "trusted shared text", sense, usage, PartOfSpeech.Noun);
            SentenceBox sentence = new SentenceBox(Guid.NewGuid(), sense, new List<Guid> { wordId });
            Program.Assert(core.AddTrustedSentence(sentence), "Trust retrieval sentence.");
            Guid groupId = Guid.NewGuid();
            Program.Assert(core.AddTrustedGroup(new GroupBox(groupId, "evidence", new[] { sentence.GetSentenceID() })), "Trust group.");
            Program.Assert(core.AddTrustedSource(new SourceBox(Guid.NewGuid(), "smoke-source", new[] { groupId })), "Trust source.");
            ConversationText conversation = new ConversationText();
            conversation.AddText("shared trusted conversation");
            Program.Assert(core.AddTextConversation(conversation), "Register conversation.");
            WordBox stagedWord = CreateStagedWord(core, "staged shared text", sense, usage);
            SentenceBox staged = CreateStagedSentence(core, sense, stagedWord);
            stagedSentenceId = staged.GetSentenceID();
            return (core, groupId, sentence.GetSentenceID());
        }

        private static LRD_Core Reset()
        {
            LRD_Core core = LRD_Core.Instance;
            core.ResetCore();
            core.InitializeCore();
            return core;
        }

        private static Guid AddSense(LRD_Core core)
        {
            Guid id = Guid.NewGuid();
            Program.Assert(core.AddTrustedSense(new SenseBox(id)), "Add test sense.");
            return id;
        }

        private static Guid AddUsage(LRD_Core core)
        {
            Guid id = Guid.NewGuid();
            Program.Assert(core.AddTrustedUsage(new UsageBox(id)), "Add test usage.");
            return id;
        }

        private static Guid AddTrustedWord(LRD_Core core, string text, Guid sense, Guid usage, PartOfSpeech pos)
        {
            List<Guid> symbols = new List<Guid>();
            foreach (char character in text)
            {
                SymbolBox symbol = core.GetNewSymbolBox(character, sense);
                if (!symbol.IsIdentityFrozen) Program.Assert(core.AddTrustedSymbol(symbol), "Add trusted symbol.");
                symbols.Add(symbol.GetSymbolID());
            }
            WordBox word = new WordBox(Guid.NewGuid(), sense, usage, symbols, pos);
            Program.Assert(core.AddTrustedWord(word), "Add trusted word.");
            return word.GetWordID();
        }

        private static WordBox CreateStagedWord(LRD_Core core, string text, Guid sense, Guid usage,
            PartOfSpeech partOfSpeech = PartOfSpeech.Noun)
        {
            List<Guid> symbols = new List<Guid>();
            foreach (char character in text)
            {
                SymbolBox symbol = new SymbolBox(Guid.NewGuid(), character);
                symbol.SetSenseID(sense);
                Program.Assert(core.SetUntrustedSymbol(symbol), "Stage symbol.");
                symbols.Add(symbol.GetSymbolID());
            }
            WordBox word = new WordBox(Guid.NewGuid(), sense, usage, symbols, partOfSpeech);
            Program.Assert(core.SetUntrustedWord(word), "Stage word.");
            return word;
        }

        private static SentenceBox CreateStagedSentence(LRD_Core core, Guid sense, params WordBox[] words)
        {
            SentenceBox sentence = new SentenceBox(Guid.NewGuid(), sense, words.Select(word => word.GetWordID()).ToList());
            Program.Assert(core.SetUntrustedSentence(sentence), "Stage sentence.");
            return sentence;
        }

        private static ToolCall Call(string name, string argsJson)
        {
            using var document = System.Text.Json.JsonDocument.Parse("{\"name\":\"" + name + "\",\"args\":" + argsJson + "}");
            var args = new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.GetProperty("args").EnumerateObject()) args[property.Name] = property.Value.Clone();
            return new ToolCall(name, args, 0, 0);
        }

        private static string FindRepositoryFile(string relative)
        {
            for (DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                string candidate = Path.Combine(directory.FullName, relative);
                if (File.Exists(candidate)) return candidate;
            }
            throw new FileNotFoundException("Repository file not found.", relative);
        }
    }
}
