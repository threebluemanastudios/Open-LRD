using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.A12;
using OPEN_LRD.ModelFormats.Architecture;
using OPEN_LRD.ModelFormats.Gguf;
using OPEN_LRD.ModelFormats.Safetensors;

// Tests for the shared model-format layer (HardInspector.md H14).
// Run: dotnet run --project OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj

int failed = 0, passed = 0;
string dir = Path.Combine(Path.GetTempPath(), "modelformats-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    Run("GgmlType: H11 block geometry", BlockGeometry);
    Run("Decoder: F32/F16/BF16/F64", DecodeFloatTypes);
    Run("Decoder: integer types convert to float", DecodeIntegerTypes);
    Run("Decoder: Q4_0", DecodeQ4_0);
    Run("Decoder: Q4_1", DecodeQ4_1);
    Run("Decoder: Q5_0", DecodeQ5_0);
    Run("Decoder: Q5_1", DecodeQ5_1);
    Run("Decoder: Q8_0", DecodeQ8_0);
    Run("Decoder: Q8_1", DecodeQ8_1);
    Run("Decoder: Q2_K", DecodeQ2K);
    Run("Decoder: Q3_K", DecodeQ3K);
    Run("Decoder: Q4_K", DecodeQ4K);
    Run("Decoder: Q5_K", DecodeQ5K);
    Run("Decoder: Q6_K", DecodeQ6K);
    Run("Decoder: Q8_K", DecodeQ8K);
    Run("Decoder: IQ2_XXS", DecodeIq2Xxs);
    Run("Decoder: IQ2_XS", DecodeIq2Xs);
    Run("Decoder: IQ2_S", DecodeIq2S);
    Run("Decoder: IQ3_XXS", DecodeIq3Xxs);
    Run("Decoder: IQ3_S", DecodeIq3S);
    Run("Decoder: IQ1_S", DecodeIq1S);
    Run("Decoder: IQ1_M", DecodeIq1M);
    Run("Decoder: IQ4_NL", DecodeIq4Nl);
    Run("Decoder: IQ4_XS", DecodeIq4Xs);
    Run("Decoder: TQ1_0", DecodeTq1);
    Run("Decoder: TQ2_0", DecodeTq2);
    Run("Decoder: MXFP4", DecodeMxfp4);
    Run("Decoder: NVFP4", DecodeNvfp4);
    Run("Decoder: unknown type is refused", UnknownDecoderType);
    Run("GgufTensorReader: MXFP4 and IQ4_NL streaming rows", StreamingNewTypes);
    Run("GgufTensorReader: row and range parity with the decoder", StreamingParity);
    Run("GgufTensorReader: element range reads", StreamingElements);
    Run("ArchitectureMap: phi3 config and roles", ArchitecturePhi3);
    Run("ArchitectureMap: unsupported architecture is descriptor-only", ArchitectureUnsupported);
    Run("TensorRole: classification and layer parsing", RoleClassification);
    Run("A12: header/trailer round trip", A12RoundTrip);
    Run("A12: corrupt trailer is refused", A12CorruptTrailer);
    Run("A12: bad magic is refused", A12BadMagic);
    Run("Safetensors: header still parses through the shared layer", SafetensorsShared);
    Run("Determinism: repeated decode is identical", DecodeDeterministic);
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

static void Assert(bool condition, string message)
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

static byte[] Block(uint type) => new byte[GgmlType.BytesPerBlock(type)];
static ushort HalfBits(float value) => BitConverter.HalfToUInt16Bits((Half)value);

// ---- block geometry ----

void BlockGeometry()
{
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q4_0) == 32 && GgmlType.BytesPerBlock(GgmlType.Q4_0) == 18, "Q4_0");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q8_1) == 32 && GgmlType.BytesPerBlock(GgmlType.Q8_1) == 36, "Q8_1");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q2_K) == 256 && GgmlType.BytesPerBlock(GgmlType.Q2_K) == 84, "Q2_K");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q3_K) == 256 && GgmlType.BytesPerBlock(GgmlType.Q3_K) == 110, "Q3_K");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q4_K) == 256 && GgmlType.BytesPerBlock(GgmlType.Q4_K) == 144, "Q4_K");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q5_K) == 256 && GgmlType.BytesPerBlock(GgmlType.Q5_K) == 176, "Q5_K");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q6_K) == 256 && GgmlType.BytesPerBlock(GgmlType.Q6_K) == 210, "Q6_K");
    Assert(GgmlType.ElementsPerBlock(GgmlType.Q8_K) == 256 && GgmlType.BytesPerBlock(GgmlType.Q8_K) == 292, "Q8_K");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ2_XXS) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ2_XXS) == 66, "IQ2_XXS");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ2_XS) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ2_XS) == 74, "IQ2_XS");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ2_S) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ2_S) == 82, "IQ2_S");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ3_XXS) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ3_XXS) == 98, "IQ3_XXS");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ3_S) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ3_S) == 110, "IQ3_S");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ1_S) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ1_S) == 50, "IQ1_S");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ1_M) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ1_M) == 56, "IQ1_M");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ4_NL) == 32 && GgmlType.BytesPerBlock(GgmlType.IQ4_NL) == 18, "IQ4_NL");
    Assert(GgmlType.ElementsPerBlock(GgmlType.IQ4_XS) == 256 && GgmlType.BytesPerBlock(GgmlType.IQ4_XS) == 136, "IQ4_XS");
    Assert(GgmlType.ElementsPerBlock(GgmlType.TQ1_0) == 256 && GgmlType.BytesPerBlock(GgmlType.TQ1_0) == 54, "TQ1_0");
    Assert(GgmlType.ElementsPerBlock(GgmlType.TQ2_0) == 256 && GgmlType.BytesPerBlock(GgmlType.TQ2_0) == 66, "TQ2_0");
    Assert(GgmlType.ElementsPerBlock(GgmlType.MXFP4) == 32 && GgmlType.BytesPerBlock(GgmlType.MXFP4) == 17, "MXFP4");
    Assert(GgmlType.ElementsPerBlock(GgmlType.NVFP4) == 64 && GgmlType.BytesPerBlock(GgmlType.NVFP4) == 36, "NVFP4");
    Assert(GgmlType.IsKnown(GgmlType.BF16) && GgmlType.IsKnown(16) && !GgmlType.IsKnown(999), "known set includes IQ2_XXS, excludes unknown codes");
}

