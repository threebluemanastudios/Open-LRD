using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Workbench;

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
            TestHarness.Run("DirectPromptViewModel (Tab 4) trims input, shares loaded model state, and runs single-turn prompts", DirectPromptTab4Test);
            TestHarness.Run("Workbench knowledge grounding and tool toggles flow into inference options", KnowledgeGroundingOptionsTest);
            TestHarness.Run("CandidateRankingViewModel filters candidates by confidence", CandidateFilterTest);
            TestHarness.Run("WorkbenchViewModel clears all answers and history", ClearAllTest);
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

        private static void KnowledgeGroundingOptionsTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true };
            var wb = new NlpWorkbenchViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            wb.RcReasoning.GroundWithCoreKnowledge = true;
            wb.RcReasoning.IncludeUntrustedStagedText = true;
            wb.RcReasoning.EnableKnowledgeTools = true;
            wb.RcReasoning.RunRcCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.LastRcOptions!.GroundWithCoreKnowledge, "RC grounding toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.IncludeUntrustedStagedText, "RC staged-text toggle must reach the service options.");
            TestHarness.Assert(engine.LastRcOptions.EnableKnowledgeTools, "RC tool toggle must reach the service options.");

            wb.DirectPrompt.GroundWithCoreKnowledge = true;
            wb.DirectPrompt.IncludeUntrustedStagedText = true;
            wb.DirectPrompt.SendPromptCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(engine.LastDirectOptions!.GroundWithCoreKnowledge, "Direct grounding toggle must reach the service options.");
            TestHarness.Assert(engine.LastDirectOptions.IncludeUntrustedStagedText, "Direct staged-text toggle must reach the service options.");
            TestHarness.Assert(!wb.DirectPrompt.UseChatTemplate || engine.LastDirectOptions.UseChatTemplate, "ChatML option must remain independent.");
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
    }
}
