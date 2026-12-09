using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Workbench;
using OPEN_LRD.Model_Importer;

namespace OPEN_LRD.Desktop.Tests
{
    public static class WorkbenchViewModelTests
    {
        public static void RunAll()
        {
            TestHarness.Run("WorkbenchViewModel disables Ask on empty query", EmptyQueryTest);
            TestHarness.Run("WorkbenchViewModel executes quick query and updates candidates", ExecuteQueryTest);
            TestHarness.Run("GraphExplorerViewModel searches nodes, adds link, finds Yen paths, and applies feedback", GraphExplorerAndLinkLearningTest);
            TestHarness.Run("SkillsRunnerViewModel evaluates expressions and dispatches FunctionBox skills", SkillsAndExpressionRunnerTest);
            TestHarness.Run("RcReasoningViewModel trims input, streams live turns, manages .a12/.lora, and handles OutputGate blocks", RcReasoningLifecycleTest);
            TestHarness.Run("RcReasoningViewModel imports the loaded .a12 vocabulary only into a mutable graph", ImportLoadedVocabularyTest);
            TestHarness.Run("RcReasoningViewModel auto-syncs vocabulary only when enabled and mutable", AutoSyncVocabularyOnLoadTest);
            TestHarness.Run("DirectPromptViewModel (Tab 4) trims input, shares loaded model state, and runs single-turn prompts", DirectPromptTab4Test);
            TestHarness.Run("Workbench knowledge grounding and tool toggles flow into inference options", KnowledgeGroundingOptionsTest);
            TestHarness.Run("RcReasoningViewModel validates coding workspace and forwards coding options", CodingToolsOptionsTest);
            TestHarness.Run("CandidateRankingViewModel filters candidates by confidence", CandidateFilterTest);
            TestHarness.Run("WorkbenchViewModel clears all answers and history", ClearAllTest);
            TestHarness.Run("WorkbenchViewModel saves detailed trace to a .txt file", SaveTraceTest);
        }

        private static void EmptyQueryTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new NlpWorkbenchViewModel(engine, dialog, dispatcher);

            vm.QueryText = "";
            TestHarness.Assert(!vm.AskCommand.CanExecute(null), "Empty query should disable AskCommand.");

            vm.QueryText = "What is gravity?";
            TestHarness.Assert(vm.AskCommand.CanExecute(null), "Non-empty query should enable AskCommand.");
        }

        private static void ExecuteQueryTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new NlpWorkbenchViewModel(engine, dialog, dispatcher);