// ---- simple types ----

void DecodeFloatTypes()
{
    var f32 = Block(GgmlType.F32);
    BitConverter.TryWriteBytes(f32.AsSpan(0, 4), 1.25f);
    float[] y = new float[1];
    GgmlBlockDecoder.Decode(GgmlType.F32, f32, y);
    Assert(y[0] == 1.25f, "F32");

    var f16 = Block(GgmlType.F16);
    BitConverter.TryWriteBytes(f16.AsSpan(0, 2), HalfBits(1.5f));
    GgmlBlockDecoder.Decode(GgmlType.F16, f16, y);
    Assert(y[0] == 1.5f, "F16");

    var bf16 = Block(GgmlType.BF16);
    BitConverter.TryWriteBytes(bf16.AsSpan(0, 2), (ushort)0x3F80);
    GgmlBlockDecoder.Decode(GgmlType.BF16, bf16, y);
    Assert(y[0] == 1.0f, "BF16");

    var f64 = Block(GgmlType.F64);
    BitConverter.TryWriteBytes(f64.AsSpan(0, 8), 2.5d);
    GgmlBlockDecoder.Decode(GgmlType.F64, f64, y);
    Assert(y[0] == 2.5f, "F64");
}

void DecodeIntegerTypes()
{
    float[] y = new float[1];
    var i8 = Block(GgmlType.I8); i8[0] = unchecked((byte)(sbyte)-3);
    GgmlBlockDecoder.Decode(GgmlType.I8, i8, y);
    Assert(y[0] == -3, "I8");

    var i16 = Block(GgmlType.I16); BitConverter.TryWriteBytes(i16.AsSpan(0, 2), (short)-1234);
    GgmlBlockDecoder.Decode(GgmlType.I16, i16, y);
    Assert(y[0] == -1234, "I16");

    var i32 = Block(GgmlType.I32); BitConverter.TryWriteBytes(i32.AsSpan(0, 4), -123456);
    GgmlBlockDecoder.Decode(GgmlType.I32, i32, y);
    Assert(y[0] == -123456, "I32");

    var i64 = Block(GgmlType.I64); BitConverter.TryWriteBytes(i64.AsSpan(0, 8), -123456789L);
    GgmlBlockDecoder.Decode(GgmlType.I64, i64, y);
    Assert(y[0] == -123456789L, "I64");
}

// ---- legacy blocks ----

void DecodeQ4_0()
{
    var b = Block(GgmlType.Q4_0);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.Q4_0, b, y);
    Assert(y[0] == -8f && y[16] == -8f, "zero nibble is -8");

    b[2] = 0x10; // low 0 -> -8, high 1 -> -7
    GgmlBlockDecoder.Decode(GgmlType.Q4_0, b, y);
    Assert(y[0] == -8f && y[16] == -7f, "nibble split");
}

void DecodeQ4_1()
{
    var b = Block(GgmlType.Q4_1);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(2f));
    BitConverter.TryWriteBytes(b.AsSpan(2, 2), HalfBits(0.5f));
    b[4] = 0x31; // low 1, high 3
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.Q4_1, b, y);
    Assert(y[0] == 2.5f && y[16] == 6.5f, "d*x+m");
}

void DecodeQ5_0()
{
    var b = Block(GgmlType.Q5_0);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[2] = 1; // qh bit 0 set -> high bit for element 0
    b[6] = 0; // low nibble 0, plus 16 -> 16-16 = 0
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.Q5_0, b, y);
    Assert(y[0] == 0f && y[1] == -16f, "5th bit");
}

void DecodeQ5_1()
{
    var b = Block(GgmlType.Q5_1);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    BitConverter.TryWriteBytes(b.AsSpan(2, 2), HalfBits(0f));
    b[4] = 1; // qh bit 0
    b[8] = 0;
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.Q5_1, b, y);
    Assert(y[0] == 16f && y[1] == 0f, "5th bit plus min");
}

