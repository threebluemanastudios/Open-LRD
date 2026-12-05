using System;
using System.IO;
using OPEN_LRD.Foundations;
using OPEN_LRD.Model_Importer;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class A12ImportFacadeTests
    {
        public static void RunAll()
        {
            Run("A12 import facade: store import, save, and reload", ImportSavesAndReloads());
        }

        private static Action ImportSavesAndReloads()
        {
            return () =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-a12-facade-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                string a12 = Path.Combine(directory, "tiny.a12");
                string store = Path.Combine(directory, "store");
                LRD_Core core = LRD_Core.Instance;
                core.ResetCore();
                try
                {
                    var config = new ModelConfig(Hidden: 64, Layers: 1, Heads: 4, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 260, MaxSeq: 64);
                    DecoderWeights weights = DecoderWeights.Random(config, new Random(7));
                    var source = new WeightSource("tiny.gguf", new string('a', 64), "MIT", "test fixture");
                    WeightFile.Write(a12, weights, A12VocabImporterTests.BuildVocabulary(), source);

                    A12VocabularyImportOutcome outcome = A12ImportFacade.ImportVocabulary(store, a12, crossLinkGcide: false);
                    Assert(outcome.Vocabulary.TokenCount == 260, "The facade should import every vocabulary token.");
                    Assert(outcome.Vocabulary.MergeCount == 3, "The facade should import all three merges.");
                    Assert(outcome.CrossLink is null, "Cross-linking should be skipped when disabled.");
                    Assert(File.Exists(Path.Combine(store, "manifest.lrdmeta")), "The facade should save a checkpoint.");

                    core.ResetCore();
                    core.InitializeCore();
                    core.StreamTrustedDictionariesFromDisk(store);
                    Assert(core.GetTrustedWordsBySenseID(outcome.Vocabulary.SenseId).Count == 260,
                        "Reload should preserve every imported token word.");
                    Assert(core.GetAllTrustedLinks(NodeRelationType.PartOf).Count == 6,
                        "Reload should preserve the six BPE merge links.");

                    A12VocabularyImportOutcome second = A12ImportFacade.ImportVocabulary(store, a12, crossLinkGcide: false);
                    Assert(second.Vocabulary.WasAlreadyImported, "A second facade import should be idempotent.");
                }
                finally
                {
                    core.ResetCore();
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
            };
        }
    }
}
