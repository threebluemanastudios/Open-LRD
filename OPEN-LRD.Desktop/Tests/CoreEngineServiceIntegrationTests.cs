using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Foundations;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;

namespace OPEN_LRD.Desktop.Tests
{
    /// <summary>
    /// End-to-end integration tests verifying <see cref="CoreEngineService"/> against the real <see cref="LRD_Core.Instance"/>.
    /// </summary>
    public static class CoreEngineServiceIntegrationTests
    {
        public static void RunAll()
        {
            TestHarness.Run("CoreEngineService initializes real Core with OutputGate verified by default and supports un-gated fallback", InitOutputGateAndFallbackTest);
            TestHarness.Run("CoreEngineService stages real Direct Text and File Ingestion into LRD_Core", RealIngestionAndConversationTest);
            TestHarness.Run("CoreEngineService reviews, classifies, and promotes a real staged sentence subgraph into a trusted group", RealStagingReviewAndPromotionTest);
            TestHarness.Run("CoreEngineService executes Format v4 checkpoint export, paged open, materialize, and diagnostics", RealCheckpointAndPagedStoreTest);
            TestHarness.Run("CoreEngineService executes real LinkLearning path search, feedback, Expressions, and Skill dispatch", RealGraphSkillsAndLinkLearningTest);
            TestHarness.Run("CoreEngineService executes real RcDecoder loop under OutputGate, streams live updates, and stages \\boxed{} answer", RealRcDecoderIntegrationTest);
            TestHarness.Run("CoreEngineService loads tiny .a12 into paged Decoder, uses PrefillBatched in RC & Direct Prompt, and falls back with LoRA", RealPagedDecoderBatchedPrefillAndDirectPromptTest);
            TestHarness.Run("CoreEngineService grounds RC and Direct prompts and executes verified KnowledgeSkills tools", RealGroundingAndKnowledgeToolsTest);
            TestHarness.Run("CoreEngineService sphere-first overview, scoped leaf pages, neighbors, and index invalidation", SphereFirstServiceOverviewScopeNeighborsTest);
            TestHarness.Run("CoreEngineService serializes concurrent inference runs on one decoder", ConcurrentInferenceIsSerializedTest);
        }

        private static void InitOutputGateAndFallbackTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();

            // 1. Default OutputGate-verified initialization
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();
            TestHarness.Assert(svc.IsInitialized, "Real Core should initialize.");
            TestHarness.Assert(svc.OutputGateLoaded, "Shipped output-gate.json should verify and load automatically.");
            TestHarness.AssertEqual("In-Memory Mutable", svc.StorageMode, "Fresh core should be In-Memory Mutable.");

            var catalog = svc.GetProvenanceCatalogAsync().GetAwaiter().GetResult();
            TestHarness.Assert(catalog.Count >= 4, "Default SourceBoxes (Dictionary, User, Import, Unknown) should be returned.");

            // 2. Reset and test un-gated fallback
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            TestHarness.Assert(!svc.IsInitialized, "Core should be uninitialized after reset.");

            svc.InitializeCoreAsync(enableOutputGate: false).GetAwaiter().GetResult();
            TestHarness.Assert(svc.IsInitialized, "Fallback un-gated init should succeed.");
            TestHarness.Assert(!svc.OutputGateLoaded, "OutputGateLoaded should be false in fallback mode.");

            svc.ResetCoreAsync().GetAwaiter().GetResult();
        }

        private static void RealIngestionAndConversationTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();

            int initialUntrusted = svc.UntrustedNodeCount;

            // Dry run must leave core untouched
            var dry = svc.IngestDirectTextAsync("Alpha beta. Gamma delta.", null, isDryRun: true).GetAwaiter().GetResult();
            TestHarness.AssertEqual(2, dry.SentenceCount, "Dry run should split 2 sentences.");
            TestHarness.AssertEqual(initialUntrusted, svc.UntrustedNodeCount, "Dry run must not mutate untrusted node count.");

            // Real direct staging must populate untrusted symbols/words/sentences & conversation
            var real = svc.IngestDirectTextAsync("Alpha beta. Gamma delta.", null, isDryRun: false).GetAwaiter().GetResult();
            TestHarness.AssertEqual(2, real.IngestedCount, "Both sentences should be staged.");
            TestHarness.Assert(svc.UntrustedNodeCount > initialUntrusted, "Untrusted node count must grow after real staging.");
            TestHarness.AssertNotNull(LRD_Core.Instance.GetTextConversation(real.ConversationId!.Value), "ConversationText should be registered in Core.");