void DecodeQ8_0()
{
    var b = Block(GgmlType.Q8_0);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(0.5f));
    b[2] = unchecked((byte)(sbyte)-4);
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.Q8_0, b, y);
    Assert(y[0] == -2f && y[1] == 0f, "int8 * d");
}

void DecodeQ8_1()
{
    var b = Block(GgmlType.Q8_1);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[4] = 5;
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.Q8_1, b, y);
    Assert(y[0] == 5f, "int8 * d");
}

// ---- K-quants ----

void DecodeQ2K()
{
    var b = Block(GgmlType.Q2_K);
    BitConverter.TryWriteBytes(b.AsSpan(80, 2), HalfBits(1f)); // d
    BitConverter.TryWriteBytes(b.AsSpan(82, 2), HalfBits(0f)); // dmin
    b[0] = 0x01; // scales[0]: scale 1, min 0
    b[16] = 0; b[17] = 1; b[18] = 2; b[19] = 3; // 2-bit values 0,1,2,3
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q2_K, b, y);
    Assert(y[0] == 0f && y[1] == 1f && y[2] == 2f && y[3] == 3f, "first group");
    Assert(y[4] == 0f && y[128] == 0f, "remaining groups");
}

void DecodeQ3K()
{
    var b = Block(GgmlType.Q3_K);
    BitConverter.TryWriteBytes(b.AsSpan(108, 2), HalfBits(1f));
    b[96] = 0x01; // low nibble of scales[0] -> 33 after 6-bit unpack
    b[104] = 0x02; // top 2 bits for scale 0
    b[0] = 0x01; // hmask bit 0 for element 0
    b[32] = 0x01; // low 2 bits -> 1 for element 0
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q3_K, b, y);
    Assert(y[0] == 1f, $"element 0 was {y[0]}");
    Assert(y[1] == -4f, $"element 1 was {y[1]}");
}

void DecodeQ4K()
{
    var b = Block(GgmlType.Q4_K);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f)); // d
    BitConverter.TryWriteBytes(b.AsSpan(2, 2), HalfBits(0f)); // dmin
    b[4] = 1;  // scales[0] -> sc for group 0
    b[5] = 2;  // scales[1] -> sc for group 1
    b[16] = 0x21; // qs[0]: low 1, high 2
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q4_K, b, y);
    Assert(y[0] == 1f, $"low nibble was {y[0]}");
    Assert(y[32] == 4f, $"high nibble was {y[32]}");
    Assert(y[64] == 0f, "second pair uses zero scale");
}

void DecodeQ5K()
{
    var b = Block(GgmlType.Q5_K);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    BitConverter.TryWriteBytes(b.AsSpan(2, 2), HalfBits(0f));
    b[4] = 1;       // scales[0]
    b[48] = 0x01;   // qs[0] low nibble 1
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q5_K, b, y);
    Assert(y[0] == 1f, $"base was {y[0]}");

    b[16] = 0x01; // qh bit u1 for element 0
    GgmlBlockDecoder.Decode(GgmlType.Q5_K, b, y);
    Assert(y[0] == 17f, $"high bit was {y[0]}");

    // Group 1 (elements 64..) reuses the same qh bytes with u1 shifted to bit 2 (value 4);
    // scales[2] = 1 via b[6] low bits, qs at offset 48+32.
    b[6] = 1;
    b[16] = 0x04;
    b[48 + 32] = 0x01;
    GgmlBlockDecoder.Decode(GgmlType.Q5_K, b, y);
    Assert(y[64] == 17f, $"group1 high bit was {y[64]}");
}

void DecodeQ6K()
{
    var b = Block(GgmlType.Q6_K);
    BitConverter.TryWriteBytes(b.AsSpan(208, 2), HalfBits(1f));
    b[192] = 2; // scales[0]
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q6_K, b, y);
    Assert(y[0] == -64f, $"signed 6-bit was {y[0]}");
}

void DecodeQ8K()
{
    var b = Block(GgmlType.Q8_K);
    BitConverter.TryWriteBytes(b.AsSpan(0, 4), 1f);
    b[4] = unchecked((byte)(sbyte)-2);
    b[4 + 255] = 3;
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q8_K, b, y);
    Assert(y[0] == -2f && y[255] == 3f, "int8 * d");
}

void UnknownDecoderType() => AssertThrows(() => GgmlBlockDecoder.Decode(999, new byte[1], new float[1]), "not supported");

// ---- IQ-family, ternary, and FP4 blocks (upstream llama.cpp golden values) ----

void DecodeIq2Xxs()
{
    var b = Block(GgmlType.IQ2_XXS);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[2] = 1; // aux32[0] byte 0 -> grid index 1 (bytes 43,8,8,8,8,8,8,8)
    b[6] = 1; // aux32[1] low 7 bits = 1 -> ksigns[1] = 129 (signs on elements 0 and 7)
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ2_XXS, b, y);
    // db = 1 * (0.5+0) * 0.25 = 0.125
    Assert(y[0] == -5.375f, $"y0 was {y[0]}");
    Assert(y[1] == 1f, $"y1 was {y[1]}");
    Assert(y[7] == -1f, $"y7 was {y[7]}");

    b[9] = 0x10; // aux32[1] >> 28 = 1 -> db = 0.375
    GgmlBlockDecoder.Decode(GgmlType.IQ2_XXS, b, y);
    Assert(y[0] == -16.125f, $"scaled y0 was {y[0]}");
}

