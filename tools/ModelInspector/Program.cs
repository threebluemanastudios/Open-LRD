using System;
using System.IO;
using System.Linq;
using System.Text;
using ModelInspector.Inspection;
using OPEN_LRD.ModelFormats;

// Read-only model header inspector (plan C2a, decision D20).
// Usage: ModelInspector <model.gguf|model.safetensors> [--out <report.md>] [--append <file.md>]
// --out writes the report to a new file (atomically). --append adds it to the end of an existing file.
// Exit codes: 0 ok, 1 refused or invalid, 2 usage error, 3 shape check mismatch (report still written).

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help")
    {
        Console.Error.WriteLine("Usage: ModelInspector <model.gguf|model.safetensors> [--out <report.md>] [--append <file.md>]");
        return 2;
    }

    string? input = null, outPath = null, appendPath = null;
    for (int i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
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

    ModelReport report;
    try
    {
        report = Inspector.Inspect(input);
    }
    catch (ModelFormatException e)
    {
        Console.Error.WriteLine($"error: {e.Message}");
        return 1;
    }

    string markdown = report.ToMarkdown();
    try
    {
        if (outPath is not null) WriteAtomic(outPath, markdown, append: false);
        if (appendPath is not null) WriteAtomic(appendPath, "\n## Model inspection (C2a)\n\n" + markdown, append: true);
    }
    catch (IOException e)
    {
        Console.Error.WriteLine($"error: could not write report: {e.Message}");
        return 1;
    }

    int mismatches = report.Checks.Count(c => !c.Matches);
    Console.WriteLine($"{report.FileName}: {report.Format}, {report.Tensors.Count} tensors, {report.TotalElements:N0} parameters, sha256 {report.Sha256}");
    Console.WriteLine($"shape checks: {report.Checks.Count - mismatches} match, {mismatches} mismatch");
    if (outPath is not null) Console.WriteLine($"report: {outPath}");
    if (appendPath is not null) Console.WriteLine($"appended to: {appendPath}");
    return mismatches == 0 ? 0 : 3;
}

static void WriteAtomic(string path, string text, bool append)
{
    if (append)
    {
        File.AppendAllText(path, text, new UTF8Encoding(false));
        return;
    }
    string temp = path + ".tmp";
    File.WriteAllText(temp, text, new UTF8Encoding(false));
    File.Move(temp, path, overwrite: true);
}
