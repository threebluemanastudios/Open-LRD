using System;
using System.IO;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Tests.Mocks;
using OPEN_LRD.Desktop.ViewModels;
using OPEN_LRD.Desktop.ViewModels.Tools;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;

namespace OPEN_LRD.Desktop.Tests
{
    public static class ToolsViewModelTests
    {
        public static void RunAll()
        {
            TestHarness.Run("TopicSelection validates Base, GUID, SourceBox, GroupBox, and NodeLabel modes", TopicSelectionTest);
            TestHarness.Run("FileImport auto-detects formats, overrides, and validates parameters", FileImportValidationTest);
            TestHarness.Run("FileImport executes successfully and logs report", FileImportExecutionTest);
            TestHarness.Run("FileImport supports cooperative mid-run cancellation", FileImportCancellationTest);
            TestHarness.Run("DirectIngestion validates empty and over-length text and clears cleanly", DirectIngestionValidationTest);
            TestHarness.Run("DirectIngestion executes dry run and real staging", DirectIngestionExecutionTest);
            TestHarness.Run("CheckpointViewModel handles export, import/merge, paged mode, and diagnostics", CheckpointTest);
            TestHarness.Run("CheckpointViewModel blocks over-budget materialize and reports cancellation", CheckpointMaterializeBudgetAndCancellationTest);
            TestHarness.Run("StagingReview filters staged items and exposes all POS values and token suggestions", StagingReviewBrowserTest);
            TestHarness.Run("StagingReview calculates metrics and creates trusted SenseBox and UsageBox catalogs", StagingReviewCatalogTest);
            TestHarness.Run("StagingReview applies staged edits and promotes into the resolved trusted group", StagingReviewEditAndPromotionTest);
            TestHarness.Run("StatusLog appends and clears messages", StatusLogTest);
            TestHarness.Run("ToolsViewModel imports loaded .a12 vocabulary into mutable graph", VocabularyImportTest);
            TestHarness.Run("ToolsViewModel cross-links GCIDE words into the loaded vocabulary", GcideCrossLinkTest);
            TestHarness.Run("ToolsViewModel phase weights stay monotonic and finish at 100%", PhaseWeightMappingTest);
        }

        private static void PhaseWeightMappingTest()
        {
            TestHarness.AssertEqual(5.0, ProgressPhaseMapping.A12VocabImportPercent(A12VocabImportPhase.Provenance, 1, 1),
                "Provenance should complete at 5%.");
            TestHarness.AssertEqual(7.5, ProgressPhaseMapping.A12VocabImportPercent(A12VocabImportPhase.Symbols, 1, 2),
                "Symbols should map into 5-10%.");
            TestHarness.AssertEqual(32.5, ProgressPhaseMapping.A12VocabImportPercent(A12VocabImportPhase.Tokens, 1, 2),
                "Tokens should map into 10-55%.");
            TestHarness.AssertEqual(100.0, ProgressPhaseMapping.A12VocabImportPercent(A12VocabImportPhase.Merges, 1, 1),
                "Merges should finish at 100%.");
            TestHarness.AssertEqual(40.0, ProgressPhaseMapping.GcideCrossLinkPercent(GcideA12CrossLinkPhase.Indexing, 1, 1),
                "Indexing should finish at 40%.");
            TestHarness.AssertEqual(55.0, ProgressPhaseMapping.GcideCrossLinkPercent(GcideA12CrossLinkPhase.LexicalLinks, 1, 2),
                "Lexical links should map into 40-70%.");
            TestHarness.AssertEqual(100.0, ProgressPhaseMapping.GcideCrossLinkPercent(GcideA12CrossLinkPhase.SubwordLinks, 1, 1),
                "Subword links should finish at 100%.");
        }

        private static void TopicSelectionTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var vm = new TopicSelectionViewModel(engine);
            vm.RefreshCatalogAsync().GetAwaiter().GetResult();

            TestHarness.AssertEqual(2, vm.AvailableSources.Count, "Catalog should load 2 mock SourceBoxes.");