void DecodeIq2Xs()
{
    var b = Block(GgmlType.IQ2_XS);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    BitConverter.TryWriteBytes(b.AsSpan(2, 2), (ushort)0x0201); // grid 1, sign index 1
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ2_XS, b, y);
    // db0 = (0.5+0)*0.25 = 0.125, ksigns[1] = 129
    Assert(y[0] == -5.375f, $"y0 was {y[0]}");
    Assert(y[1] == 1f, $"y1 was {y[1]}");
    Assert(y[7] == -1f, $"y7 was {y[7]}");
}

void DecodeIq2S()
{
    var b = Block(GgmlType.IQ2_S);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[2] = 1;    // qs[0] -> grid 1 (qh[0] = 0)
    b[34] = 129; // signs byte for ib32=0, l=0: raw mask 0x81
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ2_S, b, y);
    Assert(y[0] == -5.375f, $"y0 was {y[0]}");
    Assert(y[1] == 1f, $"y1 was {y[1]}");
    Assert(y[7] == -1f, $"y7 was {y[7]}");
}

void DecodeIq3Xxs()
{
    var b = Block(GgmlType.IQ3_XXS);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[2] = 1; b[3] = 1; // both grids = entry 1 (bytes 20,4,4,4)
    b[66] = 1;          // scales/signs aux low bits -> ksigns[1] = 129; top nibble 0 -> db = 0.25
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ3_XXS, b, y);
    Assert(y[0] == -5f, $"y0 was {y[0]}");
    Assert(y[1] == 1f, $"y1 was {y[1]}");
    Assert(y[4] == 5f, $"y4 was {y[4]}");
}

void DecodeIq3S()
{
    var b = Block(GgmlType.IQ3_S);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[2] = 1; b[3] = 1;   // grids = entry 1 (bytes 3,1,1,1), qh[0] = 0
    b[74] = 129;          // signs[0] raw mask 0x81; scales[0] = 0 -> db1 = 1
    b[10] = 1; b[11] = 1; // second half grids, qh[1] = 0, signs[4] = 0 -> positive
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ3_S, b, y);
    Assert(y[0] == -3f, $"y0 was {y[0]}");
    Assert(y[1] == 1f, $"y1 was {y[1]}");
    Assert(y[4] == 3f, $"y4 was {y[4]}");
    Assert(y[32] == 3f, $"second half y32 was {y[32]}");
}

void DecodeIq1S()
{
    var b = Block(GgmlType.IQ1_S);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[3] = 1; // qs[1] -> grid 1 (first byte 1, rest -1); qh = 0 -> dl = 1, delta = +0.125
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ1_S, b, y);
    Assert(y[0] == -0.875f, $"grid0 y0 was {y[0]}");  // -1 + 0.125
    Assert(y[8] == 1.125f, $"grid1 y8 was {y[8]}");   // 1 + 0.125
    Assert(y[9] == -0.875f, $"grid1 y9 was {y[9]}");

    BitConverter.TryWriteBytes(b.AsSpan(34, 2), (ushort)0x9000); // dl = 3, delta = -0.125
    GgmlBlockDecoder.Decode(GgmlType.IQ1_S, b, y);
    Assert(y[0] == -3.375f, $"scaled y0 was {y[0]}"); // 3 * (-1 - 0.125)
    Assert(y[8] == 2.625f, $"scaled y8 was {y[8]}");  // 3 * (1 - 0.125)
}

void DecodeIq1M()
{
    var b = Block(GgmlType.IQ1_M);
    // Coded scale fields assembling to f16 1.0 (0x3C00): sc = [0, 0, 0xC000, 0x3000]
    BitConverter.TryWriteBytes(b.AsSpan(52, 2), (ushort)0xC000);
    BitConverter.TryWriteBytes(b.AsSpan(54, 2), (ushort)0x3000);
    b[1] = 1; // qs[1] -> grid 1 for l=1 (qh[0] = 0 -> idx 1, delta +0.125)
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ1_M, b, y);
    Assert(y[0] == -0.875f, $"y0 was {y[0]}");
    Assert(y[8] == 1.125f, $"y8 was {y[8]}");

    b[32] = 0x80; // qh[0] bit 7 -> delta[1] = -0.125 (idx[1] high bits unchanged)
    GgmlBlockDecoder.Decode(GgmlType.IQ1_M, b, y);
    Assert(y[8] == 0.875f, $"neg-delta y8 was {y[8]}");
}

void DecodeIq4Nl()
{
    var b = Block(GgmlType.IQ4_NL);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[2] = 0x21; // low 1 -> -104, high 2 -> -83
    b[3] = 0xF0; // low 0 -> -127, high 15 -> 113
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.IQ4_NL, b, y);
    Assert(y[0] == -104f && y[16] == -83f, "iq4nl nibbles");
    Assert(y[1] == -127f && y[17] == 113f, "iq4nl extremes");
}

