using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelInspector.Inspection;

if (args.Length != 3)
    throw new ArgumentException("Usage: TokenizerConformance <source.gguf> <runtime.a12> <vocab-output.json.gz>");

string ggufPath = args[0];
string a12Path = args[1];
string outputPath = args[2];
GgufHeader gguf = GgufReader.Read(ggufPath, keepStringArrays: true);
string[] tokens = GetStringArray(gguf, "tokenizer.ggml.tokens");
string[] merges = GetStringArray(gguf, "tokenizer.ggml.merges");
string preTokenizer = GetString(gguf, "tokenizer.ggml.pre");
int bos = GetInt(gguf, "tokenizer.ggml.bos_token_id");
int eos = GetInt(gguf, "tokenizer.ggml.eos_token_id");
int pad = GetInt(gguf, "tokenizer.ggml.padding_token_id");
int unk = GetInt(gguf, "tokenizer.ggml.unknown_token_id");

using JsonDocument a12 = ReadA12Header(a12Path);
JsonElement a12Vocab = a12.RootElement.GetProperty("vocab");
string[] a12Tokens = a12Vocab.GetProperty("tokens").EnumerateArray().Select(e => e.GetString()!).ToArray();
string[] a12Merges = a12Vocab.GetProperty("merges").EnumerateArray().Select(e => e.GetString()!).ToArray();
if (!tokens.SequenceEqual(a12Tokens, StringComparer.Ordinal))
    throw new InvalidDataException("A1.2 token order differs from the BF16 GGUF.");
if (!merges.SequenceEqual(a12Merges, StringComparer.Ordinal))
    throw new InvalidDataException("A1.2 merge order differs from the BF16 GGUF.");
if (a12Vocab.GetProperty("bos").GetInt32() != bos || a12Vocab.GetProperty("eos").GetInt32() != eos ||
    a12Vocab.GetProperty("pad").GetInt32() != pad || a12Vocab.GetProperty("unk").GetInt32() != unk)
    throw new InvalidDataException("A1.2 special IDs differ from the BF16 GGUF.");

string sourceSha256 = a12.RootElement.GetProperty("source").GetProperty("sha256").GetString()
    ?? throw new InvalidDataException("A1.2 source hash is missing.");
string actualSourceSha256;
using (FileStream source = File.OpenRead(ggufPath))
    actualSourceSha256 = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
if (!string.Equals(sourceSha256, actualSourceSha256, StringComparison.Ordinal))
    throw new InvalidDataException("A1.2 source hash does not match the BF16 GGUF.");

var output = new
{
    sourceModel = GetString(gguf, "general.base_model.0.name"),
    sourceFile = Path.GetFileName(ggufPath),
    sourceSha256,
    a12File = Path.GetFileName(a12Path),
    ggufPreTokenizer = preTokenizer,
    bos,
    eos,
    pad,
    unk,
    tokens,
    merges,
};

string? parent = Path.GetDirectoryName(Path.GetFullPath(outputPath));
if (parent is not null) Directory.CreateDirectory(parent);
await using FileStream outputFile = File.Create(outputPath);
await using GZipStream gzip = new GZipStream(outputFile, CompressionLevel.Optimal);
await JsonSerializer.SerializeAsync(gzip, output, new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
});
Console.WriteLine($"Verified {tokens.Length:N0} tokens and {merges.Length:N0} merges against {Path.GetFileName(a12Path)}.");
Console.WriteLine($"Source SHA-256: {sourceSha256}; GGUF pre-tokenizer: {preTokenizer}.");
Console.WriteLine($"Wrote {outputPath}.");

static JsonDocument ReadA12Header(string path)
{
    using FileStream stream = File.OpenRead(path);
    using BinaryReader reader = new BinaryReader(stream);
    byte[] magic = reader.ReadBytes(8);
    if (!magic.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes("LRDA12\0\0")))
        throw new InvalidDataException("Not an A1.2 weight file.");
    if (reader.ReadUInt32() != 1) throw new InvalidDataException("Unsupported A1.2 version.");
    uint headerLength = reader.ReadUInt32();
    if (headerLength == 0 || headerLength > 64 * 1024 * 1024 || headerLength > stream.Length - stream.Position)
        throw new InvalidDataException("A1.2 header length is out of range.");
    return JsonDocument.Parse(reader.ReadBytes((int)headerLength));
}

static string[] GetStringArray(GgufHeader header, string key)
{
    if (!header.Metadata.TryGetValue(key, out GgufValue? value) || value.Elements is null)
        throw new InvalidDataException($"Missing string array '{key}'.");
    return value.Elements.Select(item => item as string ??
        throw new InvalidDataException($"'{key}' contains a non-string value.")).ToArray();
}

static string GetString(GgufHeader header, string key)
{
    if (!header.Metadata.TryGetValue(key, out GgufValue? value) || value.Scalar is not string text)
        throw new InvalidDataException($"Missing string '{key}'.");
    return text;
}

static int GetInt(GgufHeader header, string key)
{
    if (!header.Metadata.TryGetValue(key, out GgufValue? value) || value.Scalar is null)
        throw new InvalidDataException($"Missing integer '{key}'.");
    return Convert.ToInt32(value.Scalar, System.Globalization.CultureInfo.InvariantCulture);
}