            vm.SelectedMode = TopicMode.Base;
            TestHarness.Assert(vm.ValidateTopic(), "Base mode should be valid.");
            TestHarness.AssertNull(vm.ResolvedTopicId, "Base mode resolved topic should be null.");

            vm.SelectedMode = TopicMode.Guid;
            vm.TopicValue = "not-a-guid";
            TestHarness.Assert(!vm.ValidateTopic(), "Invalid GUID string should fail validation.");
            TestHarness.Assert(vm.ValidationError.Contains("non-empty GUID"), "Error should mention non-empty GUID.");

            Guid testGuid = Guid.NewGuid();
            vm.TopicValue = testGuid.ToString();
            TestHarness.Assert(vm.ValidateTopic(), "Valid GUID should pass validation.");
            TestHarness.AssertEqual(testGuid, vm.ResolvedTopicId!.Value, "Resolved GUID should match input.");

            vm.SelectedMode = TopicMode.SourceBox;
            TestHarness.Assert(vm.ValidateTopic(), "SourceBox mode should validate.");
            TestHarness.AssertNotNull(vm.ResolvedTopicId, "SourceBox should resolve SourceId.");
            TestHarness.AssertNotNull(vm.ResolvedGroupId, "SourceBox should resolve default GroupId.");

            vm.SelectedMode = TopicMode.NodeLabel;
            vm.TopicValue = "Node1";
            TestHarness.Assert(vm.ValidateTopic(), "Matching NodeLabel should resolve via engine search.");
            TestHarness.AssertEqual(engine.MockSnapshotNodes[0].Id, vm.ResolvedTopicId!.Value, "Should resolve Node1 ID.");
        }

        private static void FileImportValidationTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var topic = new TopicSelectionViewModel();

            var vm = new FileImportViewModel(engine, dialog, dispatcher, topic);

            vm.FilePath = "";
            vm.ImportFileCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual("Choose a text file first.", vm.StatusMessage, "Empty path status mismatch.");

            vm.FilePath = "C:\\does-not-exist.csv";
            TestHarness.AssertEqual("CSV", vm.DetectedFormatText, "Extension .csv should detect CSV.");
            vm.FormatOverride = "JSON";
            TestHarness.Assert(vm.DetectedFormatText.Contains("JSON (override; extension suggests CSV)"), "Format override note should show.");
            vm.FormatOverride = "Auto-Detect";

            vm.ImportFileCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual("The selected text file no longer exists.", vm.StatusMessage, "Missing file status mismatch.");

