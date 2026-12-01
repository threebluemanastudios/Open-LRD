using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning.Inference;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class WeightFileBoundsTests
    {
        internal static void RunAll()
        {
            Run("Weight file: absurd shape values are rejected before planning", AbsurdShapeRejected());
            Run("Weight file: malformed RoPE factors throw InvalidDataException", MalformedRopeRejected());
        }

        private static ModelConfig SmallShape =>
            new ModelConfig(Hidden: 128, Layers: 2, Heads: 8, KvHeads: 2, HeadDim: 16, Ffn: 128, Vocab: 300, MaxSeq: 32, RotaryDims: 8);

        private static string TempPath() => Path.Combine(Path.GetTempPath(), "a12-bounds-" + Guid.NewGuid().ToString("N") + ".a12");

        private static DecoderWeights Weights(ModelConfig cfg) => DecoderWeights.Random(cfg, new Random(221));

        private static VocabData Vocab(int count)
        {
            var tokens = new System.Collections.Generic.List<string>();
            for (int b = 0; b < 256; b++) tokens.Add(ByteLevelTokenizer.ByteToken((byte)b));
            var merges = new System.Collections.Generic.List<(string, string)> { ("h", "e"), ("l", "l"), ("he", "ll") };
            tokens.Add("he"); tokens.Add("ll"); tokens.Add("hell");
            tokens.Add("<|endoftext|>");
            while (tokens.Count < count) tokens.Add("<extra" + tokens.Count + ">");
            return new VocabData(tokens, merges, bos: -1, eos: tokens.IndexOf("<|endoftext|>"), pad: -1, unk: -1);
        }

        private static void WithEditedHeader(Func<string, string> edit, Action<string> check)
        {
            ModelConfig cfg = SmallShape;
            string path = TempPath();
            try
            {
                WeightFile.Write(path, Weights(cfg), Vocab(cfg.Vocab),
                    new WeightSource("t", new string('a', 64), "MIT", "unit test"));
                byte[] bytes = File.ReadAllBytes(path);
                string json = Encoding.UTF8.GetString(bytes, 16, (int)BitConverter.ToUInt32(bytes, 12));
                string changed = edit(json);
                Assert(changed != json, "header edit applied");
                File.WriteAllBytes(path, Rechecksum(BuildWithHeader(bytes, changed)));
                check(path);
            }
            finally { File.Delete(path); }
        }

        private static byte[] BuildWithHeader(byte[] original, string newJson)
        {
            int oldLen = (int)BitConverter.ToUInt32(original, 12);
            byte[] json = Encoding.UTF8.GetBytes(newJson);
            using var stream = new MemoryStream();
            stream.Write(original, 0, 12);
            stream.Write(BitConverter.GetBytes((uint)json.Length));
            stream.Write(json);
            stream.Write(original, 16 + oldLen, original.Length - 16 - oldLen);
            return stream.ToArray();
        }

        private static byte[] Rechecksum(byte[] bytes)
        {
            byte[] body = bytes.AsSpan(0, bytes.Length - 32).ToArray();
            byte[] hash = SHA256.HashData(body);
            byte[] result = new byte[bytes.Length];
            Array.Copy(body, result, body.Length);
            Array.Copy(hash, 0, result, body.Length, 32);
            return result;
        }

        private static Action AbsurdShapeRejected()
        {
            return () =>
            {
                AssertThrows<ArgumentException>(
                    () => new ModelConfig(128, ModelConfig.MaximumLayers + 1, 8, 2, 16, 128, 50, 32).Validate(),
                    "layer counts above the cap are rejected");
                AssertThrows<ArgumentException>(
                    () => new ModelConfig(128, 2, 8, 2, 16, 128, 50, ModelConfig.MaximumMaxSeq + 16).Validate(),
                    "context lengths above the cap are rejected");

                WithEditedHeader(json => json.Replace("\"layers\":2", "\"layers\":100000"),
                    path => AssertThrows<InvalidDataException>(() => WeightFile.Read(path),
                        "an absurd layer count in a weight header fails with InvalidDataException"));
            };
        }

        private static Action MalformedRopeRejected()
        {
            return () =>
            {
                WithEditedHeader(json => json.Replace("\"attentionFactor\":1", "\"attentionFactor\":0"),
                    path => AssertThrows<InvalidDataException>(() => WeightFile.Read(path),
                        "an invalid attention factor fails with InvalidDataException"));
            };
        }
    }
}
