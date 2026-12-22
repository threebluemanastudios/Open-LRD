using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ModelInspector.Inspection;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.Gguf;
using OPEN_LRD.ModelFormats.Safetensors;

// Tests for the model inspector. Each case writes a small file to a temp folder and checks the result.
// Run: dotnet run --project tools/ModelInspector.Tests/ModelInspector.Tests.csproj

int failed = 0, passed = 0;
string dir = Path.Combine(Path.GetTempPath(), "modelinspector-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    Run("GGUF: valid header parses metadata, tensors, alignment, and data start", ValidGguf);
    Run("GGUF: bad magic is refused", BadMagic);
    Run("GGUF: version 1 is refused", VersionOne);
    Run("GGUF: truncated header is refused", Truncated);
    Run("GGUF: string length over the cap is refused", StringOverCap);
    Run("GGUF: tensor count over the cap is refused", TensorCountOverCap);
    Run("GGUF: nested array is refused", NestedArray);
    Run("GGUF: invalid UTF-8 key is refused", BadUtf8);
    Run("GGUF: duplicate metadata key is refused", DuplicateKey);
    Run("GGUF: alignment that is not a power of two is refused", BadAlignment);
    Run("GGUF: Q8_0 tensor with element count not a multiple of 32 is refused", BadBlockMultiple);
    Run("GGUF: tensor data past end of file is refused", DataPastEof);
    Run("GGUF: unknown metadata type is refused", UnknownType);
    Run("GGUF: zero dimension is refused", ZeroDim);
    Run("Inspector: .bin and .pt are refused as pickle formats", RefusePickle);
    Run("Inspector: unknown extension is refused", RefuseUnknownExtension);
    Run("Inspector: missing file is refused", MissingFile);
    Run("Inspector: GGUF report includes SHA-256 and the shape checks run", InspectGgufReport);
    Run("Safetensors: valid header parses tensors and metadata", ValidSafetensors);
    Run("Safetensors: header size over the cap is refused", SafetensorsHeaderCap);
    Run("Safetensors: data_offsets past the data section are refused", SafetensorsOffsets);
    Run("Safetensors: size that does not match shape and dtype is refused", SafetensorsSizeMismatch);
    Run("Safetensors: non-object header is refused", SafetensorsNotObject);
    Run("Safetensors: truncated file is refused", SafetensorsTruncated);
    Run("Report: markdown output is deterministic", MarkdownDeterministic);
}
finally
{
    try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
}

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

void Run(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine("PASS " + name);
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message);
            Console.WriteLine(e.StackTrace);
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

void AssertThrows(Action action, string contains)
{
    try
    {
        action();
    }
    catch (ModelFormatException e)
    {
        Assert(e.Message.Contains(contains, StringComparison.Ordinal), $"message '{e.Message}' does not contain '{contains}'");
        return;
    }
    throw new Exception("expected ModelFormatException");
}

string Path_(string name) => Path.Combine(dir, name);

// ---- GGUF builder for tests ----

void Str(BinaryWriter w, string s)
{
    byte[] b = Encoding.UTF8.GetBytes(s);
    w.Write((ulong)b.Length);
    w.Write(b);
}

void Kv(BinaryWriter w, string key, uint type, Action<BinaryWriter> value)
{
    Str(w, key);
    w.Write(type);
    value(w);
}

// Builds a GGUF file. Parameters let each test break one field.
void WriteGguf(string path, uint version = 3, uint alignment = 32, Action<BinaryWriter>? extraKv = null,
    Action<BinaryWriter>? tensors = null, ulong? tensorCount = null, ulong? kvCount = null)
{
    using var fs = new FileStream(path, FileMode.Create);
    using var w = new BinaryWriter(fs);
    w.Write(Encoding.ASCII.GetBytes("GGUF"));
    w.Write(version);
    w.Write(tensorCount ?? 1UL);
    w.Write(kvCount ?? 3UL);
    Kv(w, "general.architecture", 8, x => Str(x, "phi3"));
    Kv(w, "general.alignment", 4, x => x.Write(alignment));
    Kv(w, "phi3.block_count", 4, x => x.Write(32u));
    extraKv?.Invoke(w);
    if (tensors is null)
    {
        // One F32 tensor of 4 elements at offset 0.
        Str(w, "token_embd.weight");
        w.Write(1u);
        w.Write(4UL);
        w.Write(0u);
        w.Write(0UL);
    }
    else tensors(w);
    long headerEnd = fs.Position;
    long aligned = (headerEnd + alignment - 1) / alignment * alignment;
    while (fs.Position < aligned) w.Write((byte)0);
    w.Write(new byte[16]);
}