            string tempFile = Path.GetTempFileName();
            try
            {
                vm.FilePath = tempFile;

                vm.SourceIdText = "invalid-source";
                vm.ImportFileCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual("Source ID must be a non-empty GUID, or blank.", vm.StatusMessage, "Bad source status mismatch.");
                vm.SourceIdText = "";

                vm.MaxFileMb = "0";
                vm.ImportFileCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual("Max file MB must be a positive whole number.", vm.StatusMessage, "Bad MB status mismatch.");
                vm.MaxFileMb = "500";

                vm.MaxChunks = "-5";
                vm.ImportFileCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual("Max chunks must be a positive whole number.", vm.StatusMessage, "Bad chunks status mismatch.");
                vm.MaxChunks = "10000";
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        private static void FileImportExecutionTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var topic = new TopicSelectionViewModel();

            var vm = new FileImportViewModel(engine, dialog, dispatcher, topic);
            string loggedReport = string.Empty;
            vm.OnLogOutput = msg => loggedReport = msg;

            string tempFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(tempFile, "Sample content for testing import.");
                vm.FilePath = tempFile;
                vm.IsDryRun = false;

                vm.ImportFileCommand.ExecuteAsync().GetAwaiter().GetResult();

                TestHarness.AssertEqual(100.0, vm.ProgressPercent, "Progress should reach 100%.");
                TestHarness.Assert(vm.StatusMessage.Contains("1 ingested", StringComparison.Ordinal), "Status should report 1 ingested.");
                TestHarness.Assert(loggedReport.Contains("Text import complete.", StringComparison.Ordinal), "Report should be logged.");
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        private static void FileImportCancellationTest()
        {
            var tcs = new TaskCompletionSource<ImportProgressDto>();
            var engine = new MockCoreEngineService
            {
                OnIngestFileText = (_, _, _, ct) =>
                {
                    ct.Register(() => tcs.TrySetCanceled(ct));
                    return tcs.Task;
                }
            };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var topic = new TopicSelectionViewModel();

            var vm = new FileImportViewModel(engine, dialog, dispatcher, topic);
            string tempFile = Path.GetTempFileName();
            try
            {
                vm.FilePath = tempFile;
                Task runTask = vm.ImportFileCommand.ExecuteAsync();
                TestHarness.Assert(vm.IsBusy, "Import should be busy while awaiting engine.");

                vm.ImportFileCommand.Cancel();
                runTask.GetAwaiter().GetResult();

                TestHarness.Assert(!vm.IsBusy, "IsBusy should reset after cancellation.");
                TestHarness.AssertEqual("Import cancelled.", vm.StatusMessage, "Status should report cancellation.");
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        private static void DirectIngestionValidationTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var topic = new TopicSelectionViewModel();

            var vm = new DirectIngestionViewModel(engine, dialog, dispatcher, topic);

            vm.InputText = "";
            TestHarness.Assert(!vm.IngestDirectCommand.CanExecute(null), "Empty input should disable IngestDirectCommand.");

            vm.InputText = new string('a', 1001);
            TestHarness.Assert(vm.IngestDirectCommand.CanExecute(null), "Non-empty input enables command.");
            vm.IngestDirectCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(vm.StatusMessage.Contains("1,000 characters"), "Should report 1,000 character limit.");

            vm.ClearTextCommand.Execute(null);
            TestHarness.AssertEqual(string.Empty, vm.InputText, "ClearTextCommand should empty InputText.");
        }

        private static void DirectIngestionExecutionTest()
        {
            var engine = new MockCoreEngineService();
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();
            var topic = new TopicSelectionViewModel();

            var vm = new DirectIngestionViewModel(engine, dialog, dispatcher, topic);
            string log = string.Empty;
            vm.OnLogOutput = msg => log = msg;

            vm.InputText = "Alice lives in Wonderland.";
            vm.IsDryRun = true;
            vm.IngestDirectCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(vm.StatusMessage.Contains("Dry run: 1 sentence"), "Dry run status mismatch.");

            vm.IsDryRun = false;
            vm.IngestDirectCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(vm.StatusMessage.Contains("1 ingested"), "Real run should report 1 ingested.");
            TestHarness.Assert(log.Contains("Direct text ingested."), "Log report should note direct ingestion.");
        }

        private static void CheckpointTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var dialog = new MockDialogService();
            var dispatcher = new ImmediateDispatcherService();

            var vm = new CheckpointViewModel(engine, dialog, dispatcher);

            string tempDir = Path.Combine(Path.GetTempPath(), "open-lrd-test-checkpoint-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                dialog.OpenFolderDialogResult = tempDir;
                vm.BrowseDirectoryCommand.Execute(null);
                TestHarness.AssertEqual(tempDir, vm.CheckpointDirectory, "BrowseDirectoryCommand should set CheckpointDirectory.");

                vm.StreamCheckpointsCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.Assert(vm.DiagnosticsSummary.Contains("Partitions: 16"), "Diagnostics should report 16 partitions.");
                TestHarness.Assert(vm.OperationStatus.Contains("Exported checkpoint", StringComparison.Ordinal),
                    "Checkpoint export should report its completion status.");
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Checkpoint export should finish at 100%.");

                vm.OpenDiskStoreCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual("Disk-Paged Read-Only", vm.StorageMode, "OpenDiskStore should transition to Disk-Paged Read-Only.");
                TestHarness.Assert(vm.OperationStatus.Contains("Opened disk-paged store", StringComparison.Ordinal),
                    "Opening a paged store should report its completion status.");
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Opening a paged store should finish at 100%.");

                vm.MaterializeCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual("In-Memory Mutable", vm.StorageMode, "Materialize should transition back to In-Memory Mutable.");
                TestHarness.Assert(vm.OperationStatus.Contains("Materialized", StringComparison.Ordinal),
                    "Materializing a paged store should report its completion status.");
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Materialize should finish at 100%.");

                vm.ReplaceExisting = false;
                vm.IncomingLayoutWins = true;
                vm.ImportCheckpointCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Checkpoint import should finish at 100%.");

                vm.FlushCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Flush should finish at 100%.");
                vm.CompactCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Compact should finish at 100%.");
                vm.ValidateCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Validate should finish at 100%.");
                vm.UpgradeLegacyCommand.ExecuteAsync().GetAwaiter().GetResult();
                TestHarness.AssertEqual(100.0, vm.OperationProgressPercent, "Upgrade should finish at 100%.");
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        private static void CheckpointMaterializeBudgetAndCancellationTest()
        {
            var engine = new MockCoreEngineService
            {
                IsInitialized = true,
                StorageMode = "Disk-Paged Read-Only",
                MaterializeEstimate = new DiskStoreMaterializeEstimateDto(
                    4, 500, 660_000_000, 15_000_000_000, 16_000_000_000, 8_000_000_000, false, true)
            };
            var dialog = new MockDialogService();
            var vm = new CheckpointViewModel(engine, dialog, new ImmediateDispatcherService());

            vm.MaterializeCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(dialog.Errors.Count == 1, "An over-budget materialize should show one error dialog.");
            TestHarness.Assert(vm.OperationStatus.Contains("blocked", StringComparison.OrdinalIgnoreCase),
                "An over-budget materialize should report that it was blocked.");
            TestHarness.AssertEqual("Disk-Paged Read-Only", vm.StorageMode,
                "A blocked materialize must leave the store paged.");

            engine.MaterializeEstimate = new DiskStoreMaterializeEstimateDto(
                4, 500, 660_000_000, 1_500_000_000, 2_000_000_000, 8_000_000_000, true, true);
            engine.OnMaterialize = (ct, progress) =>
            {
                progress?.Report(new DiskStoreMaterializeProgressDto("Loading senses", 1, 1));
                throw new OperationCanceledException(ct);
            };
            vm.MaterializeCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(vm.OperationStatus.Contains("canceled", StringComparison.OrdinalIgnoreCase),
                "A canceled materialize should report cancellation.");
            TestHarness.AssertEqual("Disk-Paged Read-Only", vm.StorageMode,
                "A canceled materialize must leave the store paged.");
        }

        private static void StagingReviewBrowserTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var topic = new TopicSelectionViewModel(engine);
            var vm = new StagingReviewViewModel(engine, topic);
            vm.RefreshAsync().GetAwaiter().GetResult();

            TestHarness.AssertEqual(3, vm.TotalItemCount, "Browser should load sentence, word, and symbol rows.");
            TestHarness.AssertEqual(3, vm.VisibleItemCount, "All rows should initially be visible.");
            TestHarness.AssertNotNull(vm.SelectedItem, "Refresh should select a staged row.");
            TestHarness.AssertEqual(1, vm.Tokens.Count, "Selected sentence should load its token row.");
            TestHarness.AssertEqual("Value", vm.Tokens[0].SelectedPartOfSpeech, "Numeric token should preselect Value.");
            TestHarness.AssertEqual(17, StagingReviewViewModel.PartOfSpeechValues.Count, "All 17 POS values should be exposed.");
            TestHarness.Assert(StagingReviewViewModel.PartOfSpeechValues.Contains("Whitespace"), "Whitespace POS should be available.");
            TestHarness.Assert(StagingReviewViewModel.PartOfSpeechValues.Contains("Punctuation"), "Punctuation POS should be available.");
            TestHarness.Assert(StagingReviewViewModel.PartOfSpeechValues.Contains("Value"), "Value POS should be available.");

            vm.FilterText = "42";
            TestHarness.AssertEqual(2, vm.VisibleItemCount, "Text filter should retain matching sentence and word.");
            vm.SelectedKindFilter = "Word";
            TestHarness.AssertEqual(1, vm.VisibleItemCount, "Kind and text filters should combine.");
            vm.SelectedKindFilter = "All";
            vm.FilterText = "non-default sense";
            TestHarness.Assert(vm.VisibleItemCount >= 1, "Diagnostics text should be filterable.");
        }

        private static void StagingReviewCatalogTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var vm = new StagingReviewViewModel(engine, new TopicSelectionViewModel(engine));
            vm.RefreshAsync().GetAwaiter().GetResult();

            vm.CalculateMetricsCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(engine.MockStagedSentenceId, engine.LastMetricsTargetId!.Value, "Metrics should target the selected sentence.");
            TestHarness.AssertEqual("Sentence", engine.LastMetricsTargetKind, "Metrics should carry the staged target kind.");
            TestHarness.Assert(vm.MetricsSummary.Contains("Occurrences: 3"), "Calculated metric summary should be visible.");

            int sensesBefore = vm.Senses.Count;
            int usagesBefore = vm.Usages.Count;
            vm.CreateSenseCommand.ExecuteAsync().GetAwaiter().GetResult();
            vm.CreateUsageCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(sensesBefore + 1, vm.Senses.Count, "Created SenseBox should be added to trusted catalog.");
            TestHarness.AssertEqual(usagesBefore + 1, vm.Usages.Count, "Created UsageBox should be added to trusted catalog.");
            TestHarness.Assert(vm.SelectedSense is not null && !vm.SelectedSense.IsPlaceholder, "New trusted sense should be selected.");
            TestHarness.Assert(vm.SelectedUsage is not null && !vm.SelectedUsage.IsPlaceholder, "New trusted usage should be selected.");
        }

        private static void StagingReviewEditAndPromotionTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true };
            var topic = new TopicSelectionViewModel(engine);
            topic.RefreshCatalogAsync().GetAwaiter().GetResult();
            topic.SelectedMode = TopicMode.GroupBox;
            var vm = new StagingReviewViewModel(engine, topic);
            vm.RefreshAsync().GetAwaiter().GetResult();