            // File ingestion via Tool_1 + ConversationCodec
            string tempFile = Path.Combine(Path.GetTempPath(), "open-lrd-ui-ingest-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(tempFile, "First line of knowledge.\nSecond line of knowledge.\n");
            try
            {
                int beforeFile = svc.UntrustedNodeCount;
                var fileRes = svc.IngestFileTextAsync(tempFile, new ImportOptionsDto(MaxChunks: 10, IsDryRun: false)).GetAwaiter().GetResult();
                TestHarness.AssertEqual(2, fileRes.Ingested, "Two non-empty lines should be ingested.");
                TestHarness.Assert(svc.UntrustedNodeCount > beforeFile, "File ingestion should stage new lexical nodes.");
            }
            finally
            {
                File.Delete(tempFile);
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        private static void RealStagingReviewAndPromotionTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();
            try
            {
                svc.IngestDirectTextAsync("Alpha 42.", null, isDryRun: false).GetAwaiter().GetResult();
                var items = svc.GetStagedItemsAsync().GetAwaiter().GetResult();
                var sentence = items.First(item => item.Kind == "Sentence");
                TestHarness.Assert(!string.IsNullOrEmpty(sentence.ReconstructedText), "Staging browser should reconstruct real staged text.");
                TestHarness.Assert(!sentence.IsPromotionReady, "Fresh ingestion should retain promotion placeholders.");
                TestHarness.Assert(!string.IsNullOrWhiteSpace(sentence.Diagnostics), "Fresh staged sentence should expose diagnostics.");

                var tokens = svc.GetStagedSentenceTokensAsync(sentence.Id).GetAwaiter().GetResult();
                TestHarness.Assert(tokens.Count >= 2, "Real staged sentence should expose its ordered token rows.");
                TestHarness.Assert(tokens.Any(token => token.SuggestedPartOfSpeech == "Value"), "Numeric token should receive Value suggestion.");
                TestHarness.Assert(tokens.Any(token => token.SuggestedPartOfSpeech == "Punctuation"), "Sentence punctuation should receive Punctuation suggestion.");

                var metrics = svc.CalculateStagedSenseMetricsAsync(sentence.Id, sentence.Kind).GetAwaiter().GetResult();
                TestHarness.AssertEqual(1, metrics.MatchingSentenceCount, "Sentence metric should find its staged occurrence.");
                var sense = svc.CreateTrustedSenseFromStagedAsync(sentence.Id, sentence.Kind).GetAwaiter().GetResult();
                var usage = svc.CreateTrustedUsageAsync().GetAwaiter().GetResult();
                TestHarness.Assert(!sense.IsPlaceholder && !usage.IsPlaceholder, "Created classification boxes must be non-default trusted records.");
                var catalog = svc.GetStagingCatalogAsync().GetAwaiter().GetResult();
                TestHarness.Assert(catalog.Senses.Any(row => row.SenseId == sense.SenseId), "Trusted SenseBox catalog should include created sense.");
                TestHarness.Assert(catalog.Usages.Any(row => row.UsageId == usage.UsageId), "Trusted UsageBox catalog should include created usage.");

                foreach (var symbol in items.Where(item => item.Kind == "Symbol"))
                {
                    svc.UpdateUntrustedSymbolAsync(symbol.Id, sense.SenseId).GetAwaiter().GetResult();
                }
                foreach (var token in tokens)
                {
                    string pos = token.SuggestedPartOfSpeech == "Unknown" ? "Noun" : token.SuggestedPartOfSpeech;
                    svc.UpdateUntrustedWordAsync(token.WordId, sense.SenseId, usage.UsageId, pos).GetAwaiter().GetResult();
                }
                svc.UpdateUntrustedSentenceAsync(sentence.Id, sense.SenseId).GetAwaiter().GetResult();

                Guid groupId = svc.GetProvenanceCatalogAsync().GetAwaiter().GetResult()
                    .First(source => source.Name == "User").Groups[0].GroupId;
                var promotion = svc.PromoteStagedSentenceToGroupAsync(sentence.Id, groupId).GetAwaiter().GetResult();
                TestHarness.Assert(promotion.Promoted, $"Real staged sentence should promote: {promotion.Summary}");
                TestHarness.Assert(promotion.AddedToGroup, $"Promoted sentence should attach to selected group: {promotion.Summary}");
                TestHarness.Assert(promotion.UsedAtomicCoreOperation, "Promotion should use the prevalidated combined core operation.");
                TestHarness.AssertNotNull(LRD_Core.Instance.GetTrustedSentenceBox(promotion.TrustedSentenceId!.Value), "Promoted sentence should be trusted in real Core.");
                TestHarness.Assert(LRD_Core.Instance.GetTrustedGroupBox(groupId)!.GetSentences()!.Contains(promotion.TrustedSentenceId.Value), "Trusted GroupBox should contain promoted sentence.");
            }
            finally
            {
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        private static void RealCheckpointAndPagedStoreTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();

            string dir = Path.Combine(Path.GetTempPath(), "open-lrd-ui-v4store-" + Guid.NewGuid().ToString("N"));
            try
            {
                svc.StreamCheckpointsAsync(dir).GetAwaiter().GetResult();
                svc.OpenDiskStoreAsync(dir).GetAwaiter().GetResult();

                TestHarness.AssertEqual("Disk-Paged Read-Only", svc.StorageMode, "Opened store should be Disk-Paged Read-Only.");
                var diag = svc.GetDiagnosticsAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(16, diag.PartitionCount, "Format v4 store should report 16 partitions.");

                svc.MaterializeDiskStoreAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual("In-Memory Mutable", svc.StorageMode, "Materialized store should become In-Memory Mutable.");
            }
            finally
            {
                svc.ResetCoreAsync().GetAwaiter().GetResult();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void RealGraphSkillsAndLinkLearningTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();

            try
            {
                // 1. Symbolic calculus via ExpressionParser
                string deriv = svc.EvaluateExpressionAsync("Differentiate", "x^3 + 2*x", "x", 0, 1).GetAwaiter().GetResult();
                TestHarness.Assert(deriv.Contains("3") && deriv.Contains("2"), $"Derivative of x^3 + 2*x unexpected: '{deriv}'");

                // 2. MathFunctionDispatcher skill dispatch + trusted FunctionBox promotion
                int trustedBefore = svc.TrustedNodeCount;
                var simplifyCap = svc.GetSkillCapabilities().First(c =>
                    c.FunctionKey.Contains("Simplify", StringComparison.OrdinalIgnoreCase) &&
                    c.ParameterTypes.Count == 1 &&
                    c.ParameterTypes[0] == "string");

                var skillRes = svc.DispatchSkillFunctionAsync(
                    simplifyCap.FunctionKey,
                    new[]
                    {
                        new SkillArgumentDto("expression", "string", "x + x")
                    },
                    expectedUnit: null,
                    stageFunction: true,
                    promoteTrusted: true).GetAwaiter().GetResult();

                TestHarness.Assert(skillRes.FormattedValue.Contains("2"), $"Simplify('x + x') unexpected: '{skillRes.FormattedValue}'.");
                TestHarness.Assert(skillRes.VerificationPassed, "Dispatch provenance should be verified.");
                TestHarness.Assert(skillRes.PromotedTrusted, "Deterministic FunctionBox should promote to Trusted.");
                TestHarness.Assert(svc.TrustedNodeCount > trustedBefore, "Promoted FunctionBox should create a trusted node.");

                // 3. Real 2-hop LinkLearning path search & feedback (Sense -> Sense -> Trusted Function)
                var core = LRD_Core.Instance;
                var senseA = new SenseBox(Guid.NewGuid());
                var senseB = new SenseBox(Guid.NewGuid());
                core.AddTrustedSense(senseA);
                core.AddTrustedSense(senseB);

                Node nodeA = core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseA.GetSenseID())!;
                Node nodeB = core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseB.GetSenseID())!;
                Node fnNode = core.GetTrustedNodeByTarget(NodeTargetKind.Function, skillRes.StagedFunctionId!.Value)!;

                Guid assertionId1 = svc.AddSemanticLinkAsync(nodeA.NodeID, nodeB.NodeID, "Custom", 0.75, "step:1", asReasoningLink: true)
                    .GetAwaiter().GetResult();
                Guid assertionId2 = svc.AddSemanticLinkAsync(nodeB.NodeID, fnNode.NodeID, "EvaluatesWithFunction", 0.80, "step:2", asReasoningLink: true)
                    .GetAwaiter().GetResult();

                var pathRes = svc.FindBestPathsAsync(nodeA.NodeID, fnNode.NodeID, new LinkLearningParamsDto()).GetAwaiter().GetResult();
                TestHarness.Assert(pathRes.Found, "Yen path search should find newly added 2-hop path.");
                TestHarness.AssertEqual(2, pathRes.Paths[0].HopDepth, "Best path should have 2 hops.");

                var fbRes = svc.ApplyLinkFeedbackAsync(nodeA.NodeID, fnNode.NodeID, 1.0, 0.25, new LinkLearningParamsDto()).GetAwaiter().GetResult();
                TestHarness.Assert(fbRes.Applied, "Outcome feedback should apply across 2-hop reasoning assertions.");
                TestHarness.AssertEqual(2, fbRes.UpdatedAssertionCount, "Both assertions should update.");
                TestHarness.Assert(fbRes.PredictedLossAfter < fbRes.PriorLoss, "Positive feedback should reduce predicted loss.");

                // 4. Snapshot metadata check
                var snap = svc.BuildGraphSnapshotAsync().GetAwaiter().GetResult();
                TestHarness.Assert(snap.Nodes.Any(n => n.TargetKind == "Sense"), "Snapshot nodes must carry real TargetKind 'Sense'.");
                TestHarness.Assert(snap.Nodes.Any(n => n.TargetKind == "Function"), "Snapshot nodes must carry real TargetKind 'Function'.");
                TestHarness.Assert(snap.Links.Any(l => l.AssertionId == assertionId1 && l.Origin == "Reasoning"), "Snapshot links must carry real AssertionId and Origin.");
                TestHarness.AssertNotNull(snap.Layout, "Snapshot should include virtual layout buckets.");
                TestHarness.Assert(snap.Layout!.Buckets.Count > 0, "Layout should expose primary-store sphere bounds.");
                TestHarness.Assert(snap.Nodes.All(n => !string.IsNullOrEmpty(n.LayoutBucketKey)),
                    "Every snapshot node should include its layout bucket assignment.");
                TestHarness.Assert(snap.Nodes.All(n => !string.IsNullOrEmpty(n.Class)),
                    "Every snapshot node should expose its derived Class.");
                _ = assertionId2;
            }
            finally
            {
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        private static void RealRcDecoderIntegrationTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();

            try
            {
                var tokenizer = new BpeTokenizer(Array.Empty<(int, int)>());
                byte[] scriptedBytes = Encoding.UTF8.GetBytes(" \\boxed{391} ");
                svc.TestModelOverride = (new ScriptedByteLocalModel(scriptedBytes), tokenizer);

                int untrustedBefore = svc.UntrustedNodeCount;
                int streamEvents = 0;
                int completedTurnEvents = 0;
                var syncProgress = new SynchronousProgress<InferenceStreamUpdateDto>(u =>
                {
                    streamEvents++;
                    if (u.CompletedTurn is not null) completedTurnEvents++;
                });

                var rcRes = svc.RunRcInferenceAsync(
                    "   Compute 17 * 23.  \r\n ",
                    new RcRunOptionsDto(MaxTurns: 1, ReasoningTokenLimit: scriptedBytes.Length * 3, SummaryTokenLimit: 16, Seed: 1, AutoStageBoxedAnswer: true),
                    syncProgress)
                    .GetAwaiter().GetResult();

                TestHarness.Assert(!rcRes.IsBlocked, "Benign math output should pass OutputGate.");
                TestHarness.AssertEqual("Compute 17 * 23.", rcRes.Turns[0].Content, "Problem turn should store trimmed prompt.");
                TestHarness.AssertEqual("391", rcRes.AnswerText, "RcDecoder should extract \\boxed{391}.");
                TestHarness.Assert(streamEvents >= 2, $"Live streaming should emit prefill/token/turn updates (actual: {streamEvents}).");
                TestHarness.AssertEqual(1, completedTurnEvents, "Should emit 1 completed turn update when boxed stops round 1.");
                TestHarness.AssertNotNull(rcRes.SessionId, "RcSession ID should be assigned.");
                TestHarness.AssertNotNull(LRD_Core.Instance.GetRcSession(rcRes.SessionId!.Value), "RcSession should persist in Core.");
                TestHarness.AssertNotNull(rcRes.StagedAnswerSentenceId, "AutoStageBoxedAnswer should stage untrusted answer sentence.");
                TestHarness.Assert(svc.UntrustedNodeCount > untrustedBefore, "Staged RC answer should create untrusted lexical nodes.");
            }
            finally
            {
                svc.TestModelOverride = null;
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        private static void RealPagedDecoderBatchedPrefillAndDirectPromptTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();

            string dir = Path.Combine(Path.GetTempPath(), "open-lrd-ui-a12-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // Build a tiny valid .a12 weight file (2 layers, hidden 128, vocab 300, maxSeq 512)
                var cfg = new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 300, MaxSeq: 512, RotaryDims: 16);
                var weights = DecoderWeights.Random(cfg, new Random(7));
                var tokens = new System.Collections.Generic.List<string>(300);
                for (int b = 0; b < 256; b++) tokens.Add(ByteLevelTokenizer.ByteToken((byte)b));
                tokens.Add("<|endoftext|>");
                tokens.Add("<|im_start|>");
                tokens.Add("<|im_end|>");
                while (tokens.Count < 300) tokens.Add($"<extra{tokens.Count}>");
                var vocab = new VocabData(tokens, Array.Empty<(string, string)>(), bos: -1, eos: tokens.IndexOf("<|endoftext|>"), pad: -1, unk: -1);

                string a12Path = Path.Combine(dir, "tiny.a12");
                WeightFile.Write(a12Path, weights, vocab, new WeightSource("tiny", new string('a', 64), "MIT", "test"));

                svc.LoadModelWeightsAsync(a12Path).GetAwaiter().GetResult();
                TestHarness.Assert(svc.IsModelLoaded, "Tiny .a12 file should load into paged Decoder.");
                IReadOnlyList<TensorStatistics> tensorStatistics =
                    svc.GetLoadedModelTensorStatisticsAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(20, tensorStatistics.Count,
                    "Two layers plus token_embd and output_norm should produce twenty tensor summaries.");
                TestHarness.Assert(tensorStatistics.Any(tensor => tensor.Name == "blk.0.attn_q") &&
                                   tensorStatistics.Any(tensor => tensor.Name == "token_embd"),
                    "Tensor summary service should expose layer and embedding metadata.");

                int importProgressReports = 0;
                var importProgress = new SynchronousProgress<A12VocabImportProgress>(_ => importProgressReports++);
                A12VocabImportResult imported = svc.ImportLoadedModelVocabularyAsync(importProgress).GetAwaiter().GetResult();
                TestHarness.AssertEqual(300, imported.TokenCount, "Graph import should consume the loaded model vocabulary.");
                TestHarness.AssertEqual(300, imported.TokensAdded, "The first graph import should trust every tiny-model token.");
                TestHarness.AssertEqual(0, imported.MergeCount, "The tiny model has no BPE merges.");
                TestHarness.Assert(importProgressReports > 0, "Graph import should report progress through the service.");
                A12VocabImportResult repeatedImport = svc.ImportLoadedModelVocabularyAsync().GetAwaiter().GetResult();
                TestHarness.Assert(repeatedImport.WasAlreadyImported,
                    "Re-import through CoreEngineService should remain idempotent.");
                TestHarness.AssertEqual(300, LRD_Core.Instance.GetTrustedWordsBySenseID(imported.SenseId).Count,
                    "The trusted graph should contain one model word per token.");
                VisualizerSnapshotDto modelSnapshot = svc.BuildGraphSnapshotAsync(maxNodes: 1_000).GetAwaiter().GetResult();
                TestHarness.Assert(modelSnapshot.Nodes.Any(node => node.ModelTokenId == 0),
                    "Visualizer snapshots should expose token IDs for imported Model words.");
                IReadOnlyList<VisualizerTokenSimilarityDto> nearestTokens =
                    svc.GetLoadedModelTokenSimilaritiesAsync(tokenId: 0, topK: 4, minimumCosine: 0.0).GetAwaiter().GetResult();
                TestHarness.AssertEqual(4, nearestTokens.Count,
                    "Loaded-model similarity service should return the requested top-K token results.");
                TestHarness.Assert(nearestTokens.All(token => float.IsFinite(token.Cosine) &&
                                                              imported.TokenWordIds[token.TokenId] == token.WordId),
                    "Every similarity result should carry a finite cosine and deterministic graph word ID.");
                IReadOnlyList<ProjectionNorm> projectionNorms =
                    svc.GetLoadedModelTokenProjectionNormsAsync(tokenId: 0).GetAwaiter().GetResult();
                string[] expectedProjectionNames =
                {
                    "attn_q", "attn_k", "attn_v", "attn_output", "ffn_gate", "ffn_up"
                };
                TestHarness.AssertEqual(12, projectionNorms.Count,
                    "The token-to-layer projection service should return six embedding-width norms for each of two layers.");
                TestHarness.Assert(projectionNorms.Select(projection => projection.Name)
                        .SequenceEqual(Enumerable.Range(0, 2)
                            .SelectMany(layer => expectedProjectionNames.Select(name => $"blk.{layer}.{name}"))),
                    "Projection norm records should preserve the inspector's stable layer/tensor order.");
                TestHarness.Assert(projectionNorms.All(projection => float.IsFinite(projection.L2Norm) && projection.L2Norm >= 0.0f),
                    "Loaded-model projection norm service results should be finite and non-negative.");
                bool invalidProjectionTokenRejected = false;
                try
                {
                    _ = svc.GetLoadedModelTokenProjectionNormsAsync(tokenId: 300).GetAwaiter().GetResult();
                }
                catch (ArgumentOutOfRangeException)
                {
                    invalidProjectionTokenRejected = true;
                }
                TestHarness.Assert(invalidProjectionTokenRejected,
                    "The service should preserve the inspector's vocabulary-bound check for invalid token IDs.");

                // 1. Direct Single-Turn prompt uses batched prefill (no LoRA attached)
                bool sawBatchedPrefill = false;
                var directProg = new SynchronousProgress<InferenceStreamUpdateDto>(u =>
                {
                    if (u.StatusLine.Contains("batched prefill", StringComparison.OrdinalIgnoreCase))
                        sawBatchedPrefill = true;
                });

                var directRes = svc.RunDirectPromptAsync(
                    "  Hello  \r\n",
                    new DirectPromptOptionsDto(MaxTokens: 4, Temperature: 0.7, TopP: 0.8, Seed: 1, UseChatTemplate: true),
                    directProg).GetAwaiter().GetResult();

                TestHarness.Assert(sawBatchedPrefill, "Paged Decoder without LoRA must use PrefillBatched.");
                TestHarness.AssertEqual("Hello", directRes.Turns[0].Content, "Direct prompt input must be trimmed.");

                // 2. Attach zero LoRA adapter and verify automatic fallback to sequential prefill
                WeightModel loadedMeta = WeightFile.Read(a12Path);
                var lora = new LoraAdapter(loadedMeta.FileSha256, rank: 4, alpha: 4.0f);
                lora.SetTarget(0, LoraAdapter.Kind.Q, new float[4 * 128], new float[128 * 4]);
                string loraPath = Path.Combine(dir, "zero.lora");
                lora.Write(loraPath);

                svc.AttachLoraAdapterAsync(loraPath).GetAwaiter().GetResult();
                bool sawSequentialPrefill = false;
                var loraProg = new SynchronousProgress<InferenceStreamUpdateDto>(u =>
                {
                    if (u.StatusLine.Contains(": prefill (", StringComparison.OrdinalIgnoreCase))
                        sawSequentialPrefill = true;
                });

                var loraRes = svc.RunDirectPromptAsync(
                    "Hello",
                    new DirectPromptOptionsDto(MaxTokens: 4, Temperature: 0.7, TopP: 0.8, Seed: 1, UseChatTemplate: true),
                    loraProg).GetAwaiter().GetResult();

                TestHarness.Assert(sawSequentialPrefill, "With LoRA attached, prefill must fall back cleanly to sequential Forward.");
                TestHarness.AssertEqual(directRes.DetailedText, loraRes.DetailedText, "Zero LoRA fallback must produce identical output to batched prefill.");

                svc.DetachLoraAdapter();
                svc.UnloadModelWeights();
            }
            finally
            {
                svc.UnloadModelWeights();
                svc.ResetCoreAsync().GetAwaiter().GetResult();
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void RealGroundingAndKnowledgeToolsTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();
            try
            {
                svc.IngestDirectTextAsync("Zebra staged knowledge.", null, isDryRun: false).GetAwaiter().GetResult();
                var tokenizer = new BpeTokenizer(Array.Empty<(int, int)>());
                var directModel = new CapturingLocalModel(new ScriptedByteLocalModel(Encoding.UTF8.GetBytes("OK")));
                svc.TestModelOverride = (directModel, tokenizer);
                svc.RunDirectPromptAsync("Zebra", new DirectPromptOptionsDto(MaxTokens: 1, UseChatTemplate: false,
                    GroundWithCoreKnowledge: true, IncludeUntrustedStagedText: true)).GetAwaiter().GetResult();
                string directInput = tokenizer.Decode(directModel.InputTokens);
                TestHarness.Assert(directInput.Contains("[UNTRUSTED/STAGED]", StringComparison.Ordinal), "Direct RAG must label staged evidence.");
                TestHarness.Assert(directInput.Contains("Zebra staged knowledge.", StringComparison.Ordinal), "Direct RAG must inject matching staged text before prefill.");

                string toolCall = "<tool_call>{\"name\":\"KnowledgeSkills.SearchSentences\",\"args\":{\"query\":\"Zebra\"}}</tool_call>";
                var rcModel = new CapturingLocalModel(new ScriptedByteLocalModel(Encoding.UTF8.GetBytes(toolCall)));
                svc.TestModelOverride = (rcModel, tokenizer);
                var result = svc.RunRcInferenceAsync("Zebra", new RcRunOptionsDto(MaxTurns: 1,
                    ReasoningTokenLimit: toolCall.Length * 3, SummaryTokenLimit: 16,
                    GroundWithCoreKnowledge: true, IncludeUntrustedStagedText: true, EnableKnowledgeTools: true)).GetAwaiter().GetResult();
                string rcInput = tokenizer.Decode(rcModel.InputTokens);
                TestHarness.Assert(!result.IsBlocked, $"Knowledge tool RC run should pass OutputGate: {result.BlockReason}");
                TestHarness.Assert(rcInput.Contains("<tool_result", StringComparison.Ordinal), "RcDecoder summary prefill must include an executed tool result.");
                TestHarness.Assert(rcInput.Contains("Zebra staged knowledge.", StringComparison.Ordinal), "KnowledgeSkills result must reach the following RC summary context.");
                TestHarness.Assert(rcInput.Contains("KnowledgeSkills.SearchSentences", StringComparison.Ordinal), "Tool instructions must be appended to the effective RC problem.");
                TestHarness.AssertEqual("Zebra", result.Turns[0].Content, "User-facing RC history should retain the original prompt, not retrieved context.");
            }
            finally
            {
                svc.TestModelOverride = null;
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        private sealed class SynchronousProgress<T> : IProgress<T>
        {
            private readonly Action<T> handler;
            public SynchronousProgress(Action<T> handler) => this.handler = handler;
            public void Report(T value) => handler(value);
        }

        private sealed class CapturingLocalModel : ILocalModel
        {
            private readonly ILocalModel inner;
            public CapturingLocalModel(ILocalModel inner) => this.inner = inner;
            public List<int> InputTokens { get; } = new();
            public int VocabSize => inner.VocabSize;
            public int MaxContext => inner.MaxContext;
            public int Length => inner.Length;
            public void Reset()
            {
                InputTokens.Clear();
                inner.Reset();
            }
            public float[] Forward(int token, int position)
            {
                InputTokens.Add(token);
                return inner.Forward(token, position);
            }
        }

        private static void SphereFirstServiceOverviewScopeNeighborsTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: false).GetAwaiter().GetResult();
            try
            {
                svc.IngestDirectTextAsync("Alpha beta gamma. Beta delta epsilon. Gamma zeta eta theta.", null, isDryRun: false)
                    .GetAwaiter().GetResult();

                VisualizerOverviewDto overview = svc.BuildVisualizerOverviewAsync().GetAwaiter().GetResult();
                TestHarness.Assert(overview.TotalNodeCount > 0, "Sphere-first overview should index the staged graph.");
                TestHarness.AssertEqual(overview.TotalNodeCount, overview.Buckets.Sum(bucket => bucket.NodeCount),
                    "Overview bucket counts should sum to the full-store total (not a capped snapshot).");
                TestHarness.AssertEqual(overview.Layout?.Buckets.Count ?? -1, overview.Buckets.Count,
                    "Overview should carry one row per layout bucket sphere.");

                VisualizerOverviewBucketDto largest = overview.Buckets
                    .OrderByDescending(bucket => bucket.NodeCount)
                    .ThenBy(bucket => bucket.BucketKey, StringComparer.Ordinal)
                    .First();
                TestHarness.Assert(largest.NodeCount >= 2, "The staged fixture should produce a multi-node leaf bucket.");

                VisualizerScopeDto firstPage = svc.GetVisualizerScopeAsync(
                    new VisualizerScopeRequest(largest.BucketKey, null, MaxNodes: 2, MaxLinks: 100)).GetAwaiter().GetResult();
                TestHarness.AssertEqual(largest.NodeCount, firstPage.TotalNodeCount,
                    "Scope totals should describe the whole leaf, not the returned page.");
                TestHarness.AssertEqual(Math.Min(2, largest.NodeCount), firstPage.Nodes.Count,
                    "Scope pages should honor the requested ceiling page size.");
                TestHarness.Assert(firstPage.Nodes.All(node =>
                        string.Equals(node.LayoutBucketKey, largest.BucketKey, StringComparison.Ordinal)),
                    "Scoped nodes should come only from the requested bucket.");
                var firstPageIds = firstPage.Nodes.Select(node => node.Id).ToHashSet();
                TestHarness.Assert(firstPage.Links.All(link =>
                        firstPageIds.Contains(link.SourceId) && firstPageIds.Contains(link.TargetId)),
                    "Scoped links should have both endpoints inside the returned page.");

                VisualizerScopeDto secondPage = svc.GetVisualizerScopeAsync(
                    new VisualizerScopeRequest(largest.BucketKey, null, MaxNodes: 2, MaxLinks: 100, Offset: 2)).GetAwaiter().GetResult();
                TestHarness.Assert(!secondPage.Nodes.Select(node => node.Id).Intersect(firstPageIds).Any(),
                    "Paged scope loads should be disjoint by offset.");

                VisualizerNeighborResultDto neighbors = svc.GetVisualizerNeighborsAsync(
                    new[] { firstPage.Nodes[0].Id }, maxNeighbors: 32).GetAwaiter().GetResult();
                TestHarness.Assert(neighbors.Nodes.Count <= 32, "Neighbor reveal should respect the 32-neighbor bound.");
                TestHarness.Assert(neighbors.Nodes.All(node => node.Id != firstPage.Nodes[0].Id),
                    "Neighbor reveal should exclude the frontier node itself.");
                TestHarness.Assert(neighbors.Links.All(link =>
                        link.SourceId == firstPage.Nodes[0].Id || link.TargetId == firstPage.Nodes[0].Id),
                    "Neighbor links should be incident to the frontier node.");

                int totalBefore = overview.TotalNodeCount;
                svc.IngestDirectTextAsync("Zxqv uniquequokka words appear now. Quokkaunique sentences follow here.", null, isDryRun: false)
                    .GetAwaiter().GetResult();
                VisualizerOverviewDto refreshed = svc.BuildVisualizerOverviewAsync().GetAwaiter().GetResult();
                TestHarness.Assert(refreshed.TotalNodeCount > totalBefore,
                    "State changes should invalidate the cached sphere-first index so new nodes appear in the overview.");
            }
            finally
            {
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        private static void ConcurrentInferenceIsSerializedTest()
        {
            var svc = new CoreEngineService();
            svc.ResetCoreAsync().GetAwaiter().GetResult();
            svc.InitializeCoreAsync(enableOutputGate: true).GetAwaiter().GetResult();
            try
            {
                var tokenizer = new BpeTokenizer(Array.Empty<(int, int)>());
                using var release = new ManualResetEventSlim(false);
                var probe = new ConcurrencyProbeModel(new ScriptedByteLocalModel(Encoding.UTF8.GetBytes("OK")), release);
                svc.TestModelOverride = (probe, tokenizer);
                var options = new DirectPromptOptionsDto(MaxTokens: 2, Temperature: 0.0, TopP: 1.0, Seed: 7);

                Task<QueryAnswerResultDto> first = svc.RunDirectPromptAsync("first run", options);
                Task<QueryAnswerResultDto> second = svc.RunDirectPromptAsync("second run", options);
                // Give both runs time to reach the decoder if they were allowed to overlap.
                Thread.Sleep(500);
                release.Set();
                Task.WaitAll(new Task[] { first, second }, TimeSpan.FromSeconds(30));

                TestHarness.Assert(first.IsCompletedSuccessfully && second.IsCompletedSuccessfully,
                    "Both queued inference runs must complete.");
                TestHarness.AssertEqual(1, probe.MaxConcurrent,
                    "Only one inference run may use the decoder at a time.");
            }
            finally
            {
                svc.TestModelOverride = null;
                svc.ResetCoreAsync().GetAwaiter().GetResult();
            }
        }

        /// <summary>Wraps a model, blocks in Forward until released, and records the highest concurrent entry count.</summary>
        private sealed class ConcurrencyProbeModel : ILocalModel
        {
            private readonly ILocalModel inner;
            private readonly ManualResetEventSlim release;
            private int active;
            private int maxConcurrent;

            public ConcurrencyProbeModel(ILocalModel inner, ManualResetEventSlim release)
            {
                this.inner = inner;
                this.release = release;
            }

            public int MaxConcurrent => Volatile.Read(ref maxConcurrent);
            public int VocabSize => inner.VocabSize;
            public int MaxContext => inner.MaxContext;
            public int Length => inner.Length;

            public void Reset() => inner.Reset();

            public float[] Forward(int token, int position)
            {
                int running = Interlocked.Increment(ref active);
                int observed;
                while (running > (observed = Volatile.Read(ref maxConcurrent)) &&
                       Interlocked.CompareExchange(ref maxConcurrent, running, observed) != observed)
                {
                }
                try
                {
                    release.Wait(TimeSpan.FromSeconds(10));
                    return inner.Forward(token, position);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            }
        }

        private sealed class ScriptedByteLocalModel : ILocalModel
        {
            private readonly byte[] script;

            public ScriptedByteLocalModel(byte[] script) => this.script = script;
            public int VocabSize => 256;
            public int MaxContext => 16384;
            public int Length { get; private set; }

            public void Reset()
            {
                Length = 0;
            }

            public float[] Forward(int tokenId, int pos)
            {
                Length = pos + 1;
                var logits = new float[256];
                for (int i = 0; i < logits.Length; i++) logits[i] = -50f;
                byte nextByte = script[pos % script.Length];
                logits[nextByte] = 50f;
                return logits;
            }
        }
    }
}