void ValidGguf()
{
    string p = Path_("valid.gguf");
    WriteGguf(p, extraKv: x => Kv(x, "tokenizer.ggml.tokens", 9, a =>
    {
        a.Write(8u);
        a.Write(3UL);
        Str(a, "a");
        Str(a, "b");
        Str(a, "c");
    }), kvCount: 4);
    GgufHeader h = GgufReader.Read(p);
    Assert(h.Version == 3, "version");
    Assert(h.Alignment == 32, "alignment");
    Assert(h.Tensors.Count == 1 && h.Tensors[0].Name == "token_embd.weight", "tensor name");
    Assert(h.Tensors[0].Bytes == 16UL, "F32 bytes = 4 elements * 4");
    Assert(h.Metadata["phi3.block_count"].Scalar is uint bc && bc == 32, "scalar metadata");
    Assert(h.Metadata["tokenizer.ggml.tokens"].ArrayCount == 3UL, "array count");
    Assert(h.Metadata["tokenizer.ggml.tokens"].Elements!.Count == 3, "small array is kept");
    Assert(h.DataStart % 32 == 0, "data start is aligned");
}

void BadMagic()
{
    string p = Path_("magic.gguf");
    File.WriteAllBytes(p, Encoding.ASCII.GetBytes("NOPE" + new string('\0', 64)));
    AssertThrows(() => GgufReader.Read(p), "bad magic");
}

void VersionOne()
{
    string p = Path_("v1.gguf");
    WriteGguf(p, version: 1);
    AssertThrows(() => GgufReader.Read(p), "Unsupported GGUF version 1");
}

void Truncated()
{
    string p = Path_("trunc.gguf");
    WriteGguf(p);
    byte[] all = File.ReadAllBytes(p);
    File.WriteAllBytes(p, all.AsSpan(0, 40).ToArray());
    AssertThrows(() => GgufReader.Read(p), "truncated");
}

void StringOverCap()
{
    string p = Path_("strcap.gguf");
    using (var fs = new FileStream(p, FileMode.Create))
    using (var w = new BinaryWriter(fs))
    {
        w.Write(Encoding.ASCII.GetBytes("GGUF"));
        w.Write(3u);
        w.Write(0UL);
        w.Write(1UL);
        w.Write(uint.MaxValue == 0 ? 0UL : (1UL << 40)); // key length far over the cap
    }
    AssertThrows(() => GgufReader.Read(p), "exceeds the cap");
}

void TensorCountOverCap()
{
    string p = Path_("tcount.gguf");
    WriteGguf(p, tensorCount: Limits.MaxTensorCount + 1);
    AssertThrows(() => GgufReader.Read(p), "Tensor count");
}

void NestedArray()
{
    string p = Path_("nested.gguf");
    WriteGguf(p, extraKv: x => Kv(x, "bad.array", 9, a =>
    {
        a.Write(9u);
        a.Write(1UL);
        a.Write(4u);
        a.Write(0UL);
    }), kvCount: 4);
    AssertThrows(() => GgufReader.Read(p), "Nested arrays");
}

void BadUtf8()
{
    string p = Path_("utf8.gguf");
    WriteGguf(p, tensors: null, extraKv: null);
    byte[] all = File.ReadAllBytes(p);
    // Corrupt the first key byte of "general.architecture" (offset 24: after magic, version, two counts, and the length prefix).
    int keyStart = 4 + 4 + 8 + 8 + 8;
    all[keyStart] = 0xFF;
    File.WriteAllBytes(p, all);
    AssertThrows(() => GgufReader.Read(p), "UTF-8");
}

void DuplicateKey()
{
    string p = Path_("dup.gguf");
    WriteGguf(p, extraKv: x => Kv(x, "general.architecture", 8, a => Str(a, "phi3")), kvCount: 4);
    AssertThrows(() => GgufReader.Read(p), "Duplicate metadata key");
}

void BadAlignment()
{
    string p = Path_("align.gguf");
    WriteGguf(p, alignment: 24);
    AssertThrows(() => GgufReader.Read(p), "power of two");
}

void BadBlockMultiple()
{
    string p = Path_("q8.gguf");
    WriteGguf(p, tensors: x =>
    {
        Str(x, "blk.0.attn_qkv.weight");
        x.Write(1u);
        x.Write(20UL);   // 20 elements is not a multiple of the Q8_0 block of 32
        x.Write(8u);     // Q8_0
        x.Write(0UL);
    });
    AssertThrows(() => GgufReader.Read(p), "block size");
}

void DataPastEof()
{
    string p = Path_("eof.gguf");
    WriteGguf(p, tensors: x =>
    {
        Str(x, "big.weight");
        x.Write(1u);
        x.Write(1UL << 30);
        x.Write(0u);     // F32: 4 GiB of data, far past the 16-byte file body
        x.Write(0UL);
    });
    AssertThrows(() => GgufReader.Read(p), "outside the file");
}