void DecodeIq4Xs()
{
    var b = Block(GgmlType.IQ4_XS);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[8] = 0x21; // ib=0: ls = 0 -> dl = -32
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.IQ4_XS, b, y);
    Assert(y[0] == 3328f, $"y0 was {y[0]}");   // -32 * -104
    Assert(y[16] == 2656f, $"y16 was {y[16]}"); // -32 * -83

    b[4] = 0x20;  // ib=1: ls high nibble 2 -> dl = -30
    b[24] = 0x01; // ib=1 first qs byte: low 1 -> -104, high 0 -> -127
    GgmlBlockDecoder.Decode(GgmlType.IQ4_XS, b, y);
    Assert(y[32] == 3120f, $"y32 was {y[32]}"); // -30 * -104
    Assert(y[48] == 3810f, $"y48 was {y[48]}"); // -30 * -127
}

void DecodeTq1()
{
    var b = Block(GgmlType.TQ1_0);
    BitConverter.TryWriteBytes(b.AsSpan(52, 2), HalfBits(1f));
    b[0] = 255; // n=0: q=255 -> xi=2 -> +1 (uint8 wrap semantics pin the n>=1 terms too)
    b[48] = 255; // qh[0]
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.TQ1_0, b, y);
    Assert(y[0] == 1f, $"y0 was {y[0]}");
    Assert(y[1] == -1f, $"y1 was {y[1]}");   // qs[1] = 0 -> -1
    Assert(y[32] == 1f, $"y32 was {y[32]}"); // n=1 term for qs[0]
    Assert(y[240] == 1f, $"y240 was {y[240]}"); // qh[0], n=0
    Assert(y[241] == -1f, $"y241 was {y[241]}"); // qh[1] = 0
}

void DecodeTq2()
{
    var b = Block(GgmlType.TQ2_0);
    BitConverter.TryWriteBytes(b.AsSpan(64, 2), HalfBits(1f));
    b[0] = 0xE4; // 2-bit fields 0,1,2,3 across l=0..3
    float[] y = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.TQ2_0, b, y);
    Assert(y[0] == -1f && y[32] == 0f && y[64] == 1f && y[96] == 2f, "field ladder");
}

void DecodeMxfp4()
{
    var b = Block(GgmlType.MXFP4);
    b[0] = 128; // E8M0 half scale = 1.0
    b[1] = 0x21; // values 1 and 2 (doubled E2M1)
    b[2] = 0xF0; // values 0 and -12
    float[] y = new float[32];
    GgmlBlockDecoder.Decode(GgmlType.MXFP4, b, y);
    Assert(y[0] == 1f && y[16] == 2f, "mxfp4 nibbles");
    Assert(y[1] == 0f && y[17] == -12f, "mxfp4 extremes");

    b[0] = 127; // E8M0 half scale = 0.5
    GgmlBlockDecoder.Decode(GgmlType.MXFP4, b, y);
    Assert(y[0] == 0.5f && y[16] == 1f, "mxfp4 half scale");
}

void DecodeNvfp4()
{
    var b = Block(GgmlType.NVFP4);
    b[0] = 0x40; // UE4M3 2.0, halved -> 1.0
    b[4] = 0x21; // sub-block 0: values 1 and 2
    b[5] = 0xF0; // values 0 and -12
    float[] y = new float[64];
    GgmlBlockDecoder.Decode(GgmlType.NVFP4, b, y);
    Assert(y[0] == 1f && y[8] == 2f, "nvfp4 nibbles");
    Assert(y[1] == 0f && y[9] == -12f, "nvfp4 extremes");
    Assert(y[16] == 0f, "zero-scale sub-block");
}

// ---- GGUF builders and streaming ----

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

// One F32 tensor of four elements at offset 0, plus tokens.
void WriteSmallGguf(string path, Action<BinaryWriter>? extraKv = null, ulong extraKvCount = 0,
    Action<BinaryWriter>? tensors = null, ulong tensorCount = 1, byte[]? data = null)
{
    using var fs = new FileStream(path, FileMode.Create);
    using var w = new BinaryWriter(fs);
    w.Write(Encoding.ASCII.GetBytes("GGUF"));
    w.Write(3u);
    w.Write(tensorCount);
    w.Write(3UL + extraKvCount);
    Kv(w, "general.architecture", 8, x => Str(x, "phi3"));
    Kv(w, "general.alignment", 4, x => x.Write(32u));
    Kv(w, "phi3.block_count", 4, x => x.Write(1u));
    extraKv?.Invoke(w);
    if (tensors is null)
    {
        Str(w, "token_embd.weight");
        w.Write(1u);
        w.Write(4UL);
        w.Write(0u);
        w.Write(0UL);
    }
    else tensors(w);
    long aligned = (fs.Position + 31) / 32 * 32;
    while (fs.Position < aligned) w.Write((byte)0);
    w.Write(data ?? new byte[16]);
}

