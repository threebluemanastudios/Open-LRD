using System;
using System.IO;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Training;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // C10 Step 4d: AdamW update, convergence, and moment checkpointing.
    internal static class C10OptimizerTests
    {
        public static void RunAll()
        {
            Run("C10 AdamW: first step matches the closed form", FirstStep);
            Run("C10 AdamW: minimizes a quadratic", QuadraticConvergence);
            Run("C10 AdamW: moments can be checkpointed and restored", MomentRoundTrip);
            Run("C10 LoRA: parameters export to a bound adapter", AdapterRoundTrip);
            Run("C10 training checkpoint: moments, step, epoch, and binding round-trip", CheckpointRoundTrip);
        }

        private static void AdapterRoundTrip()
        {
            var config = new ModelConfig(Hidden: 64, Layers: 1, Heads: 4, KvHeads: 2, HeadDim: 16, Ffn: 64, Vocab: 64, MaxSeq: 8, RotaryDims: 8);
            var parameters = new LoraParameters(config, rank: 4, alpha: 4.0);
            parameters.Initialize(new Random(7), zeroB: false, scale: 0.02);
            const string baseSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            string path = Path.Combine(Path.GetTempPath(), "open-lrd-lora-export-" + Guid.NewGuid().ToString("N") + ".lora");
            try
            {
                parameters.ToAdapter(baseSha).Write(path);
                LoraAdapter loaded = LoraAdapter.Read(path, baseSha, config);
                AssertEqual(loaded.TargetCount, config.Layers * 4, "adapter exports every layer/projection", 0);
                for (int layer = 0; layer < config.Layers; layer++)
                {
                    for (int kind = 0; kind < 4; kind++)
                    {
                        var projection = (LoraProjection)kind;
                        Assert(loaded.TryGetTarget(layer, (LoraAdapter.Kind)kind, out float[] a, out float[] b),
                            "exported target should be present");
                        ReadOnlySpan<double> expectedA = parameters.AOf(layer, projection);
                        ReadOnlySpan<double> expectedB = parameters.BOf(layer, projection);
                        AssertEqual(a.Length, expectedA.Length, "A factor length", 0);
                        AssertEqual(b.Length, expectedB.Length, "B factor length", 0);
                        for (int i = 0; i < a.Length; i++)
                            AssertEqual(a[i], (float)expectedA[i], "A factor value", 0);
                        for (int i = 0; i < b.Length; i++)
                            AssertEqual(b[i], (float)expectedB[i], "B factor value", 0);
                    }
                }

                var restoredParameters = new LoraParameters(config, rank: 4, alpha: 4.0);
                restoredParameters.LoadFromAdapter(loaded);
                for (int layer = 0; layer < config.Layers; layer++)
                {
                    for (int kind = 0; kind < 4; kind++)
                    {
                        var projection = (LoraProjection)kind;
                        ReadOnlySpan<double> expectedA = parameters.AOf(layer, projection);
                        ReadOnlySpan<double> expectedB = parameters.BOf(layer, projection);
                        ReadOnlySpan<double> restoredA = restoredParameters.AOf(layer, projection);
                        ReadOnlySpan<double> restoredB = restoredParameters.BOf(layer, projection);
                        for (int i = 0; i < restoredA.Length; i++)
                            AssertEqual(restoredA[i], (float)expectedA[i], "restored A factor value", 0);
                        for (int i = 0; i < restoredB.Length; i++)
                            AssertEqual(restoredB[i], (float)expectedB[i], "restored B factor value", 0);
                    }
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        private static void CheckpointRoundTrip()
        {
            const string baseSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
            var checkpoint = new TrainingCheckpoint
            {
                BaseSha256 = baseSha,
                ConfigSha256 = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
                Seed = 20261204,
                Epoch = 3,
                StepCount = 127,
                Rank = 16,
                Alpha = 16.0,
                LearningRate = 0.0001,
                FirstMoments = new[] { 0.125, -0.5, 2.0 },
                SecondMoments = new[] { 0.25, 1.5, 0.0 },
            };
            string path = Path.Combine(Path.GetTempPath(), "open-lrd-training-checkpoint-" + Guid.NewGuid().ToString("N") + ".ckpt");
            try
            {
                checkpoint.Write(path);
                TrainingCheckpoint restored = TrainingCheckpoint.Read(path);
                Assert(restored.BaseSha256 == baseSha, "checkpoint base binding");
                Assert(restored.ConfigSha256 == checkpoint.ConfigSha256, "checkpoint config binding");
                AssertEqual(restored.LearningRate, checkpoint.LearningRate, "checkpoint learning rate", 0);
                AssertEqual(restored.Seed, checkpoint.Seed, "checkpoint seed", 0);
                AssertEqual(restored.Epoch, checkpoint.Epoch, "checkpoint epoch", 0);
                AssertEqual(restored.StepCount, checkpoint.StepCount, "checkpoint step count", 0);
                AssertEqual(restored.Rank, checkpoint.Rank, "checkpoint rank", 0);
                AssertEqual(restored.Alpha, checkpoint.Alpha, "checkpoint alpha", 0);
                Assert(restored.FirstMoments.SequenceEqual(checkpoint.FirstMoments), "first moments round-trip");
                Assert(restored.SecondMoments.SequenceEqual(checkpoint.SecondMoments), "second moments round-trip");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        private static void FirstStep()
        {
            double[] parameters = { 1.0, -0.5 };
            double[] gradients = { 2.0, -0.25 };
            var optimizer = new AdamW(parameters.Length, learningRate: 0.1, beta1: 0.9, beta2: 0.999, weightDecay: 0.01);
            optimizer.Step(parameters, gradients);
            AssertEqual(optimizer.StepCount, 1, "one step is recorded", 0);
            double expected0 = 1.0 - 0.1 * 0.01 * 1.0 - 0.1 * 2.0 / (2.0 + 1e-8);
            double expected1 = -0.5 - 0.1 * 0.01 * -0.5 - 0.1 * -0.25 / (0.25 + 1e-8);
            AssertEqual(parameters[0], expected0, "first parameter update", 1e-9);
            AssertEqual(parameters[1], expected1, "second parameter update", 1e-9);
        }

        private static void QuadraticConvergence()
        {
            double[] parameters = { 0.0 };
            var optimizer = new AdamW(1, learningRate: 0.05, weightDecay: 0.0);
            for (int step = 0; step < 4000; step++)
            {
                double[] gradient = { 2.0 * (parameters[0] - 3.0) };
                optimizer.Step(parameters, gradient);
            }
            Assert(Math.Abs(parameters[0] - 3.0) < 1e-5, $"quadratic should converge to 3, got {parameters[0]:G17}");
        }

        private static void MomentRoundTrip()
        {
            double[] parameters = { 0.25, -0.75 };
            var first = new AdamW(2, learningRate: 0.01);
            first.Step(parameters, new[] { 0.5, -0.5 });
            first.Step(parameters, new[] { -0.25, 0.125 });
            var moments0 = new double[2];
            var moments1 = new double[2];
            first.CopyMoments(moments0, moments1);
            int steps = first.StepCount;

            var restored = new AdamW(2, learningRate: 0.01);
            restored.RestoreMoments(moments0, moments1, steps);
            AssertEqual(restored.StepCount, steps, "step count is restored", 0);

            double[] a = { 0.25, -0.75 };
            double[] b = { 0.25, -0.75 };
            first.Step(a, new[] { 0.125, -0.125 });
            restored.Step(b, new[] { 0.125, -0.125 });
            AssertEqual(a[0], b[0], "restored optimizer matches parameter 0", 0);
            AssertEqual(a[1], b[1], "restored optimizer matches parameter 1", 0);
        }
    }
}
