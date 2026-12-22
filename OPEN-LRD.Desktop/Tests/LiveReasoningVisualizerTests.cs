using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels.Visualizer;

namespace OPEN_LRD.Desktop.Tests
{
    public static class LiveReasoningVisualizerTests
    {
        public static void RunAll()
        {
            TestHarness.Run("VisualizerViewModel live mode steps tokens without loading the graph snapshot", LiveStepFlowTest);
            TestHarness.Run("VisualizerViewModel live mode bypasses graph filters and restores graph layout on mode return", LiveModeIsolationTest);
            TestHarness.Run("VisualizerViewModel validates live settings, model gate, failures, and dispose cleanup", LiveValidationAndCleanupTest);
            TestHarness.Run("VisualizerViewModel stages live interventions and shows trace rows plus inspector details", LiveInterventionAndTraceTest);
            TestHarness.Run("VisualizerViewModel previews, adopts, discards, forks, activates, and discards live branches with lanes", LivePreviewAndBranchTest);
            TestHarness.Run("VisualizerViewModel applies, accumulates, rolls back, and clears candidate token controls", LiveTokenControlsTest);
            TestHarness.Run("VisualizerViewModel reconfigures sampling on the active live session", LiveSamplingReconfigurationTest);
            TestHarness.Run("VisualizerViewModel searches the full vocabulary and restores the top-K list", LiveCandidateSearchTest);
            TestHarness.Run("VisualizerViewModel saves a live session and replays it read-only", LiveSessionExportReplayTest);
            TestHarness.Run("VisualizerViewModel indents the branch tree and diffs a branch against the active one", LiveBranchTreeAndDiffTest);
        }

        private static LiveTokenPieceDto Piece(int id, string text) => new(id, text, text);

        private static LiveTokenCandidateDto Candidate(
            int tokenId, int rank, string display, double sampling, double raw, float logit = 0.5f, bool included = true) =>
            new(tokenId, rank, display, display, logit, raw, sampling, included);

        private static LiveReasoningBranchDto Branch(
            int id, bool active, bool completed, string? stopReason, string text,
            IReadOnlyList<LiveTokenPieceDto> tokens, int? parent = null, int fork = 0) =>
            new(id, parent, fork, active, completed, stopReason, text, tokens);

        private static LiveDistributionDto Distribution(
            IReadOnlyList<LiveTokenCandidateDto> candidates, double tail = 0.0, int vocab = 100) =>
            new(vocab, 0.7, 0.8, candidates.Count, candidates.Count == 0 ? 0 : candidates[0].TokenId,
                candidates.Count(candidate => candidate.IncludedInSampling),
                candidates.Sum(candidate => candidate.SamplingProbability), tail, 1.2, 0.7, candidates);

        private static LiveReasoningSnapshotDto Snapshot(
            LiveReasoningBranchDto activeBranch,
            IReadOnlyList<LiveReasoningBranchDto> branches,
            LiveDistributionDto? distribution,
            LiveTokenPieceDto promptTail,
            int promptTokens = 3,
            double temperature = 0.7,
            double topP = 0.8,
            int topK = 4,
            ulong seed = 123) =>
            new(promptTokens, promptTail, activeBranch, branches, distribution, temperature, topP, topK, seed);

        private static LiveStepResultDto StepResult(
            LiveReasoningSnapshotDto snapshot, int tokenId, string text, bool sampled, bool completed, string? stopReason) =>
            new(snapshot, tokenId, text, text, sampled, completed, stopReason);

