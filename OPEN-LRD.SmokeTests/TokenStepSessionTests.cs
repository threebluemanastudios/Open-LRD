using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using OPEN_LRD.Reasoning;
using OPEN_LRD.Reasoning.Inference;
using OPEN_LRD.Reasoning.Safety;
using Decoder = OPEN_LRD.Reasoning.Inference.Decoder;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class TokenStepSessionTests
    {
        private static readonly ModelConfig SmallShape =
            new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 64);

        private static readonly DecoderWeights SmallWeights = DecoderWeights.Random(SmallShape, new Random(101));
        private static readonly CharTokenizer Tokenizer = new CharTokenizer(SmallShape.Vocab);
        private static readonly OutputGate DefaultGate = BuildGate();

        public static void RunAll()
        {
            Run("Token distribution: top-K, tail mass, entropy, and lookups", TestDistributionShape);
            Run("Token distribution: temperature/top-p match Sampler ordering and draws", TestDistributionMatchesSampler);
            Run("Token distribution: greedy and validation", TestDistributionGreedyAndValidation);
            Run("Token step session: prefill, deterministic sampling, and forced commits", TestSessionBasics);
            Run("Token step session: sampling configuration rebuilds without advancing", TestConfigureSampling);
            Run("Token step session: full-vocabulary candidate search", TestCandidateSearch);
            Run("Token step session: fork branches are isolated and exact", TestForkIsolation);
            Run("Token step session: branch limit and discard", TestBranchLimitsAndDiscard);
            Run("Token step session: stop tokens and stop sequences", TestStopTokensAndSequences);
            Run("Token step session: output gate and repetition guard", TestGateAndRepetition);
            Run("Token step session: context full and KV pool exhaustion", TestContextAndCapacity);
            Run("Token step session: dispose, fork rejection, and argument validation", TestDisposeAndValidation);
            Run("Token step session: text stays valid when a UTF-8 character is split across tokens", TestSplitUtf8Text);
        }

        private sealed class CharTokenizer : IRcTokenizer
        {
            private readonly int vocab;

            public CharTokenizer(int vocab)
            {
                this.vocab = vocab;
            }

            public int[] Encode(string text)
            {
                var ids = new int[text.Length];
                for (int i = 0; i < text.Length; i++)
                {
                    int id = text[i] - 'a';
                    if (id < 0 || id >= vocab) throw new ArgumentException($"Character '{text[i]}' is outside the test vocabulary.");
                    ids[i] = id;
                }
                return ids;
            }

            public string Decode(IReadOnlyList<int> tokens)
            {
                var chars = new char[tokens.Count];
                for (int i = 0; i < tokens.Count; i++)
                {
                    if ((uint)tokens[i] >= (uint)vocab) throw new ArgumentOutOfRangeException(nameof(tokens));
                    chars[i] = (char)('a' + tokens[i]);
                }
                return new string(chars);
            }
        }

        private sealed class EmptyTokenizer : IRcTokenizer
        {
            public int[] Encode(string text) => Array.Empty<int>();

            public string Decode(IReadOnlyList<int> tokens) => string.Empty;
        }

        /// <summary>Token 0 is the lead byte of 'é', token 1 its continuation byte, token 2 is 'a'.</summary>
        private sealed class SplitUtf8Tokenizer : IRcTokenizer
        {
            private static readonly byte[][] Pieces =
            {
                new byte[] { 0xC3 }, new byte[] { 0xA9 }, new byte[] { (byte)'a' }
            };

            public int[] Encode(string text) => text.Select(c => c == 'a' ? 2 : throw new ArgumentException("only 'a' is supported")).ToArray();

            public string Decode(IReadOnlyList<int> tokens)
            {
                var bytes = new List<byte>();
                foreach (int token in tokens) bytes.AddRange(Pieces[token]);
                return Encoding.UTF8.GetString(bytes.ToArray());
            }
        }

        private static void TestSplitUtf8Text()
        {
            var tokenizer = new SplitUtf8Tokenizer();
            (_, _, _, TokenStepSession session) = BuildSession(prompt: "a", tokenizer: tokenizer);
            session.Commit(0);   // lone lead byte: not a complete character yet
            session.Commit(1);   // continuation byte completes 'é'
            AssertEqual(session.ActiveBranch.Text, "é", "split UTF-8 character is decoded once complete");
            session.Dispose();
        }

        private static OutputGate BuildGate()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(@"{
  ""version"": 1, ""window"": 64, ""matchTimeoutMs"": 50,
  ""rules"": [ { ""id"": ""test-bad"", ""pattern"": ""bad"" } ]
}");
            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            return OutputGate.Create(OutputGateConfig.Load(bytes, hash));
        }

        private static (KvBlockPool Pool, DecoderWeights Weights, Decoder Decoder, TokenStepSession Session) BuildSession(
            string prompt = "ab",
            TokenStepOptions? options = null,
            ModelConfig? config = null,
            int seed = 101,
            int blockSize = 8,
            int blockCount = 8,
            DecoderWeights? weights = null,
            IRcTokenizer? tokenizer = null,
            OutputGate? gate = null)
        {
            ModelConfig cfg = config ?? SmallShape;
            DecoderWeights w = weights ?? (ReferenceEquals(cfg, SmallShape)
                ? SmallWeights
                : DecoderWeights.Random(cfg, new Random(seed)));
            KvBlockPool pool = new KvBlockPool(cfg, KvMode.Fp32, blockSize, blockCount);
            var decoder = new Decoder(w, new PagedKvSequence(pool), blocks: 2);
            var session = new TokenStepSession(decoder, tokenizer ?? Tokenizer, prompt, gate ?? DefaultGate, options);
            return (pool, w, decoder, session);
        }

        private static float[] ColdLogits(DecoderWeights weights, params int[] tokens)
        {
            var cold = new Decoder(weights, KvMode.Fp32, blocks: 2);
            float[] last = Array.Empty<float>();
            for (int p = 0; p < tokens.Length; p++) last = cold.Forward(tokens[p], p);
            return (float[])last.Clone();
        }

        private static void AssertDistributionLogits(StepDistribution distribution, DecoderWeights weights, int[] sequence,
            string context)
        {
            float[] expected = ColdLogits(weights, sequence);
            AssertEqual(distribution.VocabSize, expected.Length, context + ": vocab size");
            for (int token = 0; token < expected.Length; token++)
            {
                Assert(distribution.TryGetCandidate(token, out StepCandidate candidate),
                    $"{context}: token {token} missing from distribution");
                int actualBits = BitConverter.SingleToInt32Bits(candidate.Logit);
                int expectedBits = BitConverter.SingleToInt32Bits(expected[token]);
                Assert(actualBits == expectedBits,
                    $"{context}: logit {token} differs ({candidate.Logit} vs {expected[token]})");
            }
        }

        private static void AssertEqual(string actual, string expected, string message) =>
            Assert(actual == expected, $"{message}: expected '{expected}', got '{actual}'");

        private static void AssertEqual(int actual, int expected, string message) =>
            Assert(actual == expected, $"{message}: expected {expected}, got {actual}");

        private static void AssertEqual(int? actual, int? expected, string message) =>
            Assert(actual == expected, $"{message}: expected {expected}, got {actual}");

        private static void AssertEqual(double actual, double expected, string message, double tolerance = 1e-8) =>
            Program.AssertEqual(actual, expected, message, tolerance);

        private static void TestDistributionShape()
        {
            float[] logits = { 0.2f, 3.0f, 1.0f, 3.0f, -1.0f };
            StepDistribution d = StepDistribution.Create(logits, temperature: 1.1, topP: 1.0, topK: 2);
            AssertEqual(d.VocabSize, 5, "vocab size");
            AssertEqual(d.TopK, 2, "topK");
            AssertEqual(d.GreedyTokenId, 1, "greedy token id");
            AssertEqual(d.TopCandidates.Count, 2, "top candidate count");
            AssertEqual(d.TopCandidates[0].TokenId, 1, "tie chooses lower id first");
            AssertEqual(d.TopCandidates[1].TokenId, 3, "second tied token");
            AssertEqual(d.TopCandidates[0].Rank, 0, "rank zero");
            AssertEqual(d.TopCandidates[1].Rank, 1, "rank one");
            AssertEqual(d.TopCandidates[0].Logit, 3.0, "logit kept", 1e-6);

            double rawSum = 0.0;
            double samplingSum = 0.0;
            foreach (StepCandidate candidate in d.GetCandidates(0, 5))
            {
                rawSum += candidate.RawProbability;
                samplingSum += candidate.SamplingProbability;
                Assert(candidate.IncludedInSampling, "topP 1 includes every token");
            }
            AssertEqual(rawSum, 1.0, "raw probabilities sum", 1e-9);
            AssertEqual(samplingSum, 1.0, "sampling probabilities sum", 1e-9);
            Assert(d.TopCandidates[0].SamplingProbability > d.CandidateAtRank(2).SamplingProbability,
                "higher logit has higher sampling probability");

            StepDistribution cut = StepDistribution.Create(logits, temperature: 1.1, topP: 0.5, topK: 3);
            Assert(cut.IncludedCount >= 1 && cut.IncludedCount <= 5, "top-p keeps a valid prefix");
            double keptMass = 0.0;
            for (int rank = 0; rank < 5; rank++)
            {
                StepCandidate candidate = cut.CandidateAtRank(rank);
                if (rank < cut.IncludedCount)
                {
                    Assert(candidate.IncludedInSampling && candidate.SamplingProbability > 0.0, "kept candidate has mass");
                    keptMass += candidate.SamplingProbability;
                }
                else
                {
                    Assert(!candidate.IncludedInSampling && candidate.SamplingProbability == 0.0, "cut candidate has zero mass");
                }
            }
            AssertEqual(keptMass, 1.0, "kept sampling mass renormalizes to 1", 1e-9);

            AssertEqual(d.TopKProbabilityMass, d.TopCandidates[0].SamplingProbability + d.TopCandidates[1].SamplingProbability,
                "top-K mass matches candidates", 1e-12);
            AssertEqual(d.TopKProbabilityMass + d.TailSamplingProbability, 1.0, "top-K plus tail mass", 1e-9);
            Assert(d.RawEntropy > 0.0 && double.IsFinite(d.RawEntropy), "raw entropy positive and finite");
            Assert(d.SamplingEntropy >= 0.0 && double.IsFinite(d.SamplingEntropy), "sampling entropy valid");

            Assert(d.TryGetCandidate(3, out StepCandidate found) && found.Rank == 1 && found.TokenId == 3, "lookup by token id");
            Assert(!d.TryGetCandidate(-1, out _) && !d.TryGetCandidate(5, out _), "out-of-range lookup misses");
            IReadOnlyList<StepCandidate> page = d.GetCandidates(2, 10);
            AssertEqual(page.Count, 3, "candidate page clamped");
            AssertEqual(page[0].Rank, 2, "page offset applied");
            AssertEqual(StepDistribution.Create(logits, topK: 99).TopK, 5, "topK clamps to vocab");

            StepDistribution hot = d.Redescribe(0.2, 1.0, 4);
            AssertEqual(hot.Temperature, 0.2, "redescribe temperature");
            AssertEqual(hot.TopK, 4, "redescribe topK");
            Assert(hot.TopCandidates[0].SamplingProbability > d.TopCandidates[0].SamplingProbability,
                "lower temperature sharpens the argmax");
            Assert(d.TryGetCandidate(0, out StepCandidate originalZero) && hot.TryGetCandidate(0, out StepCandidate hotZero) &&
                   BitConverter.SingleToInt32Bits(originalZero.Logit) == BitConverter.SingleToInt32Bits(hotZero.Logit),
                "redescribe keeps exact logits");
        }

        private static void TestDistributionMatchesSampler()
        {
            float[] logits = { 0.5f, 2.25f, -1.0f, 2.25f, 0.1f, 3.5f };
            (double Temp, double TopP)[] configs =
            {
                (0.7, 0.8), (1.0, 0.95), (0.25, 1.0), (1.5, 0.5), (2.0, 0.3),
            };
            foreach ((double temperature, double topP) in configs)
            {
                StepDistribution distribution = StepDistribution.Create(logits, temperature, topP, topK: 3);
                Sampler reference = new Sampler(12345);
                Sampler uniforms = new Sampler(12345);
                for (int i = 0; i < 300; i++)
                {
                    int expected = reference.Sample(logits, temperature, topP);
                    double uniform = uniforms.NextDouble();
                    int actual = distribution.SampleToken(uniform);
                    AssertEqual(actual, expected, $"sample parity temp={temperature} topP={topP} draw={i}");
                }
            }
        }

        private static void TestDistributionGreedyAndValidation()
        {
            float[] logits = { 0.5f, 2.25f, -1.0f, 2.25f, 0.1f };
            StepDistribution greedy = StepDistribution.Create(logits, 0.0, 0.8, 5);
            AssertEqual(greedy.GreedyTokenId, 1, "greedy ties choose lower id");
            AssertEqual(greedy.TopCandidates[0].TokenId, 1, "greedy ranking also breaks ties low");
            Assert(greedy.TopCandidates[0].IncludedInSampling && greedy.TopCandidates[0].SamplingProbability == 1.0,
                "greedy argmax has all sampling mass");
            for (int rank = 1; rank < 5; rank++)
            {
                StepCandidate candidate = greedy.CandidateAtRank(rank);
                Assert(!candidate.IncludedInSampling && candidate.SamplingProbability == 0.0, "greedy others have zero mass");
            }
            AssertEqual(greedy.SamplingEntropy, 0.0, "greedy sampling entropy is zero");
            AssertEqual(greedy.SampleToken(0.0), 1, "greedy ignores uniform low");
            AssertEqual(greedy.SampleToken(0.999999), 1, "greedy ignores uniform high");
            AssertEqual(greedy.IncludedCount, 1, "greedy includes one token");

            AssertThrows<ArgumentException>(() => StepDistribution.Create(Array.Empty<float>()), "empty logits rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => StepDistribution.Create(logits, -1.0), "negative temperature rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => StepDistribution.Create(logits, double.NaN), "NaN temperature rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => StepDistribution.Create(logits, 1.0, 0.0), "zero top-p rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => StepDistribution.Create(logits, 1.0, 1.5), "top-p above 1 rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => StepDistribution.Create(logits, 1.0, 0.8, 0), "zero top-K rejected");
            float[] nonFinite = { 1.0f, float.NaN };
            AssertThrows<ArgumentException>(() => StepDistribution.Create(nonFinite), "NaN logits rejected");
            StepDistribution sample = StepDistribution.Create(logits);
            AssertThrows<ArgumentOutOfRangeException>(() => sample.SampleToken(1.0), "uniform 1 rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => sample.SampleToken(-0.1), "negative uniform rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => sample.CandidateAtRank(-1), "negative rank rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => sample.CandidateAtRank(5), "rank past vocab rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => sample.GetCandidates(-1, 1), "negative page offset rejected");
            AssertThrows<ArgumentOutOfRangeException>(() => sample.GetCandidates(0, -1), "negative page count rejected");
        }

        private static void TestSessionBasics()
        {
            TokenStepOptions options = new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 5, Seed = 42 };
            var first = BuildSession("ab", options);
            try
            {
                TokenStepSession session = first.Session;
                Assert(session.PromptTokens.SequenceEqual(new[] { 0, 1 }), "prompt tokens exposed");
                AssertEqual(session.Branches.Count, 1, "one root branch");
                AssertEqual(session.ActiveBranch.Id, 0, "root branch id");
                Assert(session.ActiveBranch.ParentBranchId is null, "root has no parent");
                AssertEqual(session.ActiveBranch.ForkGeneratedCount, 0, "root fork count");
                Assert(!session.ActiveBranch.IsCompleted, "root starts open");
                AssertEqual(session.ActiveBranch.GeneratedTokens.Count, 0, "root starts empty");
                AssertEqual(session.ActiveBranch.Text, string.Empty, "root text starts empty");
                StepDistribution initial = session.ActiveBranch.CurrentDistribution!;
                AssertEqual(initial.VocabSize, SmallShape.Vocab, "distribution vocab");
                AssertEqual(initial.TopCandidates.Count, 5, "configured top-K exposed");
                AssertEqual(session.Temperature, 0.7, "session temperature");
                AssertEqual(session.Seed, 42, "session seed");
                AssertDistributionLogits(initial, first.Weights, new[] { 0, 1 }, "after prefill");

                var second = BuildSession("ab", options);
                try
                {
                    TokenStepSession other = second.Session;
                    int[] sampled = new int[6];
                    for (int step = 0; step < sampled.Length; step++)
                    {
                        TokenStepResult a = session.SampleAndCommit();
                        TokenStepResult b = other.SampleAndCommit();
                        Assert(a.WasSampled && b.WasSampled, "sample commits report sampled");
                        AssertEqual(a.TokenId, b.TokenId, $"same seed matches at step {step}");
                        AssertEqual(a.GeneratedTokenCount, step + 1, "generated count increments");
                        Assert(!a.IsCompleted && a.NextDistribution is not null, "sample step stays open");
                        AssertEqual(a.Text, b.Text, "same text on same seed");
                        Assert(ReferenceEquals(session.ActiveBranch.CurrentDistribution, a.NextDistribution),
                            "result exposes active distribution");
                        sampled[step] = a.TokenId;
                    }
                    int[] allTokens = new[] { 0, 1 }.Concat(sampled).ToArray();
                    AssertDistributionLogits(session.ActiveBranch.CurrentDistribution!, first.Weights, allTokens,
                        "after sampled steps");
                }
                finally
                {
                    second.Session.Dispose();
                }
            }
            finally
            {
                first.Session.Dispose();
            }

            var forced = BuildSession("ab", new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 42 });
            try
            {
                TokenStepSession session = forced.Session;
                TokenStepResult firstStep = session.Commit(7);
                Assert(!firstStep.WasSampled && firstStep.TokenId == 7, "forced commit reports not sampled");
                AssertEqual(firstStep.GeneratedTokenCount, 1, "forced count");
                AssertEqual(firstStep.Text, "h", "forced decoded text");
                Assert(!firstStep.IsCompleted && firstStep.NextDistribution is not null, "forced step open");
                Assert(session.ActiveBranch.GeneratedTokens.SequenceEqual(new[] { 7 }), "forced token recorded");
                AssertDistributionLogits(firstStep.NextDistribution!, forced.Weights, new[] { 0, 1, 7 }, "after forced token");

                AssertThrows<ArgumentOutOfRangeException>(() => session.Commit(-1), "negative token id rejected");
                AssertThrows<ArgumentOutOfRangeException>(() => session.Commit(SmallShape.Vocab), "token id at vocab rejected");
                AssertEqual(session.ActiveBranch.GeneratedTokens.Count, 1, "failed force leaves history");
                AssertEqual(session.ActiveBranch.Text, "h", "failed force leaves text");

                TokenStepResult forcedSecond = session.Commit(ToToken('c'));
                AssertEqual(forcedSecond.Text, "hc", "second forced piece appended");
                Assert(!forcedSecond.IsCompleted, "second forced step open");
                AssertDistributionLogits(forcedSecond.NextDistribution!, forced.Weights, new[] { 0, 1, 7, 2 },
                    "after two forced tokens");
            }
            finally
            {
                forced.Session.Dispose();
            }

            var greedy = BuildSession("ab", new TokenStepOptions { Temperature = 2.0, TopP = 0.8, TopK = 4, Seed = 5 });
            try
            {
                TokenStepSession session = greedy.Session;
                int expectedGreedy = session.ActiveBranch.CurrentDistribution!.GreedyTokenId;
                session.ConfigureSampling(0.0, 0.8, 4);
                TokenStepResult result = session.SampleAndCommit();
                AssertEqual(result.TokenId, expectedGreedy, "temperature zero samples the argmax");
            }
            finally
            {
                greedy.Session.Dispose();
            }
        }

        private static int ToToken(char c) => c - 'a';

        private static void TestConfigureSampling()
        {
            var built = BuildSession("ab", new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 3, Seed = 9 });
            try
            {
                TokenStepSession session = built.Session;
                TokenStepBranch root = session.ActiveBranch;
                StepDistribution before = root.CurrentDistribution!;
                session.ConfigureSampling(0.0, 0.5, 4);
                StepDistribution after = root.CurrentDistribution!;
                Assert(!ReferenceEquals(before, after), "configure rebuilds distribution");
                AssertEqual(after.Temperature, 0.0, "new temperature");
                AssertEqual(after.TopP, 0.5, "new topP");
                AssertEqual(after.TopK, 4, "new topK");
                AssertEqual(after.TopCandidates.Count, 4, "new top candidates");
                AssertEqual(session.Temperature, 0.0, "session exposes new temperature");
                AssertEqual(session.TopP, 0.5, "session exposes new topP");
                AssertEqual(session.TopK, 4, "session exposes new topK");
                AssertEqual(after.GreedyTokenId, before.GreedyTokenId, "greedy id unchanged by sampling params");
                AssertEqual(root.GeneratedTokens.Count, 0, "configure does not advance");
                Assert(ReferenceEquals(session.ActiveBranch.CurrentDistribution, after), "session active uses new distribution");
                AssertEqual(after.Temperature, 0.0, "redescribed distribution keeps temperature");
                for (int token = 0; token < SmallShape.Vocab; token++)
                {
                    Assert(before.TryGetCandidate(token, out StepCandidate b), "before candidate lookup");
                    Assert(after.TryGetCandidate(token, out StepCandidate a), "after candidate lookup");
                    Assert(BitConverter.SingleToInt32Bits(a.Logit) == BitConverter.SingleToInt32Bits(b.Logit),
                        "configure preserves exact logits");
                }

                AssertThrows<ArgumentOutOfRangeException>(() => session.ConfigureSampling(-1.0, 0.5, 4), "negative temp rejected");
                AssertThrows<ArgumentOutOfRangeException>(() => session.ConfigureSampling(0.5, 0.0, 4), "zero topP rejected");
                AssertThrows<ArgumentOutOfRangeException>(() => session.ConfigureSampling(0.5, 0.5, 0), "zero topK rejected");
                AssertEqual(session.Temperature, 0.0, "rejected configure leaves temperature");
                Assert(ReferenceEquals(root.CurrentDistribution, after), "rejected configure leaves distribution");

                TokenStepResult result = session.SampleAndCommit();
                AssertEqual(result.TokenId, before.GreedyTokenId, "greedy sample commits argmax");
                Assert(result.WasSampled && result.NextDistribution is not null && result.NextDistribution.Temperature == 0.0,
                    "next distribution keeps greedy sampling");
            }
            finally
            {
                built.Session.Dispose();
            }
        }

        private static void TestCandidateSearch()
        {
            var built = BuildSession("ab", new TokenStepOptions { Temperature = 0.7, TopP = 1.0, TopK = 2, Seed = 3 });
            try
            {
                TokenStepSession session = built.Session;
                IReadOnlyList<StepCandidate> byId = session.SearchCandidates("7");
                Assert(byId.Count > 0 && byId[0].TokenId == 7, "numeric query returns the exact token id first");
                Assert(byId.Count(candidate => candidate.TokenId == 7) == 1, "exact id is not duplicated by the text scan");

                IReadOnlyList<StepCandidate> byText = session.SearchCandidates("H");
                Assert(byText.Count == 1 && byText[0].TokenId == 7, "text search is case-insensitive");

                IReadOnlyList<StepCandidate> beyondTopK = session.SearchCandidates("z");
                Assert(beyondTopK.Count == 1 && beyondTopK[0].TokenId == 25,
                    "search reaches tokens outside the exposed top-K");
                Assert(session.SearchCandidates("z", limit: 1).Count == 1, "limit caps the result count");
                Assert(session.SearchCandidates("ab").Count == 0, "multi-character text never matches a single token");

                AssertThrows<ArgumentException>(() => session.SearchCandidates("  "), "blank query rejected");
                AssertThrows<ArgumentOutOfRangeException>(() => session.SearchCandidates("a", 0), "zero limit rejected");
            }
            finally
            {
                built.Session.Dispose();
            }
        }

        private static void TestForkIsolation()
        {
            var built = BuildSession("ab", new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 77 });
            try
            {
                TokenStepSession session = built.Session;
                KvBlockPool pool = built.Pool;
                TokenStepBranch root = session.ActiveBranch;
                session.Commit(5);
                TokenStepResult rootSecond = session.Commit(6);
                AssertEqual(rootSecond.Text, "fg", "root committed text");
                int freeBeforeFork = pool.FreeCount;
                int sharedBlock = root.Decoder.Sequence!.Table[0];

                TokenStepBranch fork = session.ForkActiveBranch(activate: true);
                AssertEqual(fork.Id, 1, "fork id");
                AssertEqual(fork.ParentBranchId, 0, "fork parent");
                AssertEqual(fork.ForkGeneratedCount, 2, "fork inherited count");
                Assert(ReferenceEquals(session.ActiveBranch, fork), "fork activated");
                AssertEqual(session.Branches.Count, 2, "two live branches");
                Assert(fork.GeneratedTokens.SequenceEqual(new[] { 5, 6 }), "fork copied history");
                AssertEqual(fork.Text, "fg", "fork copied text");
                AssertEqual(pool.FreeCount, freeBeforeFork, "fork allocates no blocks");
                AssertEqual(pool.RefCount(sharedBlock), 2, "fork shares the prefix block");
                AssertDistributionLogits(fork.CurrentDistribution!, built.Weights, new[] { 0, 1, 5, 6 }, "fork inherits logits");

                TokenStepResult forkStep = session.Commit(7);
                AssertEqual(forkStep.Text, "fgh", "fork diverged text");
                AssertEqual(forkStep.GeneratedTokenCount, 3, "fork count");
                AssertEqual(pool.FreeCount, freeBeforeFork - 1, "fork copy-on-write takes one block");
                AssertEqual(pool.RefCount(sharedBlock), 1, "root keeps the original prefix block after copy-on-write");
                AssertDistributionLogits(forkStep.NextDistribution!, built.Weights, new[] { 0, 1, 5, 6, 7 }, "fork replay");

                session.ActivateBranch(root);
                Assert(ReferenceEquals(session.ActiveBranch, root), "root reactivated");
                Assert(root.GeneratedTokens.SequenceEqual(new[] { 5, 6 }), "root history unchanged");
                AssertEqual(root.Text, "fg", "root text unchanged");
                AssertDistributionLogits(root.CurrentDistribution!, built.Weights, new[] { 0, 1, 5, 6 }, "root replay");
                TokenStepResult rootStep = session.Commit(9);
                AssertEqual(rootStep.Text, "fgj", "root diverged text");
                Assert(fork.GeneratedTokens.SequenceEqual(new[] { 5, 6, 7 }), "fork history remains isolated");
                AssertEqual(fork.Text, "fgh", "fork text remains isolated");
                AssertDistributionLogits(rootStep.NextDistribution!, built.Weights, new[] { 0, 1, 5, 6, 9 },
                    "root replay after divergence");
                session.ActivateBranch(fork);
                AssertDistributionLogits(fork.CurrentDistribution!, built.Weights, new[] { 0, 1, 5, 6, 7 },
                    "fork replay after root divergence");

                TokenStepBranch hidden = session.ForkActiveBranch(activate: false);
                Assert(ReferenceEquals(session.ActiveBranch, fork), "inactive fork leaves active branch");
                AssertEqual(hidden.Id, 2, "inactive fork id");
                AssertEqual(session.Branches.Count, 3, "inactive fork registered");
                Assert(hidden.GeneratedTokens.SequenceEqual(new[] { 5, 6, 7 }), "inactive fork copied active branch");
                AssertDistributionLogits(hidden.CurrentDistribution!, built.Weights, new[] { 0, 1, 5, 6, 7 },
                    "inactive fork logits");

                session.Dispose();
                AssertEqual(pool.FreeCount, pool.BlockCount, "dispose releases every branch block");
            }
            finally
            {
                built.Session.Dispose();
            }
        }

        private static void TestBranchLimitsAndDiscard()
        {
            var built = BuildSession("ab", new TokenStepOptions { MaxBranches = 2, Temperature = 0.7, Seed = 5 });
            try
            {
                TokenStepSession session = built.Session;
                TokenStepBranch root = session.ActiveBranch;
                TokenStepBranch fork = session.ForkActiveBranch(activate: true);
                AssertEqual(session.Branches.Count, 2, "limit branch count");
                AssertThrows<InvalidOperationException>(() => session.ForkActiveBranch(), "branch limit enforced");
                AssertThrows<InvalidOperationException>(() => session.DiscardBranch(fork), "active branch cannot be discarded");

                session.ActivateBranch(root);
                int block = root.Decoder.Sequence!.Table[0];
                AssertEqual(built.Pool.RefCount(block), 2, "fork shares root block before discard");
                session.DiscardBranch(fork);
                AssertEqual(session.Branches.Count, 1, "discard removes branch");
                Assert(ReferenceEquals(session.ActiveBranch, root), "discard leaves active branch");
                AssertEqual(built.Pool.RefCount(block), 1, "discard releases fork reference");
                AssertThrows<ArgumentException>(() => session.ActivateBranch(fork), "discarded branch cannot activate");
                AssertThrows<ArgumentException>(() => session.DiscardBranch(fork), "double discard rejected");

                TokenStepBranch second = session.ForkActiveBranch(activate: true);
                AssertEqual(second.Id, 2, "branch ids stay monotonic");
                AssertEqual(session.Branches.Count, 2, "new fork allowed after discard");
                session.ActivateBranch(second);
                Assert(ReferenceEquals(session.ActiveBranch, second), "activating current branch is a no-op");
                session.Dispose();
                AssertEqual(built.Pool.FreeCount, built.Pool.BlockCount, "dispose releases blocks after discard/fork");
            }
            finally
            {
                built.Session.Dispose();
            }
        }

        private static void TestStopTokensAndSequences()
        {
            var stopToken = BuildSession("ab", new TokenStepOptions
            {
                Temperature = 0.0, Seed = 1, StopTokens = new[] { 25 }, StopSequences = new[] { "cd" },
            });
            try
            {
                TokenStepSession session = stopToken.Session;
                TokenStepResult ended = session.Commit(25);
                Assert(ended.IsCompleted && ended.StopReason == "stop-token", "stop token completes branch");
                AssertEqual(ended.TokenId, 25, "stop token id reported");
                AssertEqual(ended.GeneratedTokenCount, 0, "stop token not recorded");
                AssertEqual(ended.Text, string.Empty, "stop token not appended to text");
                Assert(ended.NextDistribution is null, "stop token has no next distribution");
                Assert(session.ActiveBranch.IsCompleted && session.ActiveBranch.StopReason == "stop-token",
                    "branch completed on stop token");
                Assert(session.ActiveBranch.CurrentDistribution is null, "completed branch clears distribution");
                AssertThrows<InvalidOperationException>(() => session.Commit(0), "completed branch rejects commit");
                AssertThrows<InvalidOperationException>(() => session.SampleAndCommit(), "completed branch rejects sample");
                AssertThrows<InvalidOperationException>(() => session.ForkActiveBranch(), "completed branch rejects fork");
            }
            finally
            {
                stopToken.Session.Dispose();
            }

            var stopSequence = BuildSession("ab", new TokenStepOptions
            {
                Temperature = 0.0, Seed = 1, StopSequences = new[] { "cd" },
            });
            try
            {
                TokenStepSession session = stopSequence.Session;
                TokenStepResult first = session.Commit(ToToken('c'));
                Assert(!first.IsCompleted && first.Text == "c" && first.NextDistribution is not null,
                    "partial stop sequence stays open");
                TokenStepResult second = session.Commit(ToToken('d'));
                Assert(second.IsCompleted && second.StopReason == "stop-sequence", "stop sequence completes branch");
                AssertEqual(second.GeneratedTokenCount, 2, "stop-sequence token recorded like Direct Prompt");
                AssertEqual(second.Text, string.Empty, "stop sequence truncated text");
                Assert(second.NextDistribution is null, "stop sequence has no next distribution");
                Assert(session.ActiveBranch.GeneratedTokens.SequenceEqual(new[] { ToToken('c'), ToToken('d') }),
                    "stop sequence generated tokens kept");
                AssertThrows<InvalidOperationException>(() => session.Commit(0), "stop sequence branch completed");
            }
            finally
            {
                stopSequence.Session.Dispose();
            }
        }

        private static void TestGateAndRepetition()
        {
            var gated = BuildSession("ab", new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 3 });
            try
            {
                TokenStepSession session = gated.Session;
                session.Commit(ToToken('b'));
                session.Commit(ToToken('a'));
                StepDistribution beforeDistribution = session.ActiveBranch.CurrentDistribution!;
                int[] beforeTokens = session.ActiveBranch.GeneratedTokens.ToArray();
                AssertThrows<OutputBlockedException>(() => session.Commit(ToToken('d')), "gate blocks forbidden token");
                AssertEqual(session.ActiveBranch.Text, "ba", "blocked token not appended");
                Assert(session.ActiveBranch.GeneratedTokens.SequenceEqual(beforeTokens), "blocked token not recorded");
                Assert(ReferenceEquals(session.ActiveBranch.CurrentDistribution, beforeDistribution),
                    "blocked token leaves current distribution");
                TokenStepResult allowed = session.Commit(ToToken('c'));
                AssertEqual(allowed.Text, "bac", "allowed token after block appends");
                Assert(!allowed.IsCompleted && allowed.NextDistribution is not null, "branch remains open after allowed token");
            }
            finally
            {
                gated.Session.Dispose();
            }

            ModelConfig longShape =
                new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 128);
            DecoderWeights longWeights = DecoderWeights.Random(longShape, new Random(103));
            KvBlockPool pool = new KvBlockPool(longShape, KvMode.Fp32, 8, 16);
            var decoder = new Decoder(longWeights, new PagedKvSequence(pool), blocks: 2);
            var repeating = new TokenStepSession(decoder, Tokenizer, "ab", DefaultGate,
                new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 5 });
            try
            {
                for (int step = 0; step < 63; step++)
                {
                    TokenStepResult open = repeating.Commit(step % 4);
                    Assert(!open.IsCompleted && open.StopReason is null, $"periodic prefix step {step} stays open");
                }
                TokenStepResult last = repeating.Commit(63 % 4);
                Assert(last.IsCompleted && last.StopReason == "repetition", "repetition guard completes on 64th periodic token");
                AssertEqual(last.GeneratedTokenCount, 64, "repetition token recorded");
                AssertEqual(last.Text.Length, 64, "repetition text retained");
                Assert(last.NextDistribution is null && repeating.ActiveBranch.CurrentDistribution is null,
                    "repetition leaves no next distribution");
                AssertThrows<InvalidOperationException>(() => repeating.Commit(0), "repetition branch rejects further tokens");
            }
            finally
            {
                repeating.Dispose();
            }
            AssertEqual(pool.FreeCount, pool.BlockCount, "repetition session dispose frees blocks");
        }

        private static void TestContextAndCapacity()
        {
            ModelConfig shortShape =
                new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 8);
            DecoderWeights shortWeights = DecoderWeights.Random(shortShape, new Random(104));
            KvBlockPool shortPool = new KvBlockPool(shortShape, KvMode.Fp32, 4, 2);
            var shortDecoder = new Decoder(shortWeights, new PagedKvSequence(shortPool), blocks: 2);
            var full = new TokenStepSession(shortDecoder, Tokenizer, "ab", DefaultGate,
                new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 6 });
            try
            {
                for (int step = 0; step < 6; step++)
                {
                    TokenStepResult open = full.Commit(step);
                    Assert(!open.IsCompleted && open.NextDistribution is not null, $"context step {step} stays open");
                }
                TokenStepResult last = full.Commit(6);
                Assert(last.IsCompleted && last.StopReason == "context-full", "context full completes branch");
                AssertEqual(last.GeneratedTokenCount, 7, "context-full token recorded");
                AssertEqual(last.Text, "abcdefg", "context-full text includes final token");
                Assert(last.NextDistribution is null && full.ActiveBranch.CurrentDistribution is null,
                    "context-full branch clears distribution");
                AssertThrows<InvalidOperationException>(() => full.Commit(0), "context-full branch rejects further commits");
            }
            finally
            {
                full.Dispose();
            }
            AssertEqual(shortPool.FreeCount, shortPool.BlockCount, "context-full dispose frees all blocks");

            ModelConfig capacityShape =
                new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 50, MaxSeq: 16);
            DecoderWeights capacityWeights = DecoderWeights.Random(capacityShape, new Random(105));
            KvBlockPool tightPool = new KvBlockPool(capacityShape, KvMode.Fp32, 4, 3);
            var rootDecoder = new Decoder(capacityWeights, new PagedKvSequence(tightPool), blocks: 2);
            var session = new TokenStepSession(rootDecoder, Tokenizer, "ab", DefaultGate,
                new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 7 });
            try
            {
                TokenStepBranch root = session.ActiveBranch;
                TokenStepBranch fork = session.ForkActiveBranch(activate: true);
                Assert(fork.GeneratedTokens.Count == 0, "fork starts empty on fresh root");
                // Fork writes position 2 in the shared block: copy-on-write takes one new block (free 2 -> 1).
                session.Commit(4);
                session.Commit(5);
                AssertEqual(tightPool.FreeCount, 1, "first fork write copies the shared block");
                session.ActivateBranch(root);
                // Root still owns its original block; positions 2,3 fit in it, position 4 allocates the last free block (free 1 -> 0).
                session.Commit(6);
                session.Commit(7);
                session.Commit(8);
                AssertEqual(tightPool.FreeCount, 0, "root and fork now hold every pool block");
                session.ActivateBranch(fork);
                StepDistribution beforeDistribution = fork.CurrentDistribution!;
                int[] beforeTokens = fork.GeneratedTokens.ToArray();
                AssertThrows<TokenStepCapacityException>(() => session.Commit(0), "pool exhaustion reported before mutation");
                Assert(fork.GeneratedTokens.SequenceEqual(beforeTokens), "capacity failure leaves fork history unchanged");
                Assert(ReferenceEquals(fork.CurrentDistribution, beforeDistribution),
                    "capacity failure leaves fork distribution unchanged");
                AssertEqual(fork.Text, "ef", "capacity failure leaves fork text unchanged");

                session.ActivateBranch(root);
                session.DiscardBranch(fork);
                AssertEqual(tightPool.FreeCount, 1, "discarding the fork frees its block");
                TokenStepResult after = session.Commit(9);
                Assert(!after.IsCompleted && after.NextDistribution is not null, "root advances after discard frees capacity");
                Assert(session.ActiveBranch.GeneratedTokens.SequenceEqual(new[] { 6, 7, 8, 9 }),
                    "root history after continued commit");
                AssertEqual(after.Text, "ghij", "root text after continued commit");
            }
            finally
            {
                session.Dispose();
            }
            AssertEqual(tightPool.FreeCount, tightPool.BlockCount, "capacity test dispose frees all blocks");
        }

        private static void TestDisposeAndValidation()
        {
            var built = BuildSession("ab", new TokenStepOptions { Temperature = 0.7, TopP = 0.8, TopK = 4, Seed = 9 });
            TokenStepSession disposed = built.Session;
            disposed.Commit(0);
            disposed.Dispose();
            AssertEqual(built.Pool.FreeCount, built.Pool.BlockCount, "dispose releases blocks");
            disposed.Dispose();
            AssertThrows<ObjectDisposedException>(() => disposed.SampleAndCommit(), "disposed sample rejected");
            AssertThrows<ObjectDisposedException>(() => disposed.Commit(0), "disposed commit rejected");
            AssertThrows<ObjectDisposedException>(() => disposed.ForkActiveBranch(), "disposed fork rejected");
            AssertThrows<ObjectDisposedException>(() => disposed.ConfigureSampling(0.5, 0.5, 2), "disposed configure rejected");
            AssertThrows<ObjectDisposedException>(() => { _ = disposed.ActiveBranch; }, "disposed active branch rejected");
            AssertThrows<ObjectDisposedException>(() => { _ = disposed.Branches; }, "disposed branches rejected");

            var contiguous = new Decoder(SmallWeights, KvMode.Fp32);
            AssertThrows<InvalidOperationException>(() => contiguous.Fork(), "contiguous decoder cannot fork");
            AssertThrows<ArgumentException>(() => new TokenStepSession(contiguous, Tokenizer, "ab", DefaultGate),
                "contiguous decoder rejected by session");

            var nullPool = new KvBlockPool(SmallShape, KvMode.Fp32, 8, 8);
            var paged = new Decoder(SmallWeights, new PagedKvSequence(nullPool), blocks: 2);
            AssertThrows<ArgumentException>(() => new TokenStepSession(paged, Tokenizer, "   ", DefaultGate),
                "blank prompt rejected");
            AssertThrows<ArgumentNullException>(() => new TokenStepSession(paged, null!, "ab", DefaultGate),
                "null tokenizer rejected");
            AssertThrows<ArgumentNullException>(() => new TokenStepSession(paged, Tokenizer, "ab", null!),
                "null gate rejected");
            AssertThrows<InvalidOperationException>(() => new TokenStepSession(paged, new EmptyTokenizer(), "ab", DefaultGate),
                "empty encoded prompt rejected");
            AssertThrows<ArgumentException>(() => new TokenStepSession(paged, Tokenizer, new string('a', 65), DefaultGate),
                "prompt longer than context rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                new TokenStepSession(paged, Tokenizer, "ab", DefaultGate, new TokenStepOptions { Temperature = -1.0 }),
                "negative temperature option rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                new TokenStepSession(paged, Tokenizer, "ab", DefaultGate, new TokenStepOptions { TopP = 0.0 }),
                "zero topP option rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                new TokenStepSession(paged, Tokenizer, "ab", DefaultGate, new TokenStepOptions { TopK = 0 }),
                "zero topK option rejected");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                new TokenStepSession(paged, Tokenizer, "ab", DefaultGate, new TokenStepOptions { MaxBranches = 0 }),
                "zero max branches option rejected");
            AssertThrows<ArgumentException>(() =>
                new TokenStepSession(paged, Tokenizer, "ab", DefaultGate, new TokenStepOptions { GatePath = "  " }),
                "blank gate path rejected");
            AssertEqual(nullPool.FreeCount, nullPool.BlockCount, "failed constructor attempts leave the pool clean");

            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var cancelPool = new KvBlockPool(SmallShape, KvMode.Fp32, 8, 8);
            var cancelDecoder = new Decoder(SmallWeights, new PagedKvSequence(cancelPool), blocks: 2);
            AssertThrows<OperationCanceledException>(() =>
                new TokenStepSession(cancelDecoder, Tokenizer, "ab", DefaultGate, cancellationToken: canceled.Token),
                "canceled prefill rejected");
            AssertEqual(cancelPool.FreeCount, cancelPool.BlockCount, "canceled prefill releases blocks");

            KvBlockPool tinyPool = new KvBlockPool(SmallShape, KvMode.Fp32, 8, 1);
            var tinyDecoder = new Decoder(SmallWeights, new PagedKvSequence(tinyPool), blocks: 2);
            AssertThrows<TokenStepCapacityException>(() =>
                new TokenStepSession(tinyDecoder, Tokenizer, new string('a', 10), DefaultGate),
                "prompt needing more blocks than the pool reports capacity");
            AssertEqual(tinyPool.FreeCount, tinyPool.BlockCount, "failed prefill capacity check releases blocks");
        }
    }
}