            vm.SelectedItem = vm.StagedItems.First(item => item.Kind == "Symbol");
            vm.ApplyEditsCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(engine.MockStagedSymbolId, engine.LastUpdatedSymbolId!.Value, "Symbol placeholder edit should use async service mutation.");

            vm.SelectedItem = vm.StagedItems.First(item => item.Kind == "Sentence");
            vm.ApplyEditsCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(engine.MockStagedSentenceId, engine.LastUpdatedSentenceId!.Value, "Sentence sense should be updated through service.");
            TestHarness.AssertEqual(engine.MockStagedWordId, engine.LastUpdatedWordId!.Value, "Sentence token should be updated through service.");
            TestHarness.AssertEqual("Value", engine.LastUpdatedPartOfSpeech, "Token suggestion should be applied as POS.");

            vm.PromoteCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.AssertEqual(engine.MockStagedSentenceId, engine.LastPromotedSentenceId!.Value, "Selected sentence should be promoted.");
            TestHarness.AssertEqual(topic.ResolvedGroupId!.Value, engine.LastPromotionGroupId!.Value, "Promotion must use TopicSelection.ResolvedGroupId.");
            TestHarness.Assert(vm.StatusMessage.Contains("Promoted"), "Successful promotion should be reported.");
        }

        private static void StatusLogTest()
        {
            var dialog = new MockDialogService();
            var vm = new StatusLogViewModel(dialog);

            vm.Append("Test message 1");
            vm.Append("Test message 2");

            TestHarness.Assert(vm.LogText.Contains("Test message 1"), "Log should contain message 1.");
            TestHarness.Assert(vm.LogText.Contains("Test message 2"), "Log should contain message 2.");

            vm.ClearLogCommand.Execute(null);
            TestHarness.AssertEqual(string.Empty, vm.LogText, "Log text should be empty after clear.");
        }

        private static void VocabularyImportTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true };
            var dialog = new MockDialogService();
            var vm = new ToolsViewModel(engine, dialog, new ImmediateDispatcherService());
            TestHarness.Assert(vm.ImportVocabularyCommand.CanExecute(null),
                "Tools import should be enabled when a model and mutable core are available.");

            A12VocabImportResult expected = new A12VocabImportResult(
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                tokenCount: 20, tokensAdded: 18, tokensReused: 2, mergeCount: 9,
                linksAdded: 18, linksSkipped: 0, tokenWordIds: new System.Collections.Generic.Dictionary<int, Guid>());
            engine.OnImportLoadedModelVocabulary = (progress, cancellationToken) =>
            {
                progress?.Report(new A12VocabImportProgress(A12VocabImportPhase.Merges, 9, 9));
                return Task.FromResult(expected);
            };

            vm.ImportVocabularyCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(vm.VocabularyImportStatus.Contains("20 tokens (18 added, 2 reused)", StringComparison.Ordinal),
                "Tools import status should summarize token counts.");
            TestHarness.Assert(vm.VocabularyImportStatus.Contains("9 merges (18 links added, 0 skipped)", StringComparison.Ordinal),
                "Tools import status should summarize merge counts.");
            TestHarness.AssertEqual(100.0, vm.VocabularyImportProgressPercent,
                "Vocabulary import should finish at 100%.");
            TestHarness.Assert(!vm.VocabularyImportIsIndeterminate,
                "Vocabulary import should leave the progress indicator determinate after completion.");
            TestHarness.Assert(vm.StatusLog.LogText.Contains("Imported 20 tokens", StringComparison.Ordinal),
                "Tools import should append its result to the status log.");
            TestHarness.Assert(dialog.Errors.Count == 0, "A successful import should not show an error.");

            engine.StorageMode = "Disk-Paged Read-Only";
            engine.RaiseStateChanged();
            TestHarness.Assert(!vm.ImportVocabularyCommand.CanExecute(null),
                "Tools import should be disabled for a read-only graph.");
        }
        private static void GcideCrossLinkTest()
        {
            var engine = new MockCoreEngineService { IsInitialized = true, IsModelLoaded = true };
            var vm = new ToolsViewModel(engine, new MockDialogService(), new ImmediateDispatcherService());
            TestHarness.Assert(vm.CrossLinkGcideCommand.CanExecute(null),
                "Tools cross-link should be enabled when a model and mutable core are available.");

            var expected = new GcideA12CrossLinkResult(
                "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                Guid.NewGuid(), gcideWordCount: 120, indexedTokenCount: 200064,
                exactMatches: 80, variantMatches: 30, subwordHeadwordCount: 10,
                subwordLinks: 20, skippedLinks: 5);
            engine.OnCrossLinkGcideVocabulary = (progress, cancellationToken) =>
            {
                progress?.Report(new GcideA12CrossLinkProgress(GcideA12CrossLinkPhase.LexicalLinks, 120, 120));
                return Task.FromResult(expected);
            };

            vm.CrossLinkGcideCommand.ExecuteAsync().GetAwaiter().GetResult();
            TestHarness.Assert(vm.CrossLinkStatus.Contains("120 GCIDE words", StringComparison.Ordinal),
                "Cross-link status should summarize the GCIDE word count.");
            TestHarness.Assert(vm.CrossLinkStatus.Contains("80 exact, 30 variant, 20 subword", StringComparison.Ordinal),
                "Cross-link status should summarize exact, variant, and subword links.");
            TestHarness.AssertEqual(100.0, vm.CrossLinkProgressPercent,
                "GCIDE cross-link should finish at 100%.");
            TestHarness.Assert(!vm.CrossLinkIsIndeterminate,
                "GCIDE cross-link should leave the progress indicator determinate after completion.");
            TestHarness.Assert(vm.StatusLog.LogText.Contains("Cross-linked 120 GCIDE words", StringComparison.Ordinal),
                "Cross-link should append its result to the status log.");

            engine.StorageMode = "Disk-Paged Read-Only";
            engine.RaiseStateChanged();
            TestHarness.Assert(!vm.CrossLinkGcideCommand.CanExecute(null),
                "Cross-link should be disabled for a read-only graph.");
        }
    }
}