            vm.QueryText = "What is gravity?";
            vm.AskCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.AssertEqual("Simulated answer", vm.ShortAnswer, "ShortAnswer should match mock engine output.");
            TestHarness.AssertEqual("Detailed explanation", vm.DetailedAnswer, "DetailedAnswer should match mock engine output.");
            TestHarness.Assert(!vm.IsBlocked, "IsBlocked should be false.");
            TestHarness.AssertEqual(1, vm.CandidateRanking.Candidates.Count, "Candidates collection should be populated.");
            TestHarness.AssertEqual("TargetConcept", vm.CandidateRanking.Candidates[0].Label, "Candidate label should match.");
            TestHarness.AssertEqual(2, vm.SessionHistory.Turns.Count, "Turns collection should have 2 turns.");
        }

        private static void GraphExplorerAndLinkLearningTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var wb = new NlpWorkbenchViewModel(engine, dialog, dispatcher);
            var gx = wb.GraphExplorer;

            gx.SearchNodesCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(1, gx.MatchedNodes.Count, "Should populate matched nodes.");
            gx.UseSelectedAsSourceCommand.Execute(null);
            TestHarness.AssertEqual(engine.MockSnapshotNodes[0].Id.ToString(), gx.SourceNodeIdText, "Source ID should populate from selection.");

            gx.TargetNodeIdText = engine.MockSnapshotNodes[1].Id.ToString();
            gx.AddLinkCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(16, engine.TrustedLinkCount, "TrustedLinkCount should increment after AddLink.");

            gx.FindPathsCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(1, wb.CandidateRanking.Candidates.Count, "Yen path search should populate CandidateRanking.");
            TestHarness.Assert(wb.ShortAnswer.Contains("Best Path Score"), "Workbench ShortAnswer should show best path score.");

            gx.ApplyFeedbackCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(wb.ShortAnswer.Contains("Loss:"), "Feedback should report prior -> predicted loss.");
        }

        private static void SkillsAndExpressionRunnerTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var wb = new NlpWorkbenchViewModel(engine, dialog, dispatcher);
            var sr = wb.SkillsRunner;

            sr.SelectedSymbolicOp = "Differentiate";
            sr.ExpressionText = "x^2";
            sr.EvaluateExpressionCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(sr.ExpressionOutput.Contains("2*x"), "Symbolic evaluation should update ExpressionOutput.");

            sr.CapabilityFilter = "Gcd";
            TestHarness.AssertEqual(1, sr.FilteredCapabilities.Count, "Capability filter should match Math_1.Gcd.");
            TestHarness.AssertEqual(2, sr.ParameterSlots.Count, "Gcd should generate 2 parameter slots.");
            sr.ParameterSlots[0].RawValue = "84";
            sr.ParameterSlots[1].RawValue = "126";
            sr.StageFunctionBox = true;
            sr.PromoteTrusted = true;

            sr.DispatchSkillCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(sr.DispatchOutput.Contains("42"), "DispatchOutput should include result 42.");
            TestHarness.Assert(sr.DispatchOutput.Contains("Trusted"), "DispatchOutput should report Trusted promotion.");
        }

        private static void RcReasoningLifecycleTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var wb = new NlpWorkbenchViewModel(engine, dialog, dispatcher);
            var rc = wb.RcReasoning;

            rc.ModelFilePath = "C:\\models\\phi4.a12";
            rc.LoadModelCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.IsModelLoaded, "Model should be marked loaded.");
            TestHarness.AssertEqual(100.0, rc.OperationProgressPercent,
                "A load-only operation should finish at 100%.");
            TestHarness.Assert(!rc.IsOperationProgressVisible,
                "The load progress bar should hide when the operation completes.");

            rc.LoraFilePath = "C:\\models\\math.lora";
            rc.AttachLoraCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(rc.ModelStatus.Contains("+ LoRA"), "ModelStatus should reflect attached LoRA.");
            TestHarness.Assert(wb.DirectPrompt.ModelStatus.Contains("+ LoRA"), "Tab 4 DirectPrompt should sync shared ModelStatus via StateChanged.");

            // Verify trailing whitespace/newlines in TextBox are trimmed before feeding RcDecoder
            rc.ProblemPrompt = "   What is 17 * 23?  \r\n\n  ";
            rc.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual("What is 17 * 23?", engine.LastRcPrompt, "RcReasoningViewModel must trim ProblemPrompt before calling RcDecoder.");
            TestHarness.AssertEqual("391", wb.ShortAnswer, "RC run should set ShortAnswer to 391.");
            TestHarness.Assert(!wb.IsBlocked, "Normal RC run should not be blocked.");
            TestHarness.AssertEqual(3, wb.SessionHistory.Turns.Count, "SessionHistory should capture Problem + Reasoning + Summary turns.");

            rc.StageLastAnswerCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(3, engine.UntrustedNodeCount, "StageLastAnswer should stage untrusted answer.");

            // Simulate OutputGate block
            engine.OnRunRc = (prompt, _, _, _) => Task.FromResult(new QueryAnswerResultDto(
                "[BLOCKED BY OUTPUT GATE]",
                "Rule ID: proc-exec",
                true,
                "Rule 'proc-exec' triggered",
                Array.Empty<CandidateDisplayRow>(),
                new List<TurnDisplayRow>
                {
                    new(0, "Problem", prompt, DateTime.UtcNow),
                    new(1, "OutputGate", "Blocked", DateTime.UtcNow, true)
                }));

            rc.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(wb.IsBlocked, "Workbench IsBlocked should be true when OutputGate triggers.");
            TestHarness.Assert(wb.StatusMessage.Contains("Output Gate"), "Status should report Output Gate block.");

            rc.DetachLoraCommand.Execute(null);
            rc.UnloadModelCommand.Execute(null);
            TestHarness.Assert(!engine.IsModelLoaded, "Model should unload cleanly.");
        }

        private static void DirectPromptTab4Test()
        {
            var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true, LoadedModelSummary = "Phi-4-mini.a12" };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var wb = new NlpWorkbenchViewModel(engine, dialog, dispatcher);
            var dp = wb.DirectPrompt;

            dp.PromptText = "  Hello  \r\n ";
            dp.SendPromptCommand.ExecuteAsync().GetAwaiter().GetResult();

            TestHarness.AssertEqual("Hello", engine.LastDirectPrompt, "DirectPromptViewModel must trim PromptText before execution.");
            TestHarness.Assert(wb.ShortAnswer.Contains("Hello! You said: Hello"), "DirectPrompt should update Workbench ShortAnswer.");
            TestHarness.AssertEqual(2, wb.SessionHistory.Turns.Count, "DirectPrompt should record User + Assistant turns.");
            TestHarness.Assert(!wb.IsBlocked, "Normal direct prompt should not be blocked.");
        }

        private static void ImportLoadedVocabularyTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var wb = new NlpWorkbenchViewModel(engine, dialog, dispatcher);
            var command = wb.RcReasoning.ImportVocabularyCommand;

            TestHarness.Assert(command.CanExecute(null), "Import should be enabled when a model and mutable core are available.");
            A12VocabImportResult expected = new A12VocabImportResult(
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                tokenCount: 12, tokensAdded: 10, tokensReused: 2, mergeCount: 7,
                linksAdded: 14, linksSkipped: 0, tokenWordIds: new Dictionary<int, Guid>());
            engine.OnImportLoadedModelVocabulary = (progress, cancellationToken) =>
            {
                progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Tokens, 12, 12));
                return Task.FromResult(expected);
            };

            command.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(wb.RcReasoning.StatusMessage.Contains("12 tokens (10 added, 2 reused)", StringComparison.Ordinal),
                "Import completion should summarize token counts.");
            TestHarness.Assert(wb.RcReasoning.StatusMessage.Contains("7 merges (14 links added, 0 skipped)", StringComparison.Ordinal),
                "Import completion should summarize merge-link counts.");
            TestHarness.AssertEqual(100.0, wb.RcReasoning.OperationProgressPercent,
                "A manual vocabulary import should finish at 100%.");
            TestHarness.Assert(!wb.RcReasoning.IsOperationProgressVisible,
                "The manual vocabulary import progress bar should hide when complete.");
            TestHarness.Assert(dialog.Errors.Count == 0, "A successful graph import should not report an error.");

            engine.StorageMode = "Disk-Paged Read-Only";
            engine.RaiseStateChanged();
            TestHarness.Assert(!command.CanExecute(null), "Import should be disabled for a read-only disk-paged core.");

            engine.StorageMode = "In-Memory Mutable";
            engine.IsModelLoaded = false;
            engine.RaiseStateChanged();
            TestHarness.Assert(!command.CanExecute(null), "Import should be disabled when no model is loaded.");
        }

        private static void AutoSyncVocabularyOnLoadTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var wb = new NlpWorkbenchViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            int importCalls = 0;
            engine.OnLoadModelWeights = (_, _, progress) =>
            {
                progress?.Report(new A12ModelLoadProgressDto(0, "Verifying SHA-256 trailer"));
                progress?.Report(new A12ModelLoadProgressDto(50, "Reading tensor payload"));
                progress?.Report(new A12ModelLoadProgressDto(100, "Model loaded"));
                return Task.CompletedTask;
            };
            engine.OnImportLoadedModelVocabulary = (progress, _) =>
            {
                importCalls++;
                progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Provenance, 1, 1));
                progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Tokens, 1, 1));
                progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Merges, 1, 1));
                return Task.FromResult(new A12VocabImportResult(
                    "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                    tokenCount: 2, tokensAdded: 2, tokensReused: 0, mergeCount: 1,
                    linksAdded: 2, linksSkipped: 0, tokenWordIds: new Dictionary<int, Guid>()));
            };

            RcReasoningViewModel reasoning = wb.RcReasoning;
            TestHarness.Assert(!reasoning.AutoSyncVocabularyToGraphOnLoad,
                "Auto-sync should be opt-in and off by default.");
            reasoning.ModelFilePath = "tiny.a12";
            reasoning.LoadModelCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(0, importCalls, "Loading should not import when auto-sync is off.");

            reasoning.AutoSyncVocabularyToGraphOnLoad = true;
            reasoning.LoadModelCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(1, importCalls, "Loading should import once when auto-sync is enabled and core is mutable.");
            TestHarness.AssertEqual(100.0, reasoning.OperationProgressPercent,
                "A combined load and auto-sync operation should finish at 100%.");
            TestHarness.Assert(!reasoning.IsOperationProgressVisible,
                "The combined load and auto-sync progress bar should hide when complete.");
            TestHarness.Assert(reasoning.StatusMessage.Contains("auto-sync imported 2 tokens", StringComparison.Ordinal),
                "Auto-sync completion should report imported token counts.");

            engine.StorageMode = "Disk-Paged Read-Only";
            reasoning.LoadModelCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(1, importCalls, "Auto-sync must not attempt mutations in a read-only graph.");
            TestHarness.Assert(reasoning.StatusMessage.Contains("was skipped because the core is not mutable", StringComparison.Ordinal),
                "A read-only graph should produce an explicit auto-sync skip message.");
        }

        private static void KnowledgeGroundingOptionsTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true };
            var wb = new NlpWorkbenchViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            wb.RcReasoning.GroundWithCoreKnowledge = true;
            wb.RcReasoning.IncludeUntrustedStagedText = true;
            wb.RcReasoning.EnableKnowledgeTools = true;
            wb.RcReasoning.EnableStageTools = true;
            wb.RcReasoning.EnableTrustTools = true;
            wb.RcReasoning.SelectedPromptTemplateId = "math";
            wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.LastRcOptions!.GroundWithCoreKnowledge, "RC grounding toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.IncludeUntrustedStagedText, "RC staged-text toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.EnableKnowledgeTools, "RC tool toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.EnableStageTools, "RC stage toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.EnableTrustTools, "RC trust toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.PromptTemplateId == "math",
                "The selected prompt-template id must be recorded in the RC run options.");
            TestHarness.Assert(wb.RcReasoning.PromptTemplateChoices.Any(choice => choice.Id == "paper" && choice.Category == "word"),
                "The prompt-template dropdown must expose the registry entries.");

            wb.DirectPrompt.GroundWithCoreKnowledge = true;
            wb.DirectPrompt.IncludeUntrustedStagedText = true;
            wb.DirectPrompt.SendPromptCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.LastDirectOptions!.GroundWithCoreKnowledge, "Direct grounding toggle must reach the service options.");
            TestHarness.Assert(engine.LastDirectOptions.IncludeUntrustedStagedText, "Direct staged-text toggle must reach the service options.");
            TestHarness.Assert(!wb.DirectPrompt.UseChatTemplate || engine.LastDirectOptions.UseChatTemplate, "Chat template option must remain independent.");

            wb.DirectPrompt.SelectedPromptTemplateId = "code";
            TestHarness.AssertEqual("0.15", wb.DirectPrompt.TemperatureText, "Code mode should preselect a low temperature.");
            TestHarness.AssertEqual("0.9", wb.DirectPrompt.TopPText, "Code mode should preselect top-p 0.9.");
            TestHarness.AssertEqual("500", wb.DirectPrompt.MaxTokensText, "Code mode should preselect a bounded token budget.");
            wb.DirectPrompt.SendPromptCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.LastDirectOptions!.PromptTemplateId == "code",
                "The selected direct prompt template id must reach the service options.");
            TestHarness.Assert(engine.LastDirectOptions.StopSequences!.Contains("<br"),
                "Code mode must enable conservative stop sequences by default.");
            TestHarness.Assert(!engine.LastDirectOptions.StopSequences!.Contains("https://"),
                "URL stops must stay off until enabled.");
            wb.DirectPrompt.StopAtUrls = true;
            wb.DirectPrompt.SendPromptCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.LastDirectOptions.StopSequences!.Contains("https://"),
                "Enabling URL stops must add them to the code stop list.");
        }

        private static void CodingToolsOptionsTest()
        {
            string directory = Path.Combine(Path.GetTempPath(), "open-lrd-coding-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true };
                var wb = new NlpWorkbenchViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
                TestHarness.Assert(!wb.RcReasoning.EnableCodingTools && wb.RcReasoning.CodingWorkspacePath.Length == 0,
                    "Coding tools must default off with no workspace.");
                TestHarness.Assert(!wb.RcReasoning.EnableScratchpadTool, "Scratchpad must default off.");
                TestHarness.Assert(!wb.RcReasoning.EnableCodingWrites, "Coding writes must default off.");
                wb.RcReasoning.EnableCodingWrites = true;
                wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.Assert(engine.LastRcOptions is null, "Writes without coding tools must not reach the service.");
                TestHarness.Assert(wb.RcReasoning.StatusMessage.Contains("require", StringComparison.OrdinalIgnoreCase),
                    "Writes without coding tools must produce an explicit status.");
                wb.RcReasoning.EnableCodingWrites = false;
                wb.RcReasoning.EnableCodingTools = true;
                wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.Assert(engine.LastRcOptions is null, "An enabled coding run without a workspace must not reach the service.");
                TestHarness.Assert(wb.RcReasoning.StatusMessage.Contains("require", StringComparison.OrdinalIgnoreCase),
                    "A missing workspace must produce an explicit status.");
                wb.RcReasoning.CodingWorkspacePath = directory;
                wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.Assert(engine.LastRcOptions!.EnableCodingTools, "Coding toggle must reach the service options.");
                TestHarness.AssertEqual(directory, engine.LastRcOptions.CodingWorkspacePath, "Workspace path must reach the service options.");
                wb.RcReasoning.EnableScratchpadTool = true;
                wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.Assert(engine.LastRcOptions.EnableScratchpadTool, "Scratchpad toggle must flow independently to the service options.");
                wb.RcReasoning.EnableCodingWrites = true;
                wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.Assert(engine.LastRcOptions.EnableCodingWrites, "Approved coding writes must flow to the service options.");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        }

        private static void CandidateFilterTest()
        {
            var rankingVm = new CandidateRankingViewModel();
            var candidates = new List<CandidateDisplayRow>
            {
                new(Guid.NewGuid(), "HighConf", "Concept", 0.9, 0.9, 1, "Implies", "A -> B"),
                new(Guid.NewGuid(), "LowConf", "Concept", 0.3, 0.3, 1, "Implies", "A -> C")
            };

            rankingVm.SetCandidates(candidates);
            TestHarness.AssertEqual(2, rankingVm.Candidates.Count, "All candidates visible with 0 filter.");

            rankingVm.MinConfidenceFilter = 0.5;
            TestHarness.AssertEqual(1, rankingVm.Candidates.Count, "Only HighConf should pass 0.5 filter.");
            TestHarness.AssertEqual("HighConf", rankingVm.Candidates[0].Label, "HighConf should remain.");
        }

        private static void ClearAllTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new NlpWorkbenchViewModel(engine, dialog, dispatcher);

            vm.QueryText = "test query";
            vm.AskCommand.ExecuteAsync().GetAwaiter().GetResult();

            vm.ClearCommand.Execute(null);

            TestHarness.AssertEqual(string.Empty, vm.QueryText, "QueryText should be empty.");
            TestHarness.AssertEqual(string.Empty, vm.ShortAnswer, "ShortAnswer should be empty.");
            TestHarness.AssertEqual(0, vm.CandidateRanking.Candidates.Count, "Candidates should be empty.");
            TestHarness.AssertEqual(0, vm.SessionHistory.Turns.Count, "Turns should be empty.");
        }

        private static void SaveTraceTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new NlpWorkbenchViewModel(engine, dialog, dispatcher);

            vm.QueryText = "What is gravity?";
            vm.AskCommand.ExecuteAsync().GetAwaiter().GetResult();

            string tempFile = Path.GetTempFileName();
            try
            {
                dialog.SaveFileDialogResult = tempFile;
                vm.SaveTraceCommand.Execute(null);

                TestHarness.AssertEqual(vm.DetailedAnswer, File.ReadAllText(tempFile), "Saved trace should match DetailedAnswer.");

                dialog.SaveFileDialogResult = null;
                vm.SaveTraceCommand.Execute(null);
                TestHarness.AssertEqual(vm.DetailedAnswer, File.ReadAllText(tempFile), "Cancelled save should leave the file untouched.");
            }
            finally
            {
                File.Delete(tempFile);
            }
        }
    }
}
