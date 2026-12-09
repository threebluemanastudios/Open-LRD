using System;

namespace HardInspector
{
    internal static class Program
    {
        private static int Main(string[] args) => HardInspectorCli.Run(args);
    }

    /// <summary>Command-line entry point, also callable from tests.</summary>
    public static class HardInspectorCli
    {
        /// <summary>Runs the CLI and returns the process exit code.</summary>
        /// <param name="args">Command-line arguments.</param>
        public static int Run(string[] args)
        {
            if (args.Length == 0 || args[0] is "-h" or "--help")
            {
                Console.Error.WriteLine("Usage: HardInspector <model.(gguf|safetensors|a12)> [--deep] [--sensitivity 0.5] [--max-tensor-bytes N] [--seed N] [--fail-on info|warn|suspect] [--out <report.md>] [--append <file.md>]");
                return 2;
            }

            string? input = null, outPath = null, appendPath = null;
            bool deep = false;
            double sensitivity = 0.5;
            long maxBytes = 0;
            Severity failOn = Severity.Suspect;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--deep": deep = true; break;
                    case "--sensitivity" when i + 1 < args.Length:
                        if (!double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sensitivity)
                            || sensitivity < 0 || sensitivity > 1)
                        {
                            Console.Error.WriteLine("--sensitivity must be between 0 and 1.");
                            return 2;
                        }
                        break;
                    case "--max-tensor-bytes" when i + 1 < args.Length:
                        if (!long.TryParse(args[++i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out maxBytes) || maxBytes < 0)
                        {
                            Console.Error.WriteLine("--max-tensor-bytes must be a non-negative integer.");
                            return 2;
                        }
                        break;
                    case "--seed" when i + 1 < args.Length:
                        if (!long.TryParse(args[++i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
                        {
                            Console.Error.WriteLine("--seed must be an integer.");
                            return 2;
                        }
                        break;
                    case "--fail-on" when i + 1 < args.Length:
                        if (!Enum.TryParse(args[++i], ignoreCase: true, out failOn))
                        {
                            Console.Error.WriteLine("--fail-on must be info, warn, or suspect.");
                            return 2;
                        }
                        break;
                    case "--out" when i + 1 < args.Length: outPath = args[++i]; break;
                    case "--append" when i + 1 < args.Length: appendPath = args[++i]; break;
                    case var a when !a.StartsWith("--", StringComparison.Ordinal) && input is null: input = a; break;
                    default:
                        Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
                        return 2;
                }
            }
            if (input is null)
            {
                Console.Error.WriteLine("No model file given.");
                return 2;
            }

            HardReport report;
            try
            {
                report = Scanner.Scan(input, new ScanOptions { Deep = deep, Sensitivity = sensitivity, MaxTensorBytes = maxBytes });
            }
            catch (OPEN_LRD.ModelFormats.ModelFormatException e)
            {
                Console.Error.WriteLine($"error: {e.Message}");
                return 1;
            }

            string markdown = report.ToMarkdown();
            try
            {
                if (outPath is not null) WriteAtomic(outPath, markdown, append: false);
                if (appendPath is not null) WriteAtomic(appendPath, "\n## HardInspector report\n\n" + markdown, append: true);
            }
            catch (System.IO.IOException e)
            {
                Console.Error.WriteLine($"error: could not write report: {e.Message}");
                return 1;
            }

            int suspects = 0, warnings = 0;
            foreach (Finding f in report.Findings)
            {
                if (f.Severity == Severity.Suspect) suspects++;
                else if (f.Severity == Severity.Warn) warnings++;
            }
            Console.WriteLine($"{report.FileName}: {report.Format}, {report.Findings.Count} findings ({suspects} suspect, {warnings} warn), sha256 {report.Sha256}");
            if (outPath is not null) Console.WriteLine($"report: {outPath}");
            if (appendPath is not null) Console.WriteLine($"appended to: {appendPath}");
            if (deep && report.HasAtLeast(failOn)) return 4;
            return 0;
        }

        private static void WriteAtomic(string path, string text, bool append)
        {
            if (append)
            {
                System.IO.File.AppendAllText(path, text, new System.Text.UTF8Encoding(false));
                return;
            }
            string temp = path + ".tmp";
            System.IO.File.WriteAllText(temp, text, new System.Text.UTF8Encoding(false));
            System.IO.File.Move(temp, path, overwrite: true);
        }
    }
}
