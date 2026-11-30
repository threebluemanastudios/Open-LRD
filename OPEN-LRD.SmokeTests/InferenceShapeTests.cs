using System;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // C1 engine shape support: partial RoPE and per-layer norm gains.
    internal static class InferenceShapeTests
    {
        public static void RunAll()
        {
            Run("Inference shape: rotary dims default to the full head and validate", TestRotaryValidation);
            Run("Inference shape: explicit full-head rotary equals the default bit for bit", TestFullRotaryIdentity);
            Run("Inference shape: partial rotary changes the logits", TestPartialRotaryChangesOutput);
            Run("Inference shape: per-layer norm gains are independent", TestPerLayerNorms);
            Run("Prompt templates: placeholders render strictly", TestPromptTemplates);
            Run("RC prompts (paper Appendix N): placeholders match the figures", TestRcPromptPlaceholders);
        }

        private static ModelConfig Shape(int rotary) =>
            new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 64, RotaryDims: rotary);

        private static float[] Logits(ModelConfig cfg, int seed, int steps = 6)
        {
            DecoderWeights w = DecoderWeights.Random(cfg, new Random(seed));
            var d = new Decoder(w);
            float[] logits = Array.Empty<float>();
            for (int t = 0; t < steps; t++) logits = d.Forward(t % cfg.Vocab, t);
            return logits;
        }

        private static void TestRotaryValidation()
        {
            AssertEqual(Shape(0).EffectiveRotaryDims, 16, "0 means the full head");
            AssertEqual(Shape(8).EffectiveRotaryDims, 8, "explicit partial rotary");
            AssertEqual(ModelConfig.Phi4Mini.EffectiveRotaryDims, 96, "Phi-4-mini rotates 96 of 128 dims");
            AssertEqual(ModelConfig.Benchmark.EffectiveRotaryDims, 128, "benchmark shape keeps the full head");
            AssertThrows<ArgumentException>(() => Shape(7).Validate(), "odd rotary dims refused");
            AssertThrows<ArgumentException>(() => Shape(32).Validate(), "rotary dims above HeadDim refused");
            AssertThrows<ArgumentException>(() => Shape(-2).Validate(), "negative rotary dims refused");
        }

        private static void TestFullRotaryIdentity()
        {
            float[] a = Logits(Shape(0), 7);
            float[] b = Logits(Shape(16), 7);
            Assert(a.Length == b.Length, "same vocab");
            for (int i = 0; i < a.Length; i++)
                Assert(BitConverter.SingleToInt32Bits(a[i]) == BitConverter.SingleToInt32Bits(b[i]), $"logit {i} differs with explicit full rotary");
        }

        private static void TestPartialRotaryChangesOutput()
        {
            float[] full = Logits(Shape(0), 7);
            float[] partial = Logits(Shape(8), 7);
            bool differs = false;
            for (int i = 0; i < full.Length; i++)
                if (BitConverter.SingleToInt32Bits(full[i]) != BitConverter.SingleToInt32Bits(partial[i])) differs = true;
            Assert(differs, "partial RoPE must change the logits relative to full RoPE with the same weights");
        }

        private static void TestPerLayerNorms(){
            DecoderWeights w = DecoderWeights.Random(Shape(0), new Random(9));
            Assert(!ReferenceEquals(w.Norm1[0], w.Norm1[1]), "each layer has its own Norm1 vector");
            Assert(!ReferenceEquals(w.Norm2[0], w.Norm2[1]), "each layer has its own Norm2 vector");
            float[] before = Logits(Shape(0), 9);
            DecoderWeights w2 = DecoderWeights.Random(Shape(0), new Random(9));
            for (int i = 0; i < w2.Norm1[1].Length; i++) w2.Norm1[1][i] = 2f;
            var d = new Decoder(w2);
            float[] after = Array.Empty<float>();
            for (int t = 0; t < 6; t++) after = d.Forward(t % 50, t);
            bool differs = false;
            for (int i = 0; i < before.Length; i++) if (before[i] != after[i]) differs = true;
            Assert(differs, "changing only layer 1's norm gain must change the output");
        }

        private static void TestPromptTemplates()
        {
            var values = new System.Collections.Generic.Dictionary<string, string> { ["problem"] = "2+2", ["curr_summary"] = "S" };
            Assert(OPEN_LRD.Reasoning.PromptTemplate.Render("P {problem} / {curr_summary} / {{literal}}", values) == "P 2+2 / S / {literal}", "placeholders and escaped braces render");
            AssertEqual(OPEN_LRD.Reasoning.PromptTemplate.Placeholders("{a} {b} {a}").Count, 2, "placeholders are unique");
            AssertThrows<ArgumentException>(() => OPEN_LRD.Reasoning.PromptTemplate.Render("{problem} {missing}", values), "missing value refused");
            AssertThrows<ArgumentException>(() => OPEN_LRD.Reasoning.PromptTemplate.Render("{problem}", new System.Collections.Generic.Dictionary<string, string> { ["problem"] = "x", ["extra"] = "y" }), "unused value refused");
            string injected = "{curr_summary}";
            string rendered = OPEN_LRD.Reasoning.PromptTemplate.Render("{problem}", new System.Collections.Generic.Dictionary<string, string> { ["problem"] = injected });
            Assert(rendered == injected, "values are inserted verbatim, not re-scanned");
        }

        private static void TestRcPromptPlaceholders()
        {
            AssertEqual(OPEN_LRD.Reasoning.PromptTemplate.Placeholders(OPEN_LRD.Reasoning.RcPromptTexts.ReasoningPrompt).Count, 2, "I_R has two placeholders");
            Assert(OPEN_LRD.Reasoning.PromptTemplate.Placeholders(OPEN_LRD.Reasoning.RcPromptTexts.ReasoningPrompt).SequenceEqual(new[] { "problem", "curr_summary" }), "I_R placeholders are problem and curr_summary");
            Assert(OPEN_LRD.Reasoning.PromptTemplate.Placeholders(OPEN_LRD.Reasoning.RcPromptTexts.SummaryPrompt).SequenceEqual(new[] { "problem", "existing_summary", "reasoning" }), "I_S placeholders are problem, existing_summary, reasoning");
            string rendered = OPEN_LRD.Reasoning.PromptTemplate.Render(OPEN_LRD.Reasoning.RcPromptTexts.ReasoningPrompt,
                new System.Collections.Generic.Dictionary<string, string> { ["problem"] = "P", ["curr_summary"] = "S" });
            Assert(rendered.Contains("\\boxed{}"), "I_R keeps the boxed instruction with braces resolved");
            Assert(OPEN_LRD.Reasoning.RcPrompts.Paper.ReasoningPrompt == OPEN_LRD.Reasoning.RcPromptTexts.ReasoningPrompt, "default prompts are the paper prompts");
            Assert(OPEN_LRD.Reasoning.RcPrompts.Paper.Version == OPEN_LRD.Reasoning.RcPromptTexts.Version, "default prompt version is recorded");
        }
    }

}
