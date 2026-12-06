using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    // C3 (A1.2 weight file), C1 (LongRoPE and attention factor), C4 (synthetic and production tokenizer checks).
    internal static class WeightFileTests
    {
        public static void RunAll()
        {
            Run("A1.2 weight file: write and read back gives bit-identical logits and provenance", TestWeightRoundTrip);
            Run("A1.2 weight file: corrupt, truncated, and mismatched files are refused", TestWeightCorruption);
            Run("A1.2 weight file: header fields that do not match the shape are refused", TestWeightHeaderValidation);
            Run("A1.2 header-only reader: matches a full read and rejects corrupt files", TestHeaderReader);
            Run("A1.2 model load: reports monotonic 0-100% progress", TestWeightReadProgress);
            Run("LongRoPE: unit factors and unit attention factor reproduce plain RoPE; factors change the output", TestLongRope);
            Run("Byte-level tokenizer: merges, specials, byte fallback, and round trips", TestTokenizer);
            Run("Byte-level tokenizer: single-token decode handles printable, spaced, special, and raw byte tokens", TestDecodeSingleToken);
            Run("Phi-4 tokenizer matches 107 Hugging Face golden ID vectors (C4)", TestProductionTokenizerGoldens);
            Run("LoRA adapter (C11): zero adapter is exact, non-zero changes output, detach restores the base", TestAdapterEffects);
            Run("LoRA adapter (C11): bound to the base checksum, corrupt files and wrong shapes refused", TestAdapterBinding);
        }

        private static ModelConfig SmallShape(int rotary = 8) =>
            new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 300, MaxSeq: 32, RotaryDims: rotary);

        private static VocabData SmallVocab(int vocab)
        {
            var tokens = new List<string>();
            for (int b = 0; b < 256; b++) tokens.Add(ByteLevelTokenizer.ByteToken((byte)b));
            var merges = new List<(string, string)> { ("h", "e"), ("l", "l"), ("he", "ll"), ("hell", "o") };
            tokens.Add("he"); tokens.Add("ll"); tokens.Add("hell"); tokens.Add("hello");
            tokens.Add("<|endoftext|>");
            while (tokens.Count < vocab) tokens.Add("<extra" + tokens.Count + ">");
            return new VocabData(tokens, merges, bos: -1, eos: tokens.IndexOf("<|endoftext|>"), pad: -1, unk: -1);
        }

        private static DecoderWeights SmallWeights(int seed, ModelConfig cfg)
        {
            DecoderWeights w = DecoderWeights.Random(cfg, new Random(seed));
            w.Rope = new RopeSpec(Enumerable.Repeat(1.25f, cfg.EffectiveRotaryDims / 2).ToArray(), 1.19);
            w.RmsEpsilon = 1e-5f;
            return w;
        }

        private static string TempPath(string name) =>
            Path.Combine(Path.GetTempPath(), "a12-" + Guid.NewGuid().ToString("N") + "-" + name);

        private static float[] Logits(DecoderWeights w, int steps = 5)
        {
            var d = new Decoder(w, KvMode.Fp32);
            float[] last = Array.Empty<float>();
            for (int t = 0; t < steps; t++) last = (float[])d.Forward(t * 7 % w.Config.Vocab, t).Clone();
            return last;
        }

        private static void TestWeightRoundTrip()
        {
            ModelConfig cfg = SmallShape();
            DecoderWeights w = SmallWeights(41, cfg);
            string path = TempPath("rt.a12");
            try
            {
                var source = new WeightSource("test.gguf", new string('a', 64), "MIT", "unit test");
                WeightFile.Write(path, w, SmallVocab(cfg.Vocab), source);
                WeightModel m = WeightFile.Read(path, expectedSha256: null);
                float[] before = Logits(w), after = Logits(m.Weights);
                Assert(before.Length == after.Length, "same vocabulary size");
                for (int i = 0; i < before.Length; i++)
                    Assert(BitConverter.SingleToInt32Bits(before[i]) == BitConverter.SingleToInt32Bits(after[i]), $"logit {i} differs after round trip");
                AssertEqual(m.Weights.RmsEpsilon, 1e-5, "epsilon is stored", 1e-12);
                Assert(m.Weights.Rope.LongFactors!.Length == cfg.EffectiveRotaryDims / 2, "LongRoPE factors are stored");
                AssertEqual(m.Weights.Rope.AttentionFactor, 1.19, "attention factor is stored", 1e-12);
                Assert(m.Source.License == "MIT" && m.Source.Sha256 == new string('a', 64), "provenance is stored");
                Assert(m.Vocab.Tokens.Count == cfg.Vocab && m.Vocab.Merges.Count == 4, "vocabulary and merges are stored");
                Assert(m.FileSha256.Length == 64, "file checksum is reported");
                WeightModel pinned = WeightFile.Read(path, m.FileSha256);
                Assert(pinned.FileSha256 == m.FileSha256, "expected checksum is accepted when it matches");
                AssertThrows<InvalidDataException>(() => WeightFile.Read(path, new string('0', 64)), "wrong expected checksum refused");
            }
            finally { File.Delete(path); }
        }

        private static void TestWeightReadProgress()
        {
            ModelConfig cfg = SmallShape();
            string path = TempPath("progress.a12");
            try
            {
                WeightFile.Write(path, SmallWeights(43, cfg), SmallVocab(cfg.Vocab),
                    new WeightSource("t", new string('c', 64), "MIT", "x"));
                List<A12ModelLoadProgress> samples = new List<A12ModelLoadProgress>();
                WeightModel model = WeightFile.Read(path, expectedSha256: null,
                    new RecordingProgress<A12ModelLoadProgress>(samples));
                Assert(model.Weights.Config.Vocab == cfg.Vocab, "progress load should return the model");
                Assert(samples.Count >= 3, "model load should emit start, tensor, and completion samples");
                int last = -1;
                foreach (A12ModelLoadProgress sample in samples)
                {
                    Assert(sample.Percent >= last, "model-load progress must never move backwards");
                    Assert(sample.Percent >= 0 && sample.Percent <= 100, "model-load progress must stay in [0, 100]");
                    last = sample.Percent;
                }
                Assert(last == 100, "weight-file loading should finish at 100%.");
            }
            finally { File.Delete(path); }
        }

        private sealed class RecordingProgress<T> : IProgress<T>
        {
            private readonly List<T> values;

            internal RecordingProgress(List<T> values) => this.values = values;

            public void Report(T value) => values.Add(value);
        }

        private static void TestWeightCorruption()
        {
            ModelConfig cfg = SmallShape();
            string good = TempPath("good.a12");
            try
            {
                WeightFile.Write(good, SmallWeights(42, cfg), SmallVocab(cfg.Vocab), new WeightSource("t", new string('b', 64), "MIT", "x"));
                byte[] bytes = File.ReadAllBytes(good);

                string bad = TempPath("bad.a12");
                try
                {
                    byte[] flipped = (byte[])bytes.Clone();
                    flipped[flipped.Length / 2] ^= 0x01;
                    File.WriteAllBytes(bad, flipped);
                    AssertThrows<InvalidDataException>(() => WeightFile.Read(bad), "one flipped bit fails the checksum");

                    byte[] truncated = bytes.AsSpan(0, bytes.Length - 1000).ToArray();
                    File.WriteAllBytes(bad, truncated);
                    AssertThrows<InvalidDataException>(() => WeightFile.Read(bad), "truncated file refused");

                    byte[] magic = (byte[])bytes.Clone();
                    magic[0] = (byte)'X';
                    File.WriteAllBytes(bad, Rechecksum(magic));
                    AssertThrows<InvalidDataException>(() => WeightFile.Read(bad), "bad magic refused (checksum valid)");

                    byte[] version = (byte[])bytes.Clone();
                    version[8] = 9;
                    File.WriteAllBytes(bad, Rechecksum(version));
                    AssertThrows<InvalidDataException>(() => WeightFile.Read(bad), "unknown version refused (checksum valid)");

                    byte[] tail = (byte[])bytes.Clone();
                    tail[tail.Length - 40] ^= 0x10;   // inside tensor data
                    File.WriteAllBytes(bad, Rechecksum(tail));
                    WeightModel ok = WeightFile.Read(bad);   // valid checksum, different weight value: still a valid file
                    Assert(ok.Weights.Config.Vocab == cfg.Vocab, "a valid-checksum file with changed data still loads");
                }
                finally { File.Delete(bad); }
            }
            finally { File.Delete(good); }
        }

        // Replaces the trailing checksum so only the intended edit is detected by the parser, not the hash.
        private static byte[] Rechecksum(byte[] bytes)
        {
            byte[] body = bytes.AsSpan(0, bytes.Length - 32).ToArray();
            byte[] hash = System.Security.Cryptography.SHA256.HashData(body);
            byte[] result = new byte[bytes.Length];
            Array.Copy(body, result, body.Length);
            Array.Copy(hash, 0, result, body.Length, 32);
            return result;
        }

        private static void TestWeightHeaderValidation()
        {
            ModelConfig cfg = SmallShape();
            string path = TempPath("hdr.a12");
            try
            {
                WeightFile.Write(path, SmallWeights(43, cfg), SmallVocab(cfg.Vocab), new WeightSource("t", new string('c', 64), "MIT", "x"));
                byte[] bytes = File.ReadAllBytes(path);
                string json = System.Text.Encoding.UTF8.GetString(bytes, 16, (int)BitConverter.ToUInt32(bytes, 12));
                string mangled = json.Replace($"\"groupSize\":{QMat.GroupSize}", $"\"groupSize\":{QMat.GroupSize * 2}");
                Assert(mangled != json, "test edit applied");
                byte[] edited = BuildWithHeader(bytes, mangled);
                File.WriteAllBytes(path, Rechecksum(edited));
                AssertThrows<InvalidDataException>(() => WeightFile.Read(path), "wrong group size refused");

                mangled = json.Replace("\"hidden\":128", "\"hidden\":256");
                File.WriteAllBytes(path, Rechecksum(BuildWithHeader(bytes, mangled)));
                AssertThrows<InvalidDataException>(() => WeightFile.Read(path), "shape that does not match the table refused");

                mangled = System.Text.RegularExpressions.Regex.Replace(json, "\"rmsEpsilon\":[^,}]*", "\"rmsEpsilon\":0.5");
                Assert(mangled != json, "epsilon edit applied");
                File.WriteAllBytes(path, Rechecksum(BuildWithHeader(bytes, mangled)));
                AssertThrows<InvalidDataException>(() => WeightFile.Read(path), "out-of-range epsilon refused");
            }
            finally { File.Delete(path); }
        }

        private static void TestHeaderReader()
        {
            ModelConfig cfg = SmallShape();
            string path = TempPath("hdrread.a12");
            try
            {
                var source = new WeightSource("test.gguf", new string('a', 64), "MIT", "unit test");
                WeightFile.Write(path, SmallWeights(45, cfg), SmallVocab(cfg.Vocab), source);
                WeightModel full = WeightFile.Read(path);
                var (config, vocab, provenance, tensors, sha) = WeightFile.ReadHeaderAndVocab(path);
                Assert(config.Hidden == cfg.Hidden && config.Layers == cfg.Layers && config.Vocab == cfg.Vocab, "header-only config matches the written shape");
                Assert(vocab.Tokens.SequenceEqual(full.Vocab.Tokens), "header-only tokens match a full read");
                Assert(vocab.Merges.Count == full.Vocab.Merges.Count, "header-only merges match a full read");
                Assert(provenance.License == "MIT" && provenance.Sha256 == new string('a', 64), "header-only provenance matches");
                Assert(sha == full.FileSha256, "header-only file checksum matches a full read");
                Assert(tensors.Count == 9 * cfg.Layers + 2, "one summary per tensor");
                Assert(tensors[0].Name == "blk.0.attn_q" && tensors[0].Rows == cfg.Hidden && tensors[0].Cols == cfg.Hidden, "first tensor summary matches the plan");
                Assert(tensors[^1].Name == "output_norm" && tensors[^1].Kind == "f32" && tensors[^1].Count == cfg.Hidden, "final tensor summary matches the plan");
                for (int i = 1; i < tensors.Count; i++)
                    Assert(tensors[i].Offset == tensors[i - 1].Offset + tensors[i - 1].Bytes, $"tensor {i} offset is contiguous");
                Assert(tensors[^1].Offset + tensors[^1].Bytes == new FileInfo(path).Length - 32, "tensor table spans the data section");
                var pinned = WeightFile.ReadHeaderAndVocab(path, full.FileSha256);
                Assert(pinned.FileSha256 == full.FileSha256, "expected checksum is accepted when it matches");
                AssertThrows<InvalidDataException>(() => WeightFile.ReadHeaderAndVocab(path, new string('0', 64)), "wrong expected checksum refused");
                AssertThrows<InvalidDataException>(() => WeightFile.ReadHeaderAndVocab(path + ".missing"), "missing file refused");

                byte[] corrupted = File.ReadAllBytes(path);
                corrupted[corrupted.Length / 2] ^= 0x01;
                File.WriteAllBytes(path, corrupted);
                AssertThrows<InvalidDataException>(() => WeightFile.ReadHeaderAndVocab(path), "corrupt checksum refused");
            }
            finally { File.Delete(path); }
        }

        private static void TestDecodeSingleToken()
        {
            VocabData v = SmallVocab(300);
            var tk = new ByteLevelTokenizer(v);
            int hello = tk.Encode("hello")[0];
            Assert(tk.RawToken(hello) == "hello" && tk.DecodeSingleToken(hello) == "hello", "printable token round trips");
            Assert(tk.RawToken(32) == ByteLevelTokenizer.ByteToken(32), "raw token keeps the byte-unicode key");
            Assert(tk.DecodeSingleToken(32) == " ", "space byte token decodes to a space");
            Assert(tk.DecodeSingleToken(v.Eos) == "<|endoftext|>", "special token decodes as text");
            string hex = tk.DecodeSingleToken(0xE2);
            Assert(hex.StartsWith("<0xE2", StringComparison.Ordinal) && hex.EndsWith(">", StringComparison.Ordinal), "partial UTF-8 byte token falls back to byte hex");
            AssertThrows<ArgumentOutOfRangeException>(() => tk.DecodeSingleToken(v.Tokens.Count), "out-of-range id refused");
            AssertThrows<ArgumentOutOfRangeException>(() => tk.RawToken(-1), "negative id refused");
        }

        // Rebuilds a file with a different header of the same framing. Offsets are not adjusted, so the table check
        // (or the shape check) must catch the change.
        private static byte[] BuildWithHeader(byte[] original, string newJson)
        {
            int oldLen = (int)BitConverter.ToUInt32(original, 12);
            byte[] json = System.Text.Encoding.UTF8.GetBytes(newJson);
            var ms = new MemoryStream();
            ms.Write(original, 0, 12);
            ms.Write(BitConverter.GetBytes((uint)json.Length));
            ms.Write(json);
            ms.Write(original, 16 + oldLen, original.Length - 16 - oldLen);
            return ms.ToArray();
        }

        private static void TestLongRope()
        {
            ModelConfig cfg = SmallShape(rotary: 8);
            DecoderWeights plain = DecoderWeights.Random(cfg, new Random(44));
            DecoderWeights unit = DecoderWeights.Random(cfg, new Random(44));
            unit.Rope = new RopeSpec(Enumerable.Repeat(1f, 4).ToArray(), 1.0);
            float[] a = Logits(plain), b = Logits(unit);
            for (int i = 0; i < a.Length; i++)
                Assert(BitConverter.SingleToInt32Bits(a[i]) == BitConverter.SingleToInt32Bits(b[i]), $"unit factors must equal plain RoPE at logit {i}");

            DecoderWeights scaled = DecoderWeights.Random(cfg, new Random(44));
            scaled.Rope = new RopeSpec(new float[] { 2f, 2f, 2f, 2f }, 1.19);
            float[] c = Logits(scaled);
            bool differs = false;
            for (int i = 0; i < a.Length; i++) if (a[i] != c[i]) differs = true;
            Assert(differs, "LongRoPE factors and attention factor must change the logits");

            AssertThrows<ArgumentException>(() => new RopeSpec(new float[] { 1f, 1f }, 1.0).Validate(cfg), "factor count must match rotated pairs");
            AssertThrows<ArgumentException>(() => new RopeSpec(new float[] { 0f, 1f, 1f, 1f }, 1.0), "zero factor refused");
        }

        private static void TestTokenizer()
        {
            VocabData v = SmallVocab(300);
            var tk = new ByteLevelTokenizer(v);
            int[] hello = tk.Encode("hello");
            Assert(hello.Length == 1 && v.Tokens[hello[0]] == "hello", "merges combine hello into one token");
            Assert(tk.Decode(hello) == "hello", "single merged token decodes");
            int[] mixed = tk.Encode("hello, <|endoftext|>x");
            Assert(mixed.Contains(v.Eos), "special token inside text maps to its id");
            Assert(tk.Decode(mixed) == "hello, <|endoftext|>x", "special text round trips");
            string unicode = "héllo 世界 🙂";
            Assert(tk.Decode(tk.Encode(unicode)) == unicode, "bytes outside the merges round trip");
            Assert(tk.Encode("").Length == 0, "empty text encodes to nothing");
            AssertThrows<ArgumentOutOfRangeException>(() => tk.Decode(new[] { 99999 }), "out-of-range id refused");
            var bytesOnly = Enumerable.Range(0, 256).Select(b => ByteLevelTokenizer.ByteToken((byte)b)).ToList();
            AssertThrows<ArgumentException>(() => new ByteLevelTokenizer(new VocabData(bytesOnly,
                new List<(string, string)> { ("h", "e"), ("h", "e") }, -1, -1, -1, -1)), "repeated merge pair refused");
        }

        private static void TestProductionTokenizerGoldens()
        {
            const string sourceSha256 = "58f7fb0c1ba81a477d2dea7f7f0aeb45ca914837558d9dfa48212688e553b90b";
            string vocabPath = Path.Combine(AppContext.BaseDirectory, "phi4-tokenizer-vocab.json.gz");
            string goldenPath = Path.Combine(AppContext.BaseDirectory, "phi4-tokenizer-golden.json");

            using FileStream vocabFile = File.OpenRead(vocabPath);
            using GZipStream vocabGzip = new GZipStream(vocabFile, CompressionMode.Decompress);
            using JsonDocument vocabDocument = JsonDocument.Parse(vocabGzip);
            JsonElement vocabRoot = vocabDocument.RootElement;
            Assert(vocabRoot.GetProperty("sourceSha256").GetString() == sourceSha256,
                "Tokenizer fixture must come from the pinned local BF16 GGUF.");
            Assert(vocabRoot.GetProperty("ggufPreTokenizer").GetString() == "gpt-4o",
                "Tokenizer fixture records the production pre-tokenizer.");

            string[] tokens = vocabRoot.GetProperty("tokens").EnumerateArray().Select(token => token.GetString()!).ToArray();
            var merges = vocabRoot.GetProperty("merges").EnumerateArray().Select(merge =>
            {
                string text = merge.GetString()!;
                int split = text.IndexOf(' ');
                Assert(split > 0 && split == text.LastIndexOf(' ') && split < text.Length - 1,
                    "Each production merge contains exactly two tokens.");
                return (text[..split], text[(split + 1)..]);
            }).ToArray();
            Assert(tokens.Length == 200_064 && merges.Length == 199_742,
                $"Production tokenizer shape must match the model (got {tokens.Length} tokens and {merges.Length} merges).");
            var vocab = new VocabData(tokens, merges, vocabRoot.GetProperty("bos").GetInt32(),
                vocabRoot.GetProperty("eos").GetInt32(), vocabRoot.GetProperty("pad").GetInt32(),
                vocabRoot.GetProperty("unk").GetInt32());
            var tokenizer = new ByteLevelTokenizer(vocab);

            using JsonDocument goldenDocument = JsonDocument.Parse(File.ReadAllBytes(goldenPath));
            JsonElement goldenRoot = goldenDocument.RootElement;
            Assert(goldenRoot.GetProperty("sourceSha256").GetString() == sourceSha256,
                "Golden vectors must match the pinned tokenizer source.");
            Assert(goldenRoot.GetProperty("reference").GetString() ==
                "Hugging Face tokenizers 0.21.1 (Rust BPE, ByteLevel, gpt-4o pre-tokenizer)",
                "Golden vectors record the independent reference implementation.");

            JsonElement.ArrayEnumerator cases = goldenRoot.GetProperty("cases").EnumerateArray();
            int count = 0;
            foreach (JsonElement test in cases)
            {
                string name = test.GetProperty("name").GetString()!;
                string text = test.GetProperty("text").GetString()!;
                int[] expected = test.GetProperty("ids").EnumerateArray().Select(id => id.GetInt32()).ToArray();
                int[] actual = tokenizer.Encode(text);
                Assert(actual.SequenceEqual(expected),
                    $"Production token IDs differ for {name}: expected [{string.Join(',', expected)}], got [{string.Join(',', actual)}].");
                Assert(tokenizer.Decode(actual) == text, $"Production token round-trip failed for {name}.");
                count++;
            }
            Assert(count == 107, $"Expected 107 reference vectors, got {count}.");
        }

        private static string BaseSha() => new string('d', 64);

        private static DecoderWeights BoundWeights(int seed)
        {
            ModelConfig cfg = SmallShape();
            DecoderWeights w = SmallWeights(seed, cfg);
            w.BaseSha256 = BaseSha();
            return w;
        }

        private static LoraAdapter MakeAdapter(ModelConfig cfg, float scale, string sha, int rank = 4)
        {
            var rng = new Random(7);
            var ad = new LoraAdapter(sha, rank, alpha: 8f);
            foreach (LoraAdapter.Kind k in new[] { LoraAdapter.Kind.Q, LoraAdapter.Kind.V, LoraAdapter.Kind.O, LoraAdapter.Kind.Down })
            {
                (int inCols, int outRows) = LoraAdapter.Shape(cfg, k);
                var a = new float[rank * inCols];
                var b = new float[outRows * rank];
                for (int i = 0; i < a.Length; i++) a[i] = (float)(rng.NextDouble() * 2 - 1) * 0.05f;
                for (int i = 0; i < b.Length; i++) b[i] = (float)(rng.NextDouble() * 2 - 1) * scale;
                for (int l = 0; l < cfg.Layers; l++) ad.SetTarget(l, k, a, b);
            }
            return ad;
        }

        private static void TestAdapterEffects()
        {
            ModelConfig cfg = SmallShape();
            DecoderWeights w = BoundWeights(50);
            float[] baseLogits = Logits(w);

            var zeroDecoder = new Decoder(w, KvMode.Fp32);
            zeroDecoder.AttachAdapter(MakeAdapter(cfg, 0f, BaseSha()));
            float[] zero = Array.Empty<float>();
            for (int t = 0; t < 5; t++) zero = (float[])zeroDecoder.Forward(t * 7 % cfg.Vocab, t).Clone();
            for (int i = 0; i < zero.Length; i++)
                Assert(BitConverter.SingleToInt32Bits(zero[i]) == BitConverter.SingleToInt32Bits(baseLogits[i]), $"zero adapter must be exact at logit {i}");

            var d = new Decoder(w, KvMode.Fp32);
            d.AttachAdapter(MakeAdapter(cfg, 0.5f, BaseSha()));
            float[] changed = Array.Empty<float>();
            for (int t = 0; t < 5; t++) changed = (float[])d.Forward(t * 7 % cfg.Vocab, t).Clone();
            bool differs = false;
            for (int i = 0; i < changed.Length; i++) if (changed[i] != baseLogits[i]) differs = true;
            Assert(differs, "a non-zero adapter must change the logits");

            d.DetachAdapter();
            Assert(d.Adapter is null, "detach clears the adapter");
            var fresh = new Decoder(w, KvMode.Fp32);
            float[] back = Array.Empty<float>();
            for (int t = 0; t < 5; t++) back = (float[])fresh.Forward(t * 7 % cfg.Vocab, t).Clone();
            for (int i = 0; i < back.Length; i++)
                Assert(BitConverter.SingleToInt32Bits(back[i]) == BitConverter.SingleToInt32Bits(baseLogits[i]), $"after detach, logits return to the base at {i}");

            var prefill = new Decoder(w, KvMode.Fp32);
            prefill.AttachAdapter(MakeAdapter(cfg, 0.5f, BaseSha()));
            AssertThrows<InvalidOperationException>(() => prefill.Prefill(new[] { 1, 2, 3 }), "prefill refuses while an adapter is attached");
        }

        private static void TestAdapterBinding()
        {
            ModelConfig cfg = SmallShape();
            DecoderWeights w = BoundWeights(51);
            var other = DecoderWeights.Random(cfg, new Random(52));
            AssertThrows<InvalidOperationException>(() => new Decoder(other, KvMode.Fp32).AttachAdapter(MakeAdapter(cfg, 0.1f, BaseSha())),
                "weights without a base checksum refuse adapters");
            AssertThrows<InvalidOperationException>(() => new Decoder(w, KvMode.Fp32).AttachAdapter(MakeAdapter(cfg, 0.1f, new string('e', 64))),
                "adapter bound to another base is refused on attach");

            string path = TempPath("lora.bin");
            try
            {
                MakeAdapter(cfg, 0.1f, BaseSha()).Write(path);
                LoraAdapter ok = LoraAdapter.Read(path, BaseSha(), cfg);
                Assert(ok.TargetCount == cfg.Layers * 4 && ok.Rank == 4, "adapter round trips targets and rank");
                AssertThrows<InvalidDataException>(() => LoraAdapter.Read(path, new string('e', 64), cfg), "wrong base checksum refused on read");

                byte[] bytes = File.ReadAllBytes(path);
                bytes[bytes.Length / 2] ^= 0x01;
                File.WriteAllBytes(path, bytes);
                AssertThrows<InvalidDataException>(() => LoraAdapter.Read(path, BaseSha(), cfg), "corrupt adapter refused");

                MakeAdapter(cfg, 0.1f, BaseSha()).Write(path);
                AssertThrows<ArgumentException>(() => new LoraAdapter(BaseSha(), 4, 8f).SetTarget(0, LoraAdapter.Kind.Q, new float[3], new float[4]),
                    "target sizes that are not whole multiples of the rank are refused");
                var wrongShape = new LoraAdapter(BaseSha(), 4, 8f);
                wrongShape.SetTarget(0, LoraAdapter.Kind.Q, new float[4 * 64], new float[128 * 4]);
                AssertThrows<ArgumentException>(() => wrongShape.Validate(cfg), "target that does not match the model shape refused");
            }
            finally { File.Delete(path); }
        }
    }
}