void UnknownType()
{
    string p = Path_("type.gguf");
    WriteGguf(p, extraKv: x =>
    {
        Str(x, "weird");
        x.Write(99u);
    }, kvCount: 4);
    AssertThrows(() => GgufReader.Read(p), "Unknown metadata value type 99");
}

void ZeroDim()
{
    string p = Path_("zero.gguf");
    WriteGguf(p, tensors: x =>
    {
        Str(x, "z.weight");
        x.Write(1u);
        x.Write(0UL);
        x.Write(0u);
        x.Write(0UL);
    });
    AssertThrows(() => GgufReader.Read(p), "zero dimension");
}

void RefusePickle()
{
    string p = Path_("model.bin");
    File.WriteAllBytes(p, new byte[] { 0x80, 0x02, 0x00 });
    AssertThrows(() => Inspector.Inspect(p), "pickle");
    string q = Path_("model.pt");
    File.WriteAllBytes(q, new byte[] { 0x80, 0x02, 0x00 });
    AssertThrows(() => Inspector.Inspect(q), "pickle");
}

void RefuseUnknownExtension()
{
    string p = Path_("model.onnx");
    File.WriteAllBytes(p, new byte[16]);
    AssertThrows(() => Inspector.Inspect(p), "unknown extension");
}

void MissingFile()
{
    AssertThrows(() => Inspector.Inspect(Path_("nope.gguf")), "not found");
}

void InspectGgufReport()
{
    string p = Path_("report.gguf");
    WriteGguf(p);
    ModelReport r = Inspector.Inspect(p);
    Assert(r.Format == "GGUF", "format");
    Assert(r.Sha256.Length == 64, "sha256 length");
    Assert(r.Checks.Any(c => c.Item.StartsWith("Architecture", StringComparison.Ordinal)), "architecture check present");
    Assert(r.Checks.Any(c => !c.Matches), "a tiny file must not match the Phi-4 shape");
}

// ---- Safetensors builder ----

void WriteSafetensors(string path, string json, byte[] data, ulong? declaredHeader = null)
{
    byte[] jb = Encoding.UTF8.GetBytes(json);
    using var fs = new FileStream(path, FileMode.Create);
    using var w = new BinaryWriter(fs);
    w.Write(declaredHeader ?? (ulong)jb.Length);
    w.Write(jb);
    w.Write(data);
}

void ValidSafetensors()
{
    string p = Path_("valid.safetensors");
    WriteSafetensors(p, "{\"__metadata__\":{\"format\":\"pt\"},\"w\":{\"dtype\":\"F32\",\"shape\":[2,3],\"data_offsets\":[0,24]}}", new byte[24]);
    SafetensorsHeader h = SafetensorsReader.Read(p);
    Assert(h.Metadata["format"] == "pt", "metadata");
    Assert(h.Tensors.Count == 1 && h.Tensors[0].Name == "w", "tensor");
    Assert(h.Tensors[0].Bytes == 24UL, "bytes");
}

void SafetensorsHeaderCap()
{
    string p = Path_("hcap.safetensors");
    WriteSafetensors(p, "{}", new byte[8], declaredHeader: Limits.MaxSafetensorsHeaderBytes + 1);
    AssertThrows(() => SafetensorsReader.Read(p), "header size");
}

void SafetensorsOffsets()
{
    string p = Path_("off.safetensors");
    WriteSafetensors(p, "{\"w\":{\"dtype\":\"U8\",\"shape\":[4],\"data_offsets\":[0,100]}}", new byte[4]);
    AssertThrows(() => SafetensorsReader.Read(p), "outside the data section");
}

void SafetensorsSizeMismatch()
{
    string p = Path_("size.safetensors");
    WriteSafetensors(p, "{\"w\":{\"dtype\":\"F32\",\"shape\":[4],\"data_offsets\":[0,8]}}", new byte[8]);
    AssertThrows(() => SafetensorsReader.Read(p), "does not match");
}

void SafetensorsNotObject()
{
    string p = Path_("arr.safetensors");
    WriteSafetensors(p, "[1,2,3]", new byte[4]);
    AssertThrows(() => SafetensorsReader.Read(p), "not a JSON object");
}

void SafetensorsTruncated()
{
    string p = Path_("short.safetensors");
    File.WriteAllBytes(p, new byte[5]);
    AssertThrows(() => SafetensorsReader.Read(p), "too short");
}

void MarkdownDeterministic()
{
    string p = Path_("md.gguf");
    WriteGguf(p);
    string a = Inspector.Inspect(p).ToMarkdown();
    string b = Inspector.Inspect(p).ToMarkdown();
    Assert(a == b, "same file must render the same markdown");
    Assert(a.Contains("| Name | Type | Shape | Bytes |", StringComparison.Ordinal), "tensor table present");
}