void StreamingNewTypes()
{
    string p = Path_("stream-new.gguf");
    byte[] mx = new byte[17];
    mx[0] = 128; mx[1] = 0x21;
    byte[] nl = new byte[18];
    BitConverter.TryWriteBytes(nl.AsSpan(0, 2), HalfBits(1f));
    nl[2] = 0x21;
    byte[] data = mx.Concat(nl).ToArray();
    WriteSmallGguf(p, tensors: x =>
    {
        Str(x, "blk.0.attn_q.weight");
        x.Write(2u);
        x.Write(32UL);
        x.Write(1UL);
        x.Write((uint)GgmlType.MXFP4);
        x.Write(0UL);
        Str(x, "blk.0.attn_k.weight");
        x.Write(2u);
        x.Write(32UL);
        x.Write(1UL);
        x.Write((uint)GgmlType.IQ4_NL);
        x.Write(17UL);
    }, tensorCount: 2, data: data);
    GgufHeader h = GgufReader.Read(p);
    using GgufTensorReader r = GgufTensorReader.Open(p, h);
    float[] row = new float[32];
    r.ReadRow(h.Tensors[0], 0, row);
    Assert(row[0] == 1f && row[16] == 2f, "MXFP4 streamed row");
    r.ReadRow(h.Tensors[1], 0, row);
    Assert(row[0] == -104f && row[16] == -83f, "IQ4_NL streamed row");
}

void StreamingParity()
{
    string p = Path_("stream.gguf");
    WriteSmallGguf(p, tensors: x =>
    {
        Str(x, "blk.0.attn_q.weight");
        x.Write(2u);
        x.Write(32UL);
        x.Write(2UL);
        x.Write((uint)GgmlType.Q4_0);
        x.Write(0UL);
    }, data: BuildQ4Rows());
    GgufHeader h = GgufReader.Read(p);
    using GgufTensorReader r = GgufTensorReader.Open(p, h);
    GgufTensor t = h.Tensors[0];
    Assert(GgufTensorReader.RowElements(t) == 32 && GgufTensorReader.RowCount(t) == 2, "geometry");

    float[] row0 = new float[32];
    r.ReadRow(t, 0, row0);
    Assert(row0[0] == -8f && row0[16] == -8f, "row 0");

    float[] rows = new float[64];
    r.ReadRows(t, 0, 2, rows);
    Assert(rows[32] == -6f && rows[48] == -6f, "row 1");
}

byte[] BuildQ4Rows()
{
    byte[] data = new byte[36];
    BitConverter.TryWriteBytes(data.AsSpan(0, 2), HalfBits(1f));
    for (int j = 0; j < 16; j++) data[2 + j] = 0x00;
    BitConverter.TryWriteBytes(data.AsSpan(18, 2), HalfBits(1f));
    for (int j = 0; j < 16; j++) data[20 + j] = 0x22;
    return data;
}

void StreamingElements()
{
    string p = Path_("stream2.gguf");
    WriteSmallGguf(p, tensors: x =>
    {
        Str(x, "blk.0.attn_q.weight");
        x.Write(2u);
        x.Write(32UL);
        x.Write(2UL);
        x.Write((uint)GgmlType.Q8_0);
        x.Write(0UL);
    }, data: BuildQ8DataTwoRows());
    GgufHeader h = GgufReader.Read(p);
    using GgufTensorReader r = GgufTensorReader.Open(p, h);
    float[] values = new float[4];
    r.ReadElements(h.Tensors[0], 0, values);
    Assert(values[0] == -8f && values[1] == -7f && values[3] == -5f, "first four");
    r.ReadElements(h.Tensors[0], 30, values);
    Assert(values[0] == 22f && values[1] == 23f && values[2] == 100f && values[3] == 101f, "range crossing block");
}

byte[] BuildQ8DataTwoRows()
{
    byte[] data = new byte[68];
    BitConverter.TryWriteBytes(data.AsSpan(0, 2), HalfBits(1f));
    for (int j = 0; j < 32; j++) data[2 + j] = unchecked((byte)(sbyte)(j - 8));
    BitConverter.TryWriteBytes(data.AsSpan(34, 2), HalfBits(1f));
    for (int j = 0; j < 32; j++) data[36 + j] = unchecked((byte)(sbyte)(100 + j));
    return data;
}

// ---- architecture ----

void WriteArchGguf(string path, string arch)
{
    using var fs = new FileStream(path, FileMode.Create);
    using var w = new BinaryWriter(fs);
    w.Write(Encoding.ASCII.GetBytes("GGUF"));
    w.Write(3u);
    w.Write(5UL);
    w.Write((ulong)(6 + 2));
    Kv(w, "general.architecture", 8, x => Str(x, arch));
    Kv(w, "tokenizer.ggml.tokens", 9, x =>
    {
        x.Write(8u);
        x.Write(3UL);
        Str(x, "a"); Str(x, "b"); Str(x, "c");
    });
    Kv(w, arch + ".block_count", 4, x => x.Write(2u));
    Kv(w, arch + ".embedding_length", 4, x => x.Write(8u));
    Kv(w, arch + ".attention.head_count", 4, x => x.Write(2u));
    Kv(w, arch + ".attention.head_count_kv", 4, x => x.Write(1u));
    Kv(w, arch + ".feed_forward_length", 4, x => x.Write(16u));
    Kv(w, arch + ".context_length", 4, x => x.Write(128u));
    WriteTensor(w, "token_embd.weight", new ulong[] { 8, 3 }, GgmlType.F32);
    WriteTensor(w, "output_norm.weight", new ulong[] { 8 }, GgmlType.F32);
    WriteTensor(w, "blk.0.attn_q.weight", new ulong[] { 8, 8 }, GgmlType.F32);
    WriteTensor(w, "blk.0.ffn_down.weight", new ulong[] { 16, 8 }, GgmlType.F32);
    WriteTensor(w, "blk.1.attn_q.weight", new ulong[] { 8, 8 }, GgmlType.F32);
    long aligned = (fs.Position + 31) / 32 * 32;
    while (fs.Position < aligned) w.Write((byte)0);
    w.Write(new byte[512]);
}

