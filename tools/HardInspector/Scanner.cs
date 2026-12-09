using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OPEN_LRD.ModelFormats;
using OPEN_LRD.ModelFormats.A12;
using OPEN_LRD.ModelFormats.Architecture;
using OPEN_LRD.ModelFormats.Gguf;
using OPEN_LRD.ModelFormats.Safetensors;

namespace HardInspector
{
    /// <summary>Scan options from the command line.</summary>
    public sealed class ScanOptions
    {
        /// <summary>Run the deep weight/integrity scan.</summary>
        public bool Deep { get; init; }
        /// <summary>Classifier sensitivity in [0, 1].</summary>
        public double Sensitivity { get; init; } = 0.5;
        /// <summary>Maximum bytes sampled per tensor; 0 means full.</summary>
        public long MaxTensorBytes { get; init; }
    }

    /// <summary>Runs header-only or deep integrity scans over one model file.</summary>
    public static class Scanner
    {
        private static readonly string[] RefusedExtensions = { ".bin", ".pt", ".pth", ".pkl", ".pickle", ".ckpt", ".h5", ".joblib" };

        /// <summary>Scans a file and returns the report. Throws only for unreadable or refused files.</summary>
        /// <param name="path">Model path.</param>
        /// <param name="options">Scan options.</param>
        /// <exception cref="ModelFormatException">The file is refused, missing, or structurally invalid.</exception>
        public static HardReport Scan(string path, ScanOptions options)
        {
            if (!File.Exists(path)) throw new ModelFormatException("File not found.");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (Array.IndexOf(RefusedExtensions, ext) >= 0)
                throw new ModelFormatException($"Refused: '{ext}' is a pickle or checkpoint format that can run code on load. Use GGUF, safetensors, or .a12.");

            var info = new FileInfo(path);
            var report = new HardReport
            {
                FileName = Path.GetFileName(path),
                FileBytes = info.Length,
                Sha256 = Sha256Hex(path),
                Deep = options.Deep,
            };
            var classifier = new AnomalyClassifier(options.Sensitivity);

            switch (ext)
            {
                case ".gguf":
                    ScanGguf(path, report, classifier, options);
                    break;
                case ".safetensors":
                    ScanSafetensors(path, report, classifier, options);
                    break;
                case ".a12":
                    ScanA12(path, report, classifier, options);
                    break;
                default:
                    throw new ModelFormatException($"Refused: unknown extension '{ext}'. Supported: .gguf, .safetensors, .a12.");
            }
            return report;
        }

        private static void ScanGguf(string path, HardReport report, AnomalyClassifier classifier, ScanOptions options)
        {
            var header = GgufReader.Read(path, keepStringArrays: options.Deep);
            SetFormat(report, $"GGUF v{header.Version}");
            RegionChecks.ScanGguf(path, header, report);
            if (!options.Deep) return;
            ModelDescriptor descriptor = ArchitectureMap.Describe(header);
            var stats = WeightStats.Scan(path, header, descriptor, classifier, options.MaxTensorBytes, report);
            CrossLayer.Scan(stats, classifier, report);
        }

        private static void ScanSafetensors(string path, HardReport report, AnomalyClassifier classifier, ScanOptions options)
        {
            SafetensorsHeader header = SafetensorsReader.Read(path);
            SetFormat(report, "safetensors");
            if (!options.Deep) return;
            var stats = SafetensorsWeightStats.Scan(path, header, classifier, options.MaxTensorBytes, report);
            CrossLayer.Scan(stats, classifier, report);
        }

        private static void ScanA12(string path, HardReport report, AnomalyClassifier classifier, ScanOptions options)
        {
            SetFormat(report, "A1.2");
            A12TrailerResult trailer = A12TrailerVerifier.Verify(path);
            if (!trailer.Matches)
                throw new ModelFormatException("A12 checksum does not match its contents (corrupt or truncated).");
            A12Header header = A12HeaderReader.Read(path);
            RegionChecks.ScanA12(header, report);
            if (options.Deep) A12WeightStats.Scan(path, header, classifier, options.MaxTensorBytes, report);
        }

        private static void SetFormat(HardReport report, string format) => report.Format = format;

        private static string Sha256Hex(string path)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }
    }
}