        private static void LiveStepFlowTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Test Model (2L, Vocab 100)",
            };
            bool snapshotBuilt = false;
            engine.OnBuildGraphSnapshot = (_, _, _) =>
            {
                snapshotBuilt = true;
                return Task.FromResult(new VisualizerSnapshotDto(
                    Array.Empty<VisualizerNodeDto>(), Array.Empty<VisualizerLinkDto>(), 0, 0));
            };
            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            TestHarness.Assert(vm.AvailableViewModes.Any(mode => mode.StartsWith("Mode 4", StringComparison.Ordinal)),
                "Mode 4 — Live Reasoning should be advertised.");
            TestHarness.Assert(!snapshotBuilt, "Creating the Visualizer view model should not auto-build the graph snapshot.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "No graph nodes should be loaded initially.");

            vm.LivePromptText = "What is 6 * 7?";
            vm.LiveTemperatureText = "0.6";
            vm.LiveTopPText = "0.9";
            vm.LiveTopKText = "3";
            vm.LiveSeedText = "77";
            vm.LiveUseChatTemplate = false;

            LiveTokenPieceDto promptTail = Piece(9, "?");
            LiveTokenCandidateDto[] firstCandidates =
            {
                Candidate(42, 0, "Hello", 0.6, 0.2),
                Candidate(43, 1, "Hi", 0.3, 0.1),
                Candidate(44, 2, "Bye", 0.05, 0.02, 0.25f, false),
            };
            LiveReasoningBranchDto firstBranch = Branch(
                0, active: true, completed: false, stopReason: null, text: string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto firstSnapshot = Snapshot(
                firstBranch, new[] { firstBranch }, Distribution(firstCandidates, tail: 0.05), promptTail);
            engine.OnCreateLiveReasoningSession = (prompt, options, _) => Task.FromResult(firstSnapshot);

            TestHarness.Assert(vm.StartLiveReasoningCommand.CanExecute(null), "Start should be enabled with a loaded model.");
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!snapshotBuilt, "Starting a live session must not build the graph snapshot.");
            TestHarness.AssertEqual("What is 6 * 7?", engine.LastLivePrompt, "Prompt should be forwarded to the service.");
            TestHarness.AssertNotNull(engine.LastLiveOptions, "Live options should be forwarded to the service.");
            TestHarness.AssertEqual(0.6, engine.LastLiveOptions!.Temperature, "Temperature should be parsed.");
            TestHarness.AssertEqual(0.9, engine.LastLiveOptions.TopP, "Top-P should be parsed.");
            TestHarness.AssertEqual(3, engine.LastLiveOptions.TopK, "Top-K should be parsed.");
            TestHarness.AssertEqual((ulong)77, engine.LastLiveOptions.Seed, "Seed should be parsed.");
            TestHarness.AssertEqual(false, engine.LastLiveOptions.UseChatTemplate, "Chat framing option should be forwarded.");
            TestHarness.Assert(vm.IsLiveViewMode, "Starting a live session should select Mode 4.");
            TestHarness.AssertNull(vm.Layout, "Live mode should not expose the graph snapshot layout.");

            TestHarness.AssertEqual(5, vm.VisibleNodes.Count, "Prompt anchor + 3 candidates + tail node should be visible.");
            TestHarness.AssertEqual(4, vm.VisibleLinks.Count, "3 candidate links + tail link should be visible.");
            TestHarness.AssertEqual(1, vm.VisibleNodes.Count(node => node.TargetKind == "LivePromptToken"),
                "Initial live scene should have one prompt anchor.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LivePromptToken" && node.Label.Contains("?", StringComparison.Ordinal)),
                "Prompt anchor should label the prompt tail token.");
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count(node => node.TargetKind == "LiveNextToken"),
                "Live scene should render each top candidate.");
            VisualizerNodeDto topNode = vm.VisibleNodes.Single(node => node.TargetKind == "LiveNextToken" && node.ModelTokenId == 42);
            VisualizerNodeDto lowNode = vm.VisibleNodes.Single(node => node.TargetKind == "LiveNextToken" && node.ModelTokenId == 44);
            TestHarness.AssertEqual("Hello", topNode.Label, "Candidate node should use display text.");
            TestHarness.Assert(topNode.Size > lowNode.Size, "Higher-probability candidate nodes should be larger.");
            VisualizerLinkDto topLink = vm.VisibleLinks.Single(link => link.RelationType == "LiveNextToken" && link.TargetLabel == "Hello");
            TestHarness.Assert(Math.Abs(topLink.Confidence - 0.6) < 1e-9, "Candidate link confidence should equal its sampling probability.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveTailMass"), "Tail mass node should render when tail mass > 0.");
            TestHarness.AssertEqual(3, vm.LiveCandidates.Count, "Candidate rows should match the exposed top-K.");
            TestHarness.AssertEqual(42, vm.LiveCandidates[0].TokenId, "Candidate rows should preserve ranking.");
            TestHarness.Assert(vm.LiveCandidates[2].RowText.Contains("outside top-p", StringComparison.Ordinal),
                "Candidate row should mark tokens outside the top-p cutoff.");
            TestHarness.Assert(vm.StepLiveReasoningCommand.CanExecute(null), "Sample & Step should be enabled with a distribution.");
            TestHarness.Assert(!vm.CommitSelectedLiveCandidateCommand.CanExecute(null),
                "Force command should require a selected candidate.");

            LiveReasoningBranchDto secondBranch = Branch(
                0, true, false, null, "Hello", new[] { Piece(42, "Hello") });
            LiveTokenCandidateDto[] secondCandidates =
            {
                Candidate(50, 0, "world", 0.7, 0.3),
                Candidate(51, 1, "!", 0.2, 0.1),
            };
            LiveReasoningSnapshotDto secondSnapshot = Snapshot(
                secondBranch, new[] { secondBranch }, Distribution(secondCandidates, tail: 0.1), promptTail);
            engine.OnSampleLiveReasoningToken = _ =>
                Task.FromResult(StepResult(secondSnapshot, 42, "Hello", true, false, null));
            vm.StepLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(1, engine.LiveSampleCalls, "Sample & Step should call the service once.");
            TestHarness.AssertEqual("Hello", vm.LiveContinuationText, "Continuation text should include the sampled token.");
            TestHarness.Assert(vm.LiveReasoningStatus.Contains("Sampled", StringComparison.Ordinal),
                "Status should report the sampled token.");
            TestHarness.AssertEqual(2, vm.LiveCandidates.Count, "Candidate rows should update after sampling.");
            TestHarness.AssertEqual(4, vm.VisibleNodes.Count, "Current token + 2 candidates + tail = 4 live nodes.");
            TestHarness.AssertEqual(3, vm.VisibleLinks.Count, "2 candidate links + tail link = 3 live links.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveCurrentToken" && node.Label == "Hello"),
                "Committed token should become the highlighted current token.");
            TestHarness.AssertNull(vm.SelectedLiveCandidate, "Candidate selection should reset after a new snapshot.");
            TestHarness.Assert(!vm.CommitSelectedLiveCandidateCommand.CanExecute(null),
                "Force command should be disabled until a candidate is selected.");

            LiveTokenPieceDto[] thirdTokens = { Piece(42, "Hello"), Piece(51, "!") };
            LiveReasoningBranchDto thirdBranch = Branch(0, true, false, null, "Hello!", thirdTokens);
            LiveTokenCandidateDto[] thirdCandidates = { Candidate(60, 0, "?", 0.9, 0.4) };
            LiveReasoningSnapshotDto thirdSnapshot = Snapshot(
                thirdBranch, new[] { thirdBranch }, Distribution(thirdCandidates), promptTail);
            engine.OnCommitLiveReasoningToken = (tokenId, _) =>
                Task.FromResult(StepResult(thirdSnapshot, tokenId, "!", false, false, null));
            vm.SelectedLiveCandidate = vm.LiveCandidates[1];
            TestHarness.Assert(vm.CommitSelectedLiveCandidateCommand.CanExecute(null),
                "Force command should be enabled after selecting a candidate.");
            vm.CommitSelectedLiveCandidateCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(51, engine.LastLiveCommittedTokenId, "Force commit should pass the selected token id.");
            TestHarness.AssertEqual("Hello!", vm.LiveContinuationText, "Continuation text should include the forced token.");
            TestHarness.Assert(vm.LiveReasoningStatus.Contains("Forced", StringComparison.Ordinal),
                "Status should report the forced token.");
            TestHarness.AssertEqual(3, vm.VisibleNodes.Count, "2 history tokens + 1 candidate = 3 live nodes.");
            TestHarness.AssertEqual(2, vm.VisibleLinks.Count, "1 history link + 1 candidate link = 2 live links.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveHistoryToken" && node.Label == "Hello"),
                "Previous token should render as history.");
            TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveCurrentToken" && node.Label == "!"),
                "Newest token should render as current.");

            LiveReasoningBranchDto completedBranch = Branch(0, true, true, "stop-token", "Hello!", thirdTokens);
            LiveReasoningSnapshotDto completedSnapshot = Snapshot(
                completedBranch, new[] { completedBranch }, null, promptTail);
            engine.OnSampleLiveReasoningToken = _ =>
                Task.FromResult(StepResult(completedSnapshot, 25, "<stop>", true, true, "stop-token"));
            vm.StepLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(vm.IsLiveSessionCompleted, "Completed branch should mark the session completed.");
            TestHarness.Assert(!vm.StepLiveReasoningCommand.CanExecute(null), "Completed branch should disable Sample & Step.");
            TestHarness.Assert(vm.LiveReasoningStatus.Contains("completed", StringComparison.OrdinalIgnoreCase),
                "Status should report completion.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count(node => node.TargetKind == "LiveNextToken"),
                "Completed branch should hide candidate nodes.");
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count(node =>
                    node.TargetKind == "LiveCurrentToken" || node.TargetKind == "LiveHistoryToken"),
                "Completed branch should keep its history nodes.");

            TestHarness.Assert(vm.CloseLiveReasoningSessionCommand.CanExecute(null),
                "Close command should be enabled for an active session.");
            vm.CloseLiveReasoningSessionCommand.Execute(null);
            TestHarness.AssertEqual(1, engine.LiveCloseCalls, "Close command should close the service session.");
            TestHarness.Assert(!vm.HasLiveReasoningSession && !vm.IsLiveSessionCompleted, "Close command should clear session flags.");
            TestHarness.AssertEqual(0, vm.LiveCandidates.Count, "Close command should clear candidate rows.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Close command should clear the live scene.");
            TestHarness.Assert(vm.IsLiveViewMode, "Close command should leave the selected view mode unchanged.");
            TestHarness.Assert(vm.LiveReasoningStatus.Contains("closed", StringComparison.OrdinalIgnoreCase),
                "Status should report the closed session.");
        }

        private static void LiveModeIsolationTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Test Model",
            };
            int snapshotCalls = 0;
            engine.OnBuildGraphSnapshot = (_, _, _) =>
            {
                snapshotCalls++;
                return Task.FromResult(new VisualizerSnapshotDto(
                    engine.MockSnapshotNodes.ToArray(),
                    engine.MockSnapshotLinks.ToArray(),
                    engine.MockSnapshotNodes.Count,
                    engine.MockSnapshotLinks.Count,
                    1,
                    engine.MockSnapshotLayout));
            };
            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            vm.ShowClusterSpheres = false;
            vm.RefreshSnapshotCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(1, snapshotCalls, "Explicit refresh should build the graph snapshot once.");
            TestHarness.AssertNotNull(vm.Layout, "Graph mode should expose the snapshot layout.");
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Graph mode should show the snapshot nodes.");

            string liveMode = vm.AvailableViewModes.Single(mode => mode.StartsWith("Mode 4", StringComparison.Ordinal));
            vm.ViewMode = liveMode;
            TestHarness.AssertNull(vm.Layout, "Live mode should hide graph layout geometry.");
            TestHarness.Assert(!vm.IsClusterNavigationAvailable, "Cluster navigation should be unavailable in live mode.");
            TestHarness.AssertEqual(0, vm.VisibleNodes.Count, "Live mode should start empty without an active session.");

            LiveReasoningBranchDto branch = Branch(
                0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto snapshot = Snapshot(
                branch,
                new[] { branch },
                Distribution(new[] { Candidate(42, 0, "Hello", 1.0, 0.5) }),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Live prompt anchor and one candidate should be visible.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.Class == "LiveReasoning"),
                "Live mode should show only live reasoning nodes.");

            vm.SearchText = "does-not-match";
            vm.TargetKindFilter = "Sentence";
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Graph filters should not hide live reasoning nodes.");
            vm.SearchText = string.Empty;
            vm.TargetKindFilter = "All";
            vm.ViewMode = vm.AvailableViewModes[0];
            TestHarness.AssertNotNull(vm.Layout, "Returning to Mode 0 should restore the loaded snapshot layout.");
            TestHarness.AssertEqual(2, vm.VisibleNodes.Count, "Returning to Mode 0 should restore graph nodes.");
            TestHarness.Assert(vm.VisibleNodes.All(node => node.Class != "LiveReasoning"),
                "Graph mode should not retain live reasoning nodes.");
            TestHarness.AssertEqual(1, snapshotCalls, "Live session use and mode switches must not rebuild the graph snapshot.");
        }

        private static void LiveValidationAndCleanupTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = false,
                LoadedModelSummary = "No .a12 model loaded",
            };
            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            TestHarness.Assert(!vm.StartLiveReasoningCommand.CanExecute(null), "Start should be disabled without a loaded model.");
            engine.IsModelLoaded = true;
            engine.LoadedModelSummary = "Loaded Test Model";
            engine.RaiseStateChanged();
            TestHarness.AssertEqual("Loaded Test Model", vm.LiveModelSummary, "Loaded-model summary should refresh on state change.");
            TestHarness.Assert(vm.StartLiveReasoningCommand.CanExecute(null), "Start should enable after the model loads.");

            bool createCalled = false;
            engine.OnCreateLiveReasoningSession = (_, _, _) =>
            {
                createCalled = true;
                return Task.FromResult<LiveReasoningSnapshotDto>(null!);
            };
            vm.LivePromptText = "   ";
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!createCalled && vm.LiveReasoningStatus.Contains("prompt", StringComparison.OrdinalIgnoreCase),
                "Blank prompt should be rejected before calling the service.");
            vm.LivePromptText = "Hello";
            vm.LiveTemperatureText = "-1";
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!createCalled && vm.LiveReasoningStatus.Contains("Temperature", StringComparison.Ordinal),
                "Negative temperature should be rejected.");
            vm.LiveTemperatureText = "0.7";
            vm.LiveTopPText = "1.5";
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!createCalled && vm.LiveReasoningStatus.Contains("Top-P", StringComparison.Ordinal),
                "Out-of-range top-p should be rejected.");
            vm.LiveTopPText = "0.8";
            vm.LiveTopKText = "0";
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!createCalled && vm.LiveReasoningStatus.Contains("Top-K", StringComparison.Ordinal),
                "Out-of-range top-K should be rejected.");
            vm.LiveTopKText = "4";
            vm.LiveSeedText = "abc";
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!createCalled && vm.LiveReasoningStatus.Contains("Seed", StringComparison.Ordinal),
                "Non-numeric seed should be rejected.");
            vm.LiveSeedText = "9";

            engine.OnCreateLiveReasoningSession = (_, _, _) => throw new InvalidOperationException("boom");
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(!vm.HasLiveReasoningSession && !vm.IsLiveReasoningBusy,
                "Failed start should leave the live session inactive.");
            TestHarness.Assert(vm.LiveReasoningStatus.Contains("boom", StringComparison.Ordinal),
                "Failed start should surface the service error.");
            TestHarness.Assert(!engine.HasActiveLiveReasoningSession, "Mock session should remain inactive after a failed start.");

            LiveReasoningBranchDto branch = Branch(
                0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto snapshot = Snapshot(
                branch,
                new[] { branch },
                Distribution(new[] { Candidate(42, 0, "Hello", 1.0, 0.5) }),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);
            vm.StartLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(vm.HasLiveReasoningSession, "Successful start should activate the session.");
            engine.OnSampleLiveReasoningToken = _ => throw new InvalidOperationException("blocked token");
            vm.StepLiveReasoningCommand.ExecuteOrThrow();
            TestHarness.Assert(vm.LiveReasoningStatus.Contains("blocked token", StringComparison.Ordinal),
                "Step failure should surface the service error.");
            TestHarness.Assert(vm.HasLiveReasoningSession && !vm.IsLiveReasoningBusy,
                "Failed step should preserve the active session and clear busy state.");
            TestHarness.Assert(vm.StepLiveReasoningCommand.CanExecute(null), "Failed step should leave Sample & Step available.");

            vm.Dispose();
            TestHarness.AssertEqual(1, engine.LiveCloseCalls, "Dispose should close the active live session.");
            TestHarness.Assert(!engine.HasActiveLiveReasoningSession, "Dispose should deactivate the service session.");
        }

        private static void LiveInterventionAndTraceTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Trace Model",
            };
            LiveReasoningBranchDto branch = Branch(0, true, false, null, "A", new[] { Piece(20, "A") });
            LiveTokenCandidateDto[] candidates =
            {
                Candidate(42, 0, "Hello", 0.6, 0.2),
                Candidate(43, 1, "Hi", 0.4, 0.1),
            };
            LiveAttentionCaptureDto capture = new(
                0,
                new[]
                {
                    new LiveHeadAttentionDto(0, 0.5, new[]
                    {
                        new LiveAttentionHitDto(1, 0.75),
                        new LiveAttentionHitDto(2, 0.25),
                    }),
                    new LiveHeadAttentionDto(1, 1.2, new[] { new LiveAttentionHitDto(2, 1.0) }),
                });
            LiveStepTraceDto trace = new(
                new[] { 1.5f, 2.5f },
                new[] { 3.0f, 4.0f },
                new[] { 1f, 2f, 3f, 4f },
                new[] { 0f, 2f, 3f, 4f },
                capture);
            LiveReasoningSnapshotDto snapshot = Snapshot(
                branch,
                new[] { branch },
                Distribution(candidates),
                Piece(11, "?"),
                promptTokens: 2) with
            {
                LayerCount = 2,
                HeadCount = 2,
                VocabSize = 50,
                TraceCaptureLayer = 0,
                PromptTokenPieces = new[] { Piece(10, "hi"), Piece(11, "?") },
                LastTrace = trace,
            };
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);
            int interventionCalls = 0;
            LiveReasoningInterventionDto? lastIntervention = null;
            bool? lastPersistent = null;
            engine.OnConfigureLiveReasoningIntervention = (dto, persistent, _) =>
            {
                interventionCalls++;
                lastIntervention = dto;
                lastPersistent = persistent;
                return Task.FromResult(snapshot with
                {
                    HasPendingIntervention = dto is not null,
                    IsInterventionPersistent = persistent && dto is not null,
                });
            };

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(2, vm.LiveLayerOptions.Count, "Layer options should match the model layer count.");
                TestHarness.AssertEqual(0, vm.SelectedLiveLayer, "Default selected layer should be 0.");
                TestHarness.AssertEqual(2, vm.LiveHeadGateRows.Count, "Head gate rows should match the model head count.");
                TestHarness.AssertEqual("Head 0", vm.LiveHeadGateRows[0].HeadLabel, "Head rows should carry labels.");
                TestHarness.AssertEqual("1", vm.LiveHeadGateRows[0].GateText, "Head gates should start at identity.");
                TestHarness.AssertEqual(2, vm.LiveLayerTraceRows.Count, "Layer trace rows should include every layer.");
                TestHarness.AssertEqual(1.5, vm.LiveLayerTraceRows[0].ResidualAfterAttention, "Layer 0 attention residual trace.");
                TestHarness.AssertEqual(4.0, vm.LiveLayerTraceRows[1].ResidualAfterMlp, "Layer 1 MLP residual trace.");
                TestHarness.AssertEqual(2, vm.LiveHeadTraceRows.Count, "Head trace rows should match the model head count.");
                TestHarness.AssertEqual(1.0, vm.LiveHeadTraceRows[0].NormBefore, "Head 0 norm before gate.");
                TestHarness.AssertEqual(0.0, vm.LiveHeadTraceRows[0].NormAfter, "Head 0 norm after gate.");
                TestHarness.AssertEqual(0.5, vm.LiveHeadTraceRows[0].Entropy, "Head 0 attention entropy.");
                TestHarness.Assert(vm.LiveHeadTraceRows[0].TopAttended.Contains("?", StringComparison.Ordinal) &&
                                   vm.LiveHeadTraceRows[0].TopAttended.Contains("A", StringComparison.Ordinal),
                    "Head 0 attended tokens should map prompt and generated positions.");
                TestHarness.AssertEqual(2.0, vm.LiveHeadTraceRows[1].NormBefore, "Head 1 norm before gate.");
                TestHarness.AssertEqual(2.0, vm.LiveHeadTraceRows[1].NormAfter, "Head 1 norm after gate.");
                TestHarness.Assert(vm.LiveTraceStatus.Contains("attention weights captured at layer 0", StringComparison.Ordinal) &&
                                   vm.LiveTraceStatus.Contains("Head rows show layer 0", StringComparison.Ordinal),
                    "Trace status should disclose capture and displayed layer.");

                vm.SelectedLiveLayer = 1;
                TestHarness.AssertEqual(1, vm.SelectedLiveLayer, "Selected layer should update.");
                TestHarness.AssertEqual(3.0, vm.LiveHeadTraceRows[0].NormBefore, "Layer 1 head 0 norm before.");
                TestHarness.AssertEqual(4.0, vm.LiveHeadTraceRows[1].NormBefore, "Layer 1 head 1 norm before.");
                TestHarness.AssertEqual(string.Empty, vm.LiveHeadTraceRows[0].TopAttended, "Layer 1 has no captured attention yet.");
                TestHarness.Assert(vm.LiveTraceStatus.Contains("Head rows show layer 1", StringComparison.Ordinal),
                    "Trace status should follow the selected layer.");

                vm.SelectedLiveCandidate = vm.LiveCandidates[0];
                int selectedToken = vm.SelectedLiveCandidate.TokenId;
                vm.LiveAttentionScaleText = "0.5";
                vm.LiveMlpScaleText = "0.75";
                vm.LiveHeadGateRows[0].GateText = "0";
                vm.LiveHeadGateRows[1].GateText = "1.25";
                vm.SelectedLiveResidualSite = "Post-Mlp";
                vm.LiveResidualTokenText = "7";
                vm.LiveResidualStrengthText = "0.25";
                vm.LiveInterventionPersistent = false;
                vm.StageLiveInterventionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, interventionCalls, "Staging should call the service once.");
                TestHarness.AssertNotNull(lastIntervention, "Staged intervention should be forwarded.");
                TestHarness.AssertEqual(1, lastIntervention!.Layer, "Intervention layer should be selected layer.");
                TestHarness.AssertEqual(0.5, lastIntervention.AttentionScale, "Attention scale forwarded.");
                TestHarness.AssertEqual(0.75, lastIntervention.MlpScale, "MLP scale forwarded.");
                TestHarness.AssertEqual(2, lastIntervention.HeadGates!.Count, "Head gates forwarded.");
                TestHarness.AssertEqual(0.0, lastIntervention.HeadGates[0], "Head 0 gate forwarded.");
                TestHarness.AssertEqual(1.25, lastIntervention.HeadGates[1], "Head 1 gate forwarded.");
                TestHarness.AssertEqual("PostMlp", lastIntervention.ResidualSite, "Residual site normalized.");
                TestHarness.AssertEqual(7, lastIntervention.ResidualTokenId, "Residual token id forwarded.");
                TestHarness.AssertEqual(0.25, lastIntervention.ResidualStrength, "Residual strength forwarded.");
                TestHarness.Assert(lastPersistent == false, "One-step intervention should not be persistent.");
                TestHarness.Assert(vm.LiveInterventionStatus.Contains("staged for the next forward", StringComparison.Ordinal),
                    "Status should describe one-step staging.");
                TestHarness.Assert(vm.ClearLiveInterventionCommand.CanExecute(null), "Clear should enable for a staged intervention.");
                TestHarness.AssertEqual(selectedToken, vm.SelectedLiveCandidate!.TokenId,
                    "Staging an intervention should preserve the selected candidate.");

                vm.LiveHeadGateRows[0].GateText = "bad";
                vm.StageLiveInterventionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, interventionCalls, "Invalid gate text should not call the service.");
                TestHarness.Assert(vm.LiveInterventionStatus.Contains("Head 0 gate", StringComparison.Ordinal),
                    "Invalid gate text should be reported.");
                vm.LiveHeadGateRows[0].GateText = "0";
                vm.LiveAttentionScaleText = "-1";
                vm.StageLiveInterventionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, interventionCalls, "Negative scale should not call the service.");
                TestHarness.Assert(vm.LiveInterventionStatus.Contains("Attention scale", StringComparison.Ordinal),
                    "Negative scale should be reported.");
                vm.LiveAttentionScaleText = "0.5";
                vm.LiveResidualTokenText = "not-an-id";
                vm.StageLiveInterventionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, interventionCalls, "Invalid residual token should not call the service.");
                TestHarness.Assert(vm.LiveInterventionStatus.Contains("Residual token id", StringComparison.Ordinal),
                    "Invalid residual token should be reported.");
                vm.LiveResidualTokenText = "7";

                vm.LiveInterventionPersistent = true;
                vm.StageLiveInterventionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(2, interventionCalls, "Persistent staging should call the service.");
                TestHarness.Assert(lastPersistent == true, "Persistent flag should be forwarded.");
                TestHarness.Assert(vm.LiveInterventionStatus.Contains("persistently", StringComparison.Ordinal),
                    "Persistent status should be disclosed.");
                vm.ClearLiveInterventionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(3, interventionCalls, "Clear should call the service.");
                TestHarness.AssertNull(lastIntervention, "Clear should send a null intervention.");
                TestHarness.Assert(vm.LiveInterventionStatus.Contains("cleared", StringComparison.OrdinalIgnoreCase),
                    "Clear should report the cleared intervention.");
                TestHarness.Assert(!vm.ClearLiveInterventionCommand.CanExecute(null),
                    "Clear should disable when no intervention is pending.");
                vm.ResetLiveHeadGatesCommand.Execute(null);
                TestHarness.Assert(vm.LiveHeadGateRows.All(row => row.GateText == "1"),
                    "Reset head gates should restore identity values.");

                int? configuredLayer = null;
                engine.OnConfigureLiveReasoningTraceLayer = (layer, _) =>
                {
                    configuredLayer = layer;
                    return Task.FromResult(snapshot with { TraceCaptureLayer = layer });
                };
                LiveStepTraceDto layer1Trace = new(
                    trace.ResidualAfterAttention,
                    trace.ResidualAfterMlp,
                    trace.HeadNormsBeforeGates,
                    trace.HeadNormsAfterGates,
                    new LiveAttentionCaptureDto(1, new[]
                    {
                        new LiveHeadAttentionDto(0, 0.3, new[] { new LiveAttentionHitDto(1, 0.9) }),
                        new LiveHeadAttentionDto(1, 0.4, new[] { new LiveAttentionHitDto(2, 0.8) }),
                    }));
                LiveReasoningBranchDto steppedBranch = Branch(
                    0, true, false, null, "AHello", new[] { Piece(20, "A"), Piece(42, "Hello") });
                LiveReasoningSnapshotDto steppedSnapshot = Snapshot(
                    steppedBranch,
                    new[] { steppedBranch },
                    Distribution(new[] { Candidate(43, 0, "Hi", 0.4, 0.1) }),
                    Piece(11, "?"),
                    promptTokens: 2) with
                {
                    LayerCount = 2,
                    HeadCount = 2,
                    VocabSize = 50,
                    TraceCaptureLayer = 1,
                    PromptTokenPieces = new[] { Piece(10, "hi"), Piece(11, "?") },
                    LastTrace = layer1Trace,
                };
                engine.OnSampleLiveReasoningToken = _ =>
                    Task.FromResult(StepResult(steppedSnapshot, 42, "Hello", true, false, null));
                vm.StepLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.Assert(configuredLayer == 1, "Sampling should update the trace capture layer to the selected layer.");
                TestHarness.AssertEqual(1, vm.SelectedLiveLayer, "Selected layer should remain 1 after sampling.");
                TestHarness.AssertEqual(2, vm.LiveHeadTraceRows.Count, "Layer 1 head trace rows should remain visible.");
                TestHarness.AssertEqual(3.0, vm.LiveHeadTraceRows[0].NormBefore, "Layer 1 head 0 norm stays selected.");
                TestHarness.Assert(vm.LiveHeadTraceRows[0].TopAttended.Contains("?", StringComparison.Ordinal),
                    "Layer 1 attention capture should map prompt position 1.");
                TestHarness.Assert(vm.LiveHeadTraceRows[1].TopAttended.Contains("A", StringComparison.Ordinal),
                    "Layer 1 attention capture should map generated position 2.");
                TestHarness.Assert(vm.LiveTraceStatus.Contains("attention weights captured at layer 1", StringComparison.Ordinal),
                    "Trace status should report the new capture layer.");

                VisualizerNodeDto candidateNode = vm.VisibleNodes.Single(node => node.TargetKind == "LiveNextToken");
                vm.SelectNodeCommand.Execute(candidateNode);
                TestHarness.Assert(vm.Inspector.Summary.Contains("Next-token candidate rank 1", StringComparison.Ordinal) &&
                                   vm.Inspector.Summary.Contains("logit", StringComparison.Ordinal) &&
                                   vm.Inspector.Summary.Contains("raw p", StringComparison.Ordinal) &&
                                   vm.Inspector.Summary.Contains("sampling p", StringComparison.Ordinal),
                    "Inspector summary should expose live candidate rank, logit, raw probability, and sampling probability.");
                VisualizerNodeDto currentTokenNode = vm.VisibleNodes.Single(node => node.TargetKind == "LiveCurrentToken");
                vm.SelectNodeCommand.Execute(currentTokenNode);
                TestHarness.Assert(vm.Inspector.Summary.Contains("current token", StringComparison.Ordinal) &&
                                   vm.Inspector.Summary.Contains("branch 0", StringComparison.Ordinal),
                    "Inspector summary should expose live current-token metadata.");
            }
            finally
            {
                vm.Dispose();
            }
        }

        private static void LivePreviewAndBranchTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Branch Model",
            };
            LiveReasoningBranchDto root = Branch(0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto initialSnapshot = Snapshot(
                root,
                new[] { root },
                Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(initialSnapshot);

            LiveReasoningBranchDto previewBranch = Branch(
                1, true, false, null, "Hello", new[] { Piece(42, "Hello") }, parent: 0);
            LiveReasoningBranchDto parentBranch = Branch(0, false, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto previewSnapshot = Snapshot(
                previewBranch,
                new[] { parentBranch, previewBranch },
                Distribution(new[] { Candidate(43, 0, "!", 0.5, 0.1) }),
                Piece(9, "?"));
            LiveReasoningSnapshotDto forkSnapshot = Snapshot(
                previewBranch,
                new[] { parentBranch, previewBranch },
                Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                Piece(9, "?"));
            engine.OnForkLiveReasoningBranch = (activate, _) =>
            {
                TestHarness.Assert(activate, "Preview fork should activate the new branch.");
                return Task.FromResult(forkSnapshot);
            };
            engine.OnCommitLiveReasoningToken = (tokenId, _) =>
            {
                TestHarness.AssertEqual(42, tokenId, "Preview should commit the selected token id.");
                return Task.FromResult(StepResult(previewSnapshot, 42, "Hello", false, false, null));
            };

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, vm.LiveBranches.Count, "Root session should have one branch.");
                TestHarness.Assert(vm.SelectedLiveBranch is { Id: 0, IsActive: true }, "Root branch should be selected.");
                vm.SelectedLiveCandidate = vm.LiveCandidates[0];
                TestHarness.Assert(vm.PreviewSelectedCandidateCommand.CanExecute(null), "Preview should enable for a selected candidate.");
                vm.PreviewSelectedCandidateCommand.ExecuteOrThrow();
                TestHarness.Assert(vm.HasPreviewBranch, "Preview should mark an unadopted preview branch.");
                TestHarness.AssertEqual(1, vm.PreviewBranchId, "Preview branch id should be tracked.");
                TestHarness.AssertEqual(0, vm.PreviewParentBranchId, "Preview parent branch id should be tracked.");
                TestHarness.Assert(vm.LivePreviewSummary.Contains("Preview branch 1", StringComparison.Ordinal) &&
                                   vm.LivePreviewSummary.Contains("parent branch 0", StringComparison.Ordinal),
                    "Preview summary should name preview and parent branches.");
                TestHarness.AssertEqual(2, vm.LiveBranches.Count, "Preview branch should appear in the branch list.");
                TestHarness.Assert(vm.SelectedLiveBranch is { Id: 1, IsActive: true }, "Preview branch should be selected.");
                TestHarness.Assert(vm.AdoptPreviewBranchCommand.CanExecute(null), "Adopt should enable for a preview branch.");
                TestHarness.Assert(vm.DiscardPreviewBranchCommand.CanExecute(null), "Discard preview should enable for a preview branch.");
                TestHarness.Assert(!vm.PreviewSelectedCandidateCommand.CanExecute(null), "Nested preview should be disabled.");
                TestHarness.Assert(!vm.ForkActiveBranchCommand.CanExecute(null), "Generic fork should be disabled during an unadopted preview.");
                TestHarness.AssertEqual("Hello", vm.LiveContinuationText, "Preview branch should commit the candidate text.");
                TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveCurrentToken" &&
                    node.Summary.StartsWith("Preview branch 1 |", StringComparison.Ordinal)),
                    "Active preview current token should identify its preview branch.");
                TestHarness.AssertEqual(1, vm.VisibleNodes.Count(node => node.TargetKind == "LiveBranchPromptToken"),
                    "Inactive parent branch with no tokens should render a lane prompt anchor.");
                TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveBranchPromptToken" &&
                    node.Summary.Contains("Inactive branch 0", StringComparison.Ordinal)),
                    "Inactive branch lane should identify its branch.");

                vm.AdoptPreviewBranchCommand.Execute(null);
                TestHarness.Assert(!vm.HasPreviewBranch, "Adopt should clear preview tracking.");
                TestHarness.AssertNull(vm.PreviewBranchId, "Adopt should clear the preview branch id.");
                TestHarness.Assert(vm.LivePreviewSummary.Contains("No unadopted preview branch", StringComparison.Ordinal),
                    "Adopt should reset the preview summary.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Adopted preview branch 1", StringComparison.Ordinal),
                    "Adopt should report the adopted branch.");
                TestHarness.Assert(vm.VisibleNodes.Any(node => node.TargetKind == "LiveCurrentToken" &&
                    node.Summary.StartsWith("Active branch 1 |", StringComparison.Ordinal)),
                    "Adopted branch current token should use active styling text.");

                vm.SelectedLiveBranch = vm.LiveBranches.Single(branch => branch.Id == 0);
                TestHarness.Assert(vm.ActivateSelectedLiveBranchCommand.CanExecute(null), "Activate should enable for an inactive branch.");
                TestHarness.Assert(vm.DiscardSelectedLiveBranchCommand.CanExecute(null), "Discard should enable for an inactive branch.");
                LiveReasoningSnapshotDto activatedSnapshot = Snapshot(
                    root,
                    new[]
                    {
                        root,
                        Branch(1, false, false, null, "Hello", new[] { Piece(42, "Hello") }, parent: 0),
                    },
                    Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                    Piece(9, "?"));
                engine.OnActivateLiveReasoningBranch = (branchId, _) =>
                {
                    TestHarness.AssertEqual(0, branchId, "Activate should pass the selected branch id.");
                    return Task.FromResult(activatedSnapshot);
                };
                vm.ActivateSelectedLiveBranchCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(0, engine.LastLiveActivatedBranchId, "Activate should call the service with branch 0.");
                TestHarness.Assert(vm.SelectedLiveBranch is { Id: 0, IsActive: true }, "Activated root branch should be selected.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Activated live branch 0", StringComparison.Ordinal),
                    "Activation status should mention branch 0.");

                vm.SelectedLiveBranch = vm.LiveBranches.Single(branch => branch.Id == 1);
                TestHarness.Assert(vm.DiscardSelectedLiveBranchCommand.CanExecute(null), "Discard should enable for branch 1.");
                LiveReasoningSnapshotDto singleBranchSnapshot = Snapshot(
                    root,
                    new[] { root },
                    Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                    Piece(9, "?"));
                engine.OnDiscardLiveReasoningBranch = (branchId, _) =>
                {
                    TestHarness.AssertEqual(1, branchId, "Discard should pass the selected branch id.");
                    return Task.FromResult(singleBranchSnapshot);
                };
                vm.DiscardSelectedLiveBranchCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, engine.LastLiveDiscardedBranchId, "Discard should call the service with branch 1.");
                TestHarness.AssertEqual(1, vm.LiveBranches.Count, "Discarded branch should leave the branch list.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Discarded live branch 1", StringComparison.Ordinal),
                    "Discard status should mention branch 1.");

                LiveReasoningBranchDto forkedBranch = Branch(
                    2, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>(), parent: 0);
                LiveReasoningSnapshotDto forkedSnapshot = Snapshot(
                    forkedBranch,
                    new[] { root with { IsActive = false }, forkedBranch },
                    Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                    Piece(9, "?"));
                engine.OnForkLiveReasoningBranch = (activate, _) =>
                {
                    TestHarness.Assert(activate, "Generic fork should activate the new branch.");
                    return Task.FromResult(forkedSnapshot);
                };
                TestHarness.Assert(vm.ForkActiveBranchCommand.CanExecute(null), "Fork should enable for an open branch.");
                vm.ForkActiveBranchCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(2, vm.LiveBranches.Count, "Fork should add a branch.");
                TestHarness.Assert(vm.SelectedLiveBranch is { Id: 2, IsActive: true }, "Forked branch should become active.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Forked branch 0 into new active branch 2", StringComparison.Ordinal),
                    "Fork status should name parent and child branches.");
            }
            finally
            {
                vm.Dispose();
            }

            var discardEngine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Discard Model",
            };
            LiveReasoningBranchDto discardRoot = Branch(0, true, false, null, "A", new[] { Piece(20, "A") });
            LiveReasoningSnapshotDto discardInitial = Snapshot(
                discardRoot,
                new[] { discardRoot },
                Distribution(new[] { Candidate(30, 0, "B", 0.5, 0.1) }),
                Piece(9, "?"));
            discardEngine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(discardInitial);
            LiveReasoningBranchDto discardPreviewParent = Branch(0, false, false, null, "A", new[] { Piece(20, "A") });
            LiveReasoningBranchDto discardPreviewBranch = Branch(
                1, true, false, null, "AB", new[] { Piece(20, "A"), Piece(30, "B") }, parent: 0, fork: 1);
            LiveReasoningSnapshotDto discardForkSnapshot = Snapshot(
                discardPreviewBranch,
                new[] { discardPreviewParent, discardPreviewBranch },
                Distribution(new[] { Candidate(30, 0, "B", 0.5, 0.1) }),
                Piece(9, "?"));
            LiveReasoningSnapshotDto discardPreviewSnapshot = Snapshot(
                discardPreviewBranch,
                new[] { discardPreviewParent, discardPreviewBranch },
                Distribution(new[] { Candidate(31, 0, "C", 0.5, 0.1) }),
                Piece(9, "?"));
            discardEngine.OnForkLiveReasoningBranch = (_, _) => Task.FromResult(discardForkSnapshot);
            discardEngine.OnCommitLiveReasoningToken = (tokenId, _) =>
                Task.FromResult(StepResult(discardPreviewSnapshot, tokenId, "B", false, false, null));
            discardEngine.OnActivateLiveReasoningBranch = (branchId, _) =>
            {
                TestHarness.AssertEqual(0, branchId, "Discard preview should reactivate parent branch 0.");
                return Task.FromResult(discardInitial with
                {
                    Branches = new[]
                    {
                        discardRoot,
                        Branch(1, false, false, null, "AB", new[] { Piece(20, "A"), Piece(30, "B") }, parent: 0, fork: 1),
                    },
                });
            };
            discardEngine.OnDiscardLiveReasoningBranch = (branchId, _) =>
            {
                TestHarness.AssertEqual(1, branchId, "Discard preview should discard branch 1.");
                return Task.FromResult(discardInitial);
            };
            var discardVm = new VisualizerViewModel(discardEngine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                discardVm.StartLiveReasoningCommand.ExecuteOrThrow();
                discardVm.SelectedLiveCandidate = discardVm.LiveCandidates[0];
                discardVm.PreviewSelectedCandidateCommand.ExecuteOrThrow();
                TestHarness.Assert(discardVm.HasPreviewBranch, "Discard flow should start with a preview branch.");
                TestHarness.AssertEqual(4, discardVm.VisibleNodes.Count,
                    "Preview should render 2 active tokens + 1 candidate + 1 inactive parent lane token.");
                TestHarness.AssertEqual(2, discardVm.VisibleLinks.Count,
                    "Preview should render 1 active history link + 1 candidate link; single parent token has no lane link.");
                TestHarness.Assert(discardVm.VisibleNodes.Any(node => node.TargetKind == "LiveBranchToken" &&
                    node.Summary.Contains("Inactive branch 0", StringComparison.Ordinal)),
                    "Inactive parent branch history should render as a lane.");
                discardVm.DiscardPreviewBranchCommand.ExecuteOrThrow();
                TestHarness.Assert(!discardVm.HasPreviewBranch, "Discard preview should clear preview tracking.");
                TestHarness.AssertEqual(0, discardEngine.LastLiveActivatedBranchId, "Parent branch activation should be requested.");
                TestHarness.AssertEqual(1, discardEngine.LastLiveDiscardedBranchId, "Preview branch discard should be requested.");
                TestHarness.Assert(vmBranchActive(discardVm, 0), "Root branch should be active after discarding preview.");
                TestHarness.AssertEqual("A", discardVm.LiveContinuationText, "Discarding preview should restore parent continuation.");
                TestHarness.Assert(discardVm.LiveReasoningStatus.Contains("Discarded preview branch 1", StringComparison.Ordinal),
                    "Discard preview status should name the preview branch.");
            }
            finally
            {
                discardVm.Dispose();
            }
        }

        private static bool vmBranchActive(VisualizerViewModel vm, int branchId) =>
            vm.LiveBranches.Any(branch => branch.Id == branchId && branch.IsActive);

        private static void LiveTokenControlsTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Control Model",
            };
            LiveReasoningBranchDto branch = Branch(0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveTokenCandidateDto[] candidates =
            {
                Candidate(42, 0, "Hello", 0.6, 0.2),
                Candidate(43, 1, "Hi", 0.4, 0.1),
            };
            LiveReasoningSnapshotDto snapshot = Snapshot(
                branch,
                new[] { branch },
                Distribution(candidates, tail: 0.0),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);
            int configureCalls = 0;
            engine.OnConfigureLiveReasoningTokenControls = (controls, persistent, _) =>
            {
                configureCalls++;
                bool hasControls = controls is not null &&
                    ((controls.LogitBiases is not null && controls.LogitBiases.Count > 0) ||
                     (controls.SuppressedTokenIds is not null && controls.SuppressedTokenIds.Count > 0));
                return Task.FromResult(snapshot with
                {
                    HasTokenControls = hasControls,
                    IsTokenControlsPersistent = hasControls && persistent,
                });
            };
            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                vm.SelectedLiveCandidate = vm.LiveCandidates[0];
                vm.LiveTokenBiasDeltaText = "0.5";
                TestHarness.Assert(vm.BiasSelectedCandidateUpCommand.CanExecute(null), "Bias should enable for a selected candidate.");
                TestHarness.Assert(vm.SuppressSelectedCandidateCommand.CanExecute(null), "Suppress should enable for a selected candidate.");
                vm.BiasSelectedCandidateUpCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, configureCalls, "Bias should call the token-control service.");
                TestHarness.Assert(engine.LastLiveTokenControls is not null &&
                                   engine.LastLiveTokenControls.LogitBiases is not null &&
                                   Math.Abs(engine.LastLiveTokenControls.LogitBiases[42] - 0.5) < 1e-12,
                    "Positive bias should send a +0.5 delta.");
                TestHarness.Assert(engine.LastLiveTokenControlsPersistent == false, "Default token controls are one-step.");
                TestHarness.Assert(vm.LiveTokenControlsStatus.Contains("Bias +", StringComparison.Ordinal) &&
                                   vm.LiveTokenControlsStatus.Contains("apply to the next committed token", StringComparison.Ordinal),
                    "Bias status should describe the one-step control.");
                TestHarness.AssertEqual(42, vm.SelectedLiveCandidate!.TokenId,
                    "Candidate selection should be preserved after applying a control.");
                TestHarness.Assert(vm.ClearLiveTokenControlsCommand.CanExecute(null), "Clear controls should enable.");
                vm.LiveTokenBiasDeltaText = "0.25";
                vm.BiasSelectedCandidateDownCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(2, configureCalls, "Second bias should call the service.");
                TestHarness.Assert(engine.LastLiveTokenControls!.LogitBiases is not null &&
                                   Math.Abs(engine.LastLiveTokenControls.LogitBiases[42] - 0.25) < 1e-12,
                    "Bias deltas should accumulate on the same token.");
                vm.SuppressSelectedCandidateCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(3, configureCalls, "Suppress should call the service.");
                TestHarness.Assert(engine.LastLiveTokenControls is not null &&
                                   engine.LastLiveTokenControls.LogitBiases is null &&
                                   engine.LastLiveTokenControls.SuppressedTokenIds is not null &&
                                   engine.LastLiveTokenControls.SuppressedTokenIds.Contains(42),
                    "Suppression should replace the suppressed token's bias and send the suppressed id.");
                TestHarness.Assert(vm.LiveTokenControlsStatus.Contains("Suppressed token 42", StringComparison.Ordinal) &&
                                   vm.LiveTokenControlsStatus.Contains("1 suppressed", StringComparison.Ordinal),
                    "Suppression status should report the suppressed token.");

                vm.LiveTokenControlsPersistent = true;
                vm.SelectedLiveCandidate = vm.LiveCandidates[1];
                vm.LiveTokenBiasDeltaText = "1";
                vm.BiasSelectedCandidateUpCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(4, configureCalls, "Persistent bias should call the service.");
                TestHarness.Assert(engine.LastLiveTokenControlsPersistent == true, "Persistent token controls flag forwarded.");
                TestHarness.Assert(engine.LastLiveTokenControls!.LogitBiases is not null &&
                                   Math.Abs(engine.LastLiveTokenControls.LogitBiases[43] - 1.0) < 1e-12,
                    "Persistent bias should target selected token 43.");
                TestHarness.Assert(engine.LastLiveTokenControls.SuppressedTokenIds is not null &&
                                   engine.LastLiveTokenControls.SuppressedTokenIds.Contains(42),
                    "Persistent controls should retain prior suppressions.");
                TestHarness.Assert(vm.LiveTokenControlsStatus.Contains("persistent until cleared", StringComparison.Ordinal),
                    "Persistent status should be disclosed.");

                engine.OnConfigureLiveReasoningTokenControls = (_, _, _) =>
                    throw new InvalidOperationException("control failure");
                vm.SuppressSelectedCandidateCommand.ExecuteOrThrow();
                TestHarness.Assert(vm.LiveTokenControlsStatus.Contains("control failure", StringComparison.Ordinal),
                    "Control failure should surface the service error.");
                TestHarness.Assert(vm.ClearLiveTokenControlsCommand.CanExecute(null),
                    "Failed control update should preserve prior controls.");

                engine.OnConfigureLiveReasoningTokenControls = (controls, persistent, _) =>
                {
                    configureCalls++;
                    bool hasControls = controls is not null &&
                        ((controls.LogitBiases is not null && controls.LogitBiases.Count > 0) ||
                         (controls.SuppressedTokenIds is not null && controls.SuppressedTokenIds.Count > 0));
                    return Task.FromResult(snapshot with
                    {
                        HasTokenControls = hasControls,
                        IsTokenControlsPersistent = hasControls && persistent,
                    });
                };
                vm.LiveTokenBiasDeltaText = "0.5";
                vm.BiasSelectedCandidateUpCommand.ExecuteOrThrow();
                TestHarness.Assert(engine.LastLiveTokenControls!.LogitBiases is not null &&
                                   Math.Abs(engine.LastLiveTokenControls.LogitBiases[43] - 1.5) < 1e-12,
                    "Failed suppression should be rolled back before the next bias.");
                TestHarness.Assert(engine.LastLiveTokenControls.SuppressedTokenIds is not null &&
                                   engine.LastLiveTokenControls.SuppressedTokenIds.Count == 1 &&
                                   engine.LastLiveTokenControls.SuppressedTokenIds.Contains(42),
                    "Rollback should retain only the earlier suppressed token.");

                vm.ClearLiveTokenControlsCommand.ExecuteOrThrow();
                TestHarness.AssertNull(engine.LastLiveTokenControls, "Clear controls should send null.");
                TestHarness.Assert(engine.LastLiveTokenControlsPersistent == false, "Clear controls should not be persistent.");
                TestHarness.Assert(vm.LiveTokenControlsStatus.Contains("cleared", StringComparison.OrdinalIgnoreCase),
                    "Clear controls should report the cleared state.");
                TestHarness.Assert(!vm.ClearLiveTokenControlsCommand.CanExecute(null),
                    "Clear controls should disable after clearing.");

                vm.LiveTokenBiasDeltaText = "bad";
                vm.BiasSelectedCandidateUpCommand.ExecuteOrThrow();
                TestHarness.Assert(vm.LiveTokenControlsStatus.Contains("Bias delta", StringComparison.Ordinal),
                    "Invalid bias delta should be rejected before calling the service.");
            }
            finally
            {
                vm.Dispose();
            }

            var consumedEngine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Consumed Model",
            };
            LiveReasoningSnapshotDto consumedSnapshot = Snapshot(
                branch,
                new[] { branch },
                Distribution(candidates),
                Piece(9, "?"));
            consumedEngine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(consumedSnapshot);
            consumedEngine.OnConfigureLiveReasoningTokenControls = (controls, _, _) =>
                Task.FromResult(consumedSnapshot with { HasTokenControls = controls is not null, IsTokenControlsPersistent = false });
            consumedEngine.OnSampleLiveReasoningToken = _ =>
            {
                LiveReasoningBranchDto stepped = Branch(0, true, false, null, "Hello", new[] { Piece(42, "Hello") });
                LiveReasoningSnapshotDto steppedSnapshot = Snapshot(
                    stepped,
                    new[] { stepped },
                    Distribution(new[] { Candidate(43, 0, "Hi", 0.4, 0.1) }),
                    Piece(9, "?"));
                return Task.FromResult(StepResult(steppedSnapshot, 42, "Hello", true, false, null));
            };
            var consumedVm = new VisualizerViewModel(consumedEngine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                consumedVm.StartLiveReasoningCommand.ExecuteOrThrow();
                consumedVm.SelectedLiveCandidate = consumedVm.LiveCandidates[0];
                consumedVm.BiasSelectedCandidateUpCommand.ExecuteOrThrow();
                TestHarness.Assert(consumedVm.ClearLiveTokenControlsCommand.CanExecute(null), "Control staged before step.");
                consumedVm.StepLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.Assert(consumedVm.LiveTokenControlsStatus.Contains("applied and cleared after the last commit", StringComparison.Ordinal),
                    "One-step controls should report consumption after the committed step.");
                TestHarness.Assert(!consumedVm.ClearLiveTokenControlsCommand.CanExecute(null),
                    "Consumed controls should leave Clear disabled.");
            }
            finally
            {
                consumedVm.Dispose();
            }
        }

        private static void LiveSamplingReconfigurationTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Test Model (2L, Vocab 100)",
            };
            LiveReasoningBranchDto branch = Branch(0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto initial = Snapshot(
                branch,
                new[] { branch },
                Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                Piece(9, "?"),
                temperature: 0.7,
                topP: 0.8,
                topK: 4,
                seed: 123);
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(initial);
            int calls = 0;
            engine.OnConfigureLiveReasoningSampling = (temperature, topP, topK, _) =>
            {
                calls++;
                return Task.FromResult(initial with { Temperature = temperature, TopP = topP, TopK = topK });
            };

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.Assert(vm.ApplyLiveSamplingCommand.CanExecute(null),
                    "Apply sampling should be enabled during an active session.");

                vm.SelectedLiveCandidate = vm.LiveCandidates[0];
                int selectedToken = vm.SelectedLiveCandidate.TokenId;
                vm.LiveTemperatureText = "0.25";
                vm.LiveTopPText = "0.5";
                vm.LiveTopKText = "2";
                vm.LiveSeedText = "999";
                vm.ApplyLiveSamplingCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, calls, "Apply sampling should call the service once.");
                TestHarness.AssertNotNull(engine.LastLiveSampling, "Sampling values should be forwarded.");
                TestHarness.AssertEqual(0.25, engine.LastLiveSampling!.Value.Temperature, "Temperature should be forwarded.");
                TestHarness.AssertEqual(0.5, engine.LastLiveSampling.Value.TopP, "Top-P should be forwarded.");
                TestHarness.AssertEqual(2, engine.LastLiveSampling.Value.TopK, "Top-K should be forwarded.");
                TestHarness.AssertEqual(0.25, vm.LiveSnapshot!.Temperature, "Snapshot temperature should be updated.");
                TestHarness.AssertEqual(0.5, vm.LiveSnapshot.TopP, "Snapshot top-P should be updated.");
                TestHarness.AssertEqual(2, vm.LiveSnapshot.TopK, "Snapshot top-K should be updated.");
                TestHarness.AssertEqual((ulong)123, vm.LiveSnapshot.Seed, "The session seed must not change.");
                TestHarness.AssertEqual(selectedToken, vm.SelectedLiveCandidate!.TokenId,
                    "Applying sampling should preserve the selected candidate.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Sampling updated", StringComparison.Ordinal),
                    "Status should confirm the sampling update.");

                vm.LiveTopPText = "2.0";
                vm.ApplyLiveSamplingCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, calls, "Invalid top-P should not call the service.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Top-P", StringComparison.Ordinal),
                    "Invalid top-P should be reported.");
            }
            finally
            {
                vm.Dispose();
            }
        }

        private static void LiveCandidateSearchTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Test Model (2L, Vocab 100)",
            };
            LiveReasoningBranchDto branch = Branch(0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto snapshot = Snapshot(
                branch,
                new[] { branch },
                Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2), Candidate(43, 1, "Hi", 0.3, 0.1) }),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);
            int searchCalls = 0;
            engine.OnSearchLiveReasoningCandidates = (query, limit, _) =>
            {
                searchCalls++;
                return Task.FromResult<IReadOnlyList<LiveTokenCandidateDto>>(
                    query.Contains("hidden", StringComparison.OrdinalIgnoreCase)
                        ? new[] { Candidate(7, 41, "hidden", 0.01, 0.001, included: false) }
                        : Array.Empty<LiveTokenCandidateDto>());
            };

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.Assert(!vm.SearchLiveCandidatesCommand.CanExecute(null),
                    "Search should require non-empty search text.");
                vm.LiveCandidateSearchText = "  hidden  ";
                TestHarness.Assert(vm.SearchLiveCandidatesCommand.CanExecute(null),
                    "Search should be enabled with text during an active session.");
                vm.SearchLiveCandidatesCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, searchCalls, "Search should call the service once.");
                TestHarness.AssertEqual("hidden", engine.LastLiveSearch!.Value.Query, "The query should be trimmed.");
                TestHarness.AssertEqual(32, engine.LastLiveSearch.Value.Limit, "The default search limit should be 32.");
                TestHarness.AssertEqual(1, vm.LiveCandidates.Count,
                    "Search results should replace the candidate list, including tokens outside top-K.");
                TestHarness.AssertEqual(7, vm.LiveCandidates[0].TokenId, "The searched token should be shown.");
                TestHarness.AssertEqual(7, vm.SelectedLiveCandidate!.TokenId, "The first match should be selected.");
                TestHarness.Assert(vm.LiveCandidateSearchStatus.Contains("full-vocabulary", StringComparison.Ordinal),
                    "Status should disclose that the list is a full-vocabulary search.");
                TestHarness.Assert(!vm.LiveCandidates[0].IncludedInSampling,
                    "A token outside the top-p cutoff keeps its sampling flag in search results.");

                vm.ClearLiveCandidateSearchCommand.Execute(null);
                TestHarness.AssertEqual(2, vm.LiveCandidates.Count, "Clear should restore the top-K candidate list.");
                TestHarness.AssertEqual(42, vm.LiveCandidates[0].TokenId, "Restored candidates keep rank order.");
                TestHarness.Assert(vm.LiveCandidateSearchStatus.Contains("top-K", StringComparison.Ordinal),
                    "Clear should restore the top-K status.");

                vm.LiveCandidateSearchText = "nothing-matches";
                vm.SearchLiveCandidatesCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(2, searchCalls, "A no-match search should still call the service.");
                TestHarness.AssertEqual(0, vm.LiveCandidates.Count, "A no-match search should show no candidates.");
                TestHarness.Assert(vm.LiveCandidateSearchStatus.Contains("No vocabulary token matches", StringComparison.Ordinal),
                    "A no-match search should be reported.");
            }
            finally
            {
                vm.Dispose();
            }
        }

        private static void LiveSessionExportReplayTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Test Model (2L, Vocab 100)",
            };
            LiveReasoningBranchDto root = Branch(0, true, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningSnapshotDto snapshot = Snapshot(
                root,
                new[] { root },
                Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);
            LiveReasoningBranchDto child = Branch(
                1, false, false, null, "Hello", new[] { Piece(42, "Hello") }, parent: 0, fork: 0);
            LiveReasoningSessionExportDto export = new(
                1,
                "Live Test Model (2L, Vocab 100)",
                "What is 6 * 7?",
                new LiveReasoningOptionsDto(0.7, 0.8, 4, 77),
                77,
                0,
                new[] { root, child },
                new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc))
            {
                LayerCount = 2,
                HeadCount = 2,
                VocabSize = 100,
            };
            engine.OnExportLiveReasoningSession = _ => Task.FromResult(export);

            string path = Path.Combine(Path.GetTempPath(), $"open-lrd-live-{Guid.NewGuid():N}.json");
            var dialog = new MockDialogService { SaveFileDialogResult = path, OpenFileDialogResult = path };
            var vm = new VisualizerViewModel(engine, dialog, new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.Assert(vm.ExportLiveSessionCommand.CanExecute(null),
                    "Save should be enabled during a live session.");
                TestHarness.Assert(!vm.ReplayLiveSessionCommand.CanExecute(null),
                    "Replay should be disabled while a live session is active.");
                vm.ExportLiveSessionCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(1, engine.ExportCalls, "Save should export the session once.");
                TestHarness.Assert(File.Exists(path), "Save should write the session file.");
                string json = File.ReadAllText(path);
                TestHarness.Assert(json.Contains("What is 6 * 7?", StringComparison.Ordinal),
                    "The saved file should carry the prompt.");

                vm.CloseLiveReasoningSessionCommand.Execute(null);
                TestHarness.Assert(vm.ReplayLiveSessionCommand.CanExecute(null),
                    "Replay should be enabled once the live session is closed.");
                vm.ReplayLiveSessionCommand.ExecuteOrThrow();
                TestHarness.Assert(vm.IsLiveReplayActive, "A loaded session should be marked as replay.");
                TestHarness.Assert(!vm.HasLiveReasoningSession, "Replay must not pretend to be a live engine session.");
                TestHarness.AssertEqual(2, vm.LiveBranches.Count, "Every saved branch should be listed.");
                TestHarness.AssertEqual(string.Empty, vm.LiveContinuationText, "The active branch text should be shown.");
                vm.SelectedLiveBranch = vm.LiveBranches.Single(branch => branch.Id == 1);
                TestHarness.AssertEqual("Hello", vm.LiveContinuationText, "Selecting a branch should show its text.");
                TestHarness.Assert(vm.LiveReasoningStatus.Contains("Replaying", StringComparison.Ordinal),
                    "Status should say the session is a replay.");

                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.Assert(!vm.IsLiveReplayActive, "Starting a new session should leave replay mode.");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                vm.Dispose();
            }
        }

        private static void LiveBranchTreeAndDiffTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                IsModelLoaded = true,
                LoadedModelSummary = "Live Test Model (2L, Vocab 100)",
            };
            LiveReasoningBranchDto root = Branch(0, false, false, null, string.Empty, Array.Empty<LiveTokenPieceDto>());
            LiveReasoningBranchDto active = Branch(
                1, true, false, null, "Hello world", new[] { Piece(10, "Hello"), Piece(12, " world") }, parent: 0, fork: 0);
            LiveReasoningBranchDto fork = Branch(
                2, false, false, null, "Hello world!", new[] { Piece(10, "Hello"), Piece(12, " world"), Piece(11, "!") },
                parent: 1, fork: 2);
            LiveReasoningBranchDto[] branches = { root, active, fork };
            LiveReasoningSnapshotDto snapshot = Snapshot(
                active,
                branches,
                Distribution(new[] { Candidate(42, 0, "Hello", 0.6, 0.2) }),
                Piece(9, "?"));
            engine.OnCreateLiveReasoningSession = (_, _, _) => Task.FromResult(snapshot);

            var vm = new VisualizerViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            try
            {
                vm.StartLiveReasoningCommand.ExecuteOrThrow();
                TestHarness.AssertEqual(3, vm.LiveBranches.Count, "Every branch should be listed.");
                TestHarness.Assert(vm.LiveBranches[0].DisplayName.StartsWith("Branch 0", StringComparison.Ordinal),
                    "The root branch is not indented.");
                TestHarness.Assert(vm.LiveBranches[1].DisplayName.StartsWith("  \u2514 Branch 1", StringComparison.Ordinal),
                    "A child branch is indented one level.");
                TestHarness.Assert(vm.LiveBranches[2].DisplayName.StartsWith("    \u2514 Branch 2", StringComparison.Ordinal),
                    "A grandchild branch is indented two levels.");

                vm.SelectedLiveBranch = vm.LiveBranches.Single(branch => branch.Id == 2);
                TestHarness.Assert(vm.DiffSelectedLiveBranchCommand.CanExecute(null), "Diff should be enabled for a branch.");
                vm.DiffSelectedLiveBranchCommand.Execute(null);
                TestHarness.Assert(vm.LiveBranchDiffStatus.Contains("2 shared token(s)", StringComparison.Ordinal),
                    $"The shared token prefix should be reported: {vm.LiveBranchDiffStatus}");
                TestHarness.Assert(vm.LiveBranchDiffStatus.Contains("1 only in 2", StringComparison.Ordinal),
                    "Tokens unique to the selected branch should be reported.");
                TestHarness.Assert(vm.LiveBranchDiffStatus.Contains("0 only in 1", StringComparison.Ordinal),
                    "Tokens unique to the active branch should be reported.");
                TestHarness.Assert(vm.LiveBranchDiffStatus.Contains("text agrees for 11 char(s)", StringComparison.Ordinal),
                    "The shared text prefix length should be reported.");

                vm.SelectedLiveBranch = vm.LiveBranches.Single(branch => branch.Id == 1);
                vm.DiffSelectedLiveBranchCommand.Execute(null);
                TestHarness.Assert(vm.LiveBranchDiffStatus.Contains("is the active branch", StringComparison.Ordinal),
                    "Diffing the active branch should say so.");
            }
            finally
            {
                vm.Dispose();
            }
        }
    }
}