void WriteTensor(BinaryWriter w, string name, ulong[] dims, uint type)
{
    Str(w, name);
    w.Write((uint)dims.Length);
    foreach (ulong d in dims) w.Write(d);
    w.Write(type);
    w.Write(0UL);
}

void ArchitecturePhi3()
{
    string p = Path_("arch.gguf");
    WriteArchGguf(p, "phi3");
    ModelDescriptor d = ArchitectureMap.Describe(GgufReader.Read(p, keepStringArrays: true));
    Assert(d.IsSupported && d.Architecture == "phi3", "supported");
    Assert(d.LayerCount == 2 && d.HiddenSize == 8 && d.AttentionHeads == 2 && d.KvHeads == 1, "config");
    Assert(d.FfnSize == 16 && d.VocabSize == 3 && d.ContextLength == 128, "shape");
    Assert(d.TensorRoles["token_embd.weight"] == TensorRole.Embedding, "embedding role");
    Assert(d.TensorRoles["blk.0.attn_q.weight"] == TensorRole.AttnQ, "attn role");
    Assert(d.TensorRoles["blk.0.ffn_down.weight"] == TensorRole.FfnDown, "ffn role");
}

void ArchitectureUnsupported()
{
    string p = Path_("arch2.gguf");
    WriteArchGguf(p, "gemma");
    ModelDescriptor d = ArchitectureMap.Describe(GgufReader.Read(p));
    Assert(!d.IsSupported && d.Architecture == "gemma", "descriptor only");
}

void RoleClassification()
{
    Assert(TensorRole.Classify("blk.12.attn_output.weight") == TensorRole.AttnOutput, "attn_output");
    Assert(TensorRole.Classify("blk.3.attn_qkv.weight") == TensorRole.AttnQkv, "qkv");
    Assert(TensorRole.Classify("output.weight") == TensorRole.Output, "output");
    Assert(TensorRole.Classify("weird.weight") == TensorRole.Unknown, "unknown");
    Assert(TensorRole.Classify("model.embed_tokens.weight") == TensorRole.Embedding, "hf embedding");
    Assert(TensorRole.Classify("lm_head.weight") == TensorRole.Output, "hf output");
    Assert(TensorRole.Classify("model.norm.weight") == TensorRole.OutputNorm, "hf norm");
    Assert(TensorRole.Classify("model.layers.5.self_attn.q_proj.weight") == TensorRole.AttnQ, "hf q");
    Assert(TensorRole.Classify("model.layers.5.self_attn.o_proj.weight") == TensorRole.AttnOutput, "hf o");
    Assert(TensorRole.Classify("model.layers.5.mlp.down_proj.weight") == TensorRole.FfnDown, "hf down");
    Assert(TensorRole.Classify("model.layers.5.input_layernorm.weight") == TensorRole.AttnNorm, "hf attn norm");
    Assert(TensorRole.Classify("model.layers.5.post_attention_layernorm.weight") == TensorRole.FfnNorm, "hf ffn norm");
    Assert(TensorRole.LayerOf("blk.12.attn_q.weight") == 12, "layer");
    Assert(TensorRole.LayerOf("model.layers.7.mlp.up_proj.weight") == 7, "hf layer");
    Assert(TensorRole.LayerOf("token_embd.weight") is null, "no layer");
}

// ---- A12 ----

void A12RoundTrip()
{
    string p = Path_("model.a12");
    WriteA12(p);
    A12Header h = A12HeaderReader.Read(p);
    Assert(h.Version == 1 && h.GroupSize == 32, "header");
    Assert(h.Config.Hidden == 32 && h.Config.Layers == 1 && h.Config.Vocab == 2, "config");
    Assert(h.Tensors.Count == 11, "tensor table");
    Assert(h.Tokens.Count == 2 && h.Tokens[1] == "b", "tokens");
    Assert(h.FileSha256.Length == 64, "hash");
}

void A12CorruptTrailer()
{
    string p = Path_("corrupt.a12");
    WriteA12(p);
    byte[] all = File.ReadAllBytes(p);
    all[all.Length - 1] ^= 0xFF;
    File.WriteAllBytes(p, all);
    AssertThrows(() => A12HeaderReader.Read(p), "checksum");
}

void A12BadMagic()
{
    string p = Path_("magic.a12");
    WriteA12(p);
    byte[] all = File.ReadAllBytes(p);
    all[0] = (byte)'X';
    File.WriteAllBytes(p, all);
    AssertThrows(() => A12HeaderReader.Read(p), "checksum");
}

void WriteA12(string path)
{
    const int groupSize = 32;
    var specs = new (string Name, string Kind, int Rows, int Cols, int Count)[]
    {
        ("blk.0.attn_q", "int8", 32, 32, 0),
        ("blk.0.attn_k", "int8", 32, 32, 0),
        ("blk.0.attn_v", "int8", 32, 32, 0),
        ("blk.0.attn_output", "int8", 32, 32, 0),
        ("blk.0.ffn_gate", "int8", 32, 32, 0),
        ("blk.0.ffn_up", "int8", 32, 32, 0),
        ("blk.0.ffn_down", "int8", 32, 32, 0),
        ("blk.0.attn_norm", "f32", 0, 0, 32),
        ("blk.0.ffn_norm", "f32", 0, 0, 32),
        ("token_embd", "int8", 2, 32, 0),
        ("output_norm", "f32", 0, 0, 32),
    };
    long payloadBytes = specs.Sum(s => s.Kind == "int8"
        ? (long)s.Rows * s.Cols + (long)s.Rows * (s.Cols / groupSize) * 4
        : (long)s.Count * 4);

    byte[] header = Array.Empty<byte>();
    long dataStart = 16;
    for (int pass = 0; pass < 16; pass++)
    {
        long offset = dataStart;
        var tensors = new List<Dictionary<string, object?>>();
        foreach (var s in specs)
        {
            long bytes = s.Kind == "int8"
                ? (long)s.Rows * s.Cols + (long)s.Rows * (s.Cols / groupSize) * 4
                : (long)s.Count * 4;
            tensors.Add(new Dictionary<string, object?>
            {
                ["name"] = s.Name, ["kind"] = s.Kind, ["rows"] = s.Rows, ["cols"] = s.Cols, ["count"] = s.Count,
                ["offset"] = offset, ["bytes"] = bytes,
            });
            offset += bytes;
        }
        Assert(offset - dataStart == payloadBytes, "payload size");

        header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["format"] = "LRD-A1.2",
            ["version"] = 1,
            ["config"] = new Dictionary<string, object?>
            {
                ["hidden"] = 32, ["layers"] = 1, ["heads"] = 1, ["kvHeads"] = 1, ["headDim"] = 32,
                ["ffn"] = 32, ["vocab"] = 2, ["maxSeq"] = 32, ["rotaryDims"] = 8,
            },
            ["rope"] = new Dictionary<string, object?> { ["attentionFactor"] = 1.0, ["longFactors"] = Array.Empty<float>() },
            ["rmsEpsilon"] = 1e-5f,
            ["groupSize"] = 32,
            ["source"] = new Dictionary<string, object?>
            {
                ["file"] = "test.gguf", ["sha256"] = "00", ["license"] = "test", ["attribution"] = "test",
            },
            ["vocab"] = new Dictionary<string, object?>
            {
                ["bos"] = 0, ["eos"] = 1, ["pad"] = 0, ["unk"] = 0,
                ["tokens"] = new[] { "a", "b" }, ["merges"] = Array.Empty<string>(),
            },
            ["tensors"] = tensors,
        });
        long newStart = 16 + header.Length;
        if (newStart == dataStart) break;
        dataStart = newStart;
    }

    using var ms = new MemoryStream();
    using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
    {
        w.Write(Encoding.ASCII.GetBytes("LRDA12\0\0"));
        w.Write(1u);
        w.Write((uint)header.Length);
        w.Write(header);
        Assert(ms.Position == dataStart, "data start converges");
        w.Write(new byte[checked((int)payloadBytes)]);
    }
    byte[] payload = ms.ToArray();
    byte[] hash = SHA256.HashData(payload);
    using var fs = new FileStream(path, FileMode.Create);
    fs.Write(payload);
    fs.Write(hash);
}

// ---- safetensors and determinism ----

void SafetensorsShared()
{
    string p = Path_("x.safetensors");
    string json = "{\"__metadata__\":{\"format\":\"pt\"},\"w\":{\"dtype\":\"F32\",\"shape\":[2],\"data_offsets\":[0,8]}}";
    byte[] jb = Encoding.UTF8.GetBytes(json);
    using (var fs = new FileStream(p, FileMode.Create))
    using (var w = new BinaryWriter(fs))
    {
        w.Write((ulong)jb.Length);
        w.Write(jb);
        w.Write(new byte[8]);
    }
    SafetensorsHeader h = SafetensorsReader.Read(p);
    Assert(h.Metadata["format"] == "pt", "metadata");
    Assert(h.Tensors.Count == 1 && h.Tensors[0].Bytes == 8UL, "tensor");
    Assert(h.DataStart == 8 + jb.Length, "data start");
    Assert(h.Tensors[0].DataOffset == 0UL, "data offset");
}

void DecodeDeterministic()
{
    var b = Block(GgmlType.Q4_K);
    BitConverter.TryWriteBytes(b.AsSpan(0, 2), HalfBits(1f));
    b[4] = 1; b[5] = 2; b[48] = 0x21;
    float[] a = new float[256], c = new float[256];
    GgmlBlockDecoder.Decode(GgmlType.Q4_K, b, a);
    GgmlBlockDecoder.Decode(GgmlType.Q4_K, b, c);
    Assert(a.SequenceEqual(c), "same block, same output");
}
