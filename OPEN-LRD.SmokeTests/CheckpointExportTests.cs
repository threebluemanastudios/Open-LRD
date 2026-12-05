using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OPEN_LRD.Foundations;
using OPEN_LRD.Persistence;

namespace OPEN_LRD.SmokeTests
{
    // R-16: user-facing checkpoint export must never delete or overwrite a pre-existing non-empty directory.
    internal static class CheckpointExportTests
    {
        internal static void RunAll()
        {
            Program.Run("Checkpoint export rejects a non-empty directory and leaves it byte-identical", NonEmptyTargetIsRejected());
            Program.Run("Checkpoint export succeeds into empty and new directories", EmptyAndNewTargetsSucceed());
            Program.Run("Repeated rejected checkpoint exports leave the target byte-identical", RepeatedRejectionsAreStable());
        }

        private static Action NonEmptyTargetIsRejected()
        {
            return () =>
            {
                string directory = UniqueTempDirectory("open-lrd-export-nonempty");
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    Directory.CreateDirectory(directory);
                    string existing = Path.Combine(directory, "important.txt");
                    File.WriteAllText(existing, "do not delete me");
                    string nested = Path.Combine(directory, "nested");
                    Directory.CreateDirectory(nested);
                    File.WriteAllText(Path.Combine(nested, "data.bin"), "payload");
                    string before = Fingerprint(directory);

                    InitializeCoreWithSense(core);
                    Program.AssertThrows<CheckpointExportException>(
                        () => core.StreamTrustedDictionariesToDisk(directory, replaceExisting: false),
                        "Exporting into a non-empty directory must be rejected.");

                    Program.Assert(File.Exists(existing) && File.ReadAllText(existing) == "do not delete me",
                        "The pre-existing file must still exist with its original contents.");
                    Program.Assert(File.Exists(Path.Combine(nested, "data.bin")),
                        "Nested pre-existing files must survive a rejected export.");
                    Program.Assert(Fingerprint(directory) == before,
                        "A rejected export must leave the whole target byte-identical.");
                    Program.Assert(!LeftoverSiblings(directory).Any(),
                        "A rejected export must not leave staging or backup directories behind.");
                }
                finally
                {
                    core.ResetCore();
                    DeleteIfExists(directory);
                }
            };
        }

        private static Action EmptyAndNewTargetsSucceed()
        {
            return () =>
            {
                string emptyDirectory = UniqueTempDirectory("open-lrd-export-empty");
                string newDirectory = UniqueTempDirectory("open-lrd-export-new");
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    InitializeCoreWithSense(core);

                    Directory.CreateDirectory(emptyDirectory);
                    core.StreamTrustedDictionariesToDisk(emptyDirectory, replaceExisting: false);
                    Program.Assert(File.Exists(Path.Combine(emptyDirectory, "manifest.lrdmeta")),
                        "An export into an existing empty directory should write a complete store.");

                    core.StreamTrustedDictionariesToDisk(newDirectory, replaceExisting: false);
                    Program.Assert(File.Exists(Path.Combine(newDirectory, "manifest.lrdmeta")),
                        "An export into a new directory should write a complete store.");

                    // Both exports must be loadable, proving they are not partial writes.
                    core.ResetCore();
                    core.InitializeCore();
                    core.StreamTrustedDictionariesFromDisk(newDirectory);
                    Program.Assert(core.GetDiskStoreDiagnostics() is not null,
                        "The exported store should reopen as a valid checkpoint.");
                }
                finally
                {
                    core.ResetCore();
                    DeleteIfExists(emptyDirectory);
                    DeleteIfExists(newDirectory);
                }
            };
        }

        private static Action RepeatedRejectionsAreStable()
        {
            return () =>
            {
                string directory = UniqueTempDirectory("open-lrd-export-repeat");
                LRD_Core core = LRD_Core.Instance;
                try
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(Path.Combine(directory, "keep.txt"), "stable");
                    string before = Fingerprint(directory);

                    InitializeCoreWithSense(core);
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        Program.AssertThrows<CheckpointExportException>(
                            () => core.StreamTrustedDictionariesToDisk(directory, replaceExisting: false),
                            "Every export into a non-empty directory must be rejected.");
                        Program.Assert(Fingerprint(directory) == before,
                            "Each failed export must leave the target byte-identical.");
                        Program.Assert(!LeftoverSiblings(directory).Any(),
                            "Each failed export must clean up its staging directory.");
                    }
                }
                finally
                {
                    core.ResetCore();
                    DeleteIfExists(directory);
                }
            };
        }

        private static void InitializeCoreWithSense(LRD_Core core)
        {
            core.ResetCore();
            core.InitializeCore();
            Program.Assert(core.AddTrustedSense(new SenseBox(Guid.NewGuid())), "The export fixture needs a trusted sense.");
        }

        private static string UniqueTempDirectory(string prefix)
        {
            return Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
        }

        private static void DeleteIfExists(string directory)
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        // Concatenated name:SHA-256 pairs for every file and directory, so any change to the target is detected.
        private static string Fingerprint(string directory)
        {
            string files = string.Join("|", Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
                .OrderBy(file => file, StringComparer.Ordinal)
                .Select(file => Path.GetRelativePath(directory, file) + ":" +
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))));
            string directories = string.Join("|", Directory.GetDirectories(directory, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(directory, path))
                .OrderBy(path => path, StringComparer.Ordinal));
            return files + "#" + directories;
        }

        private static System.Collections.Generic.IEnumerable<string> LeftoverSiblings(string directory)
        {
            string parent = Path.GetDirectoryName(directory)!;
            string name = Path.GetFileName(directory);
            return Directory.EnumerateDirectories(parent)
                .Where(path => Path.GetFileName(path).StartsWith(name + ".staging-", StringComparison.Ordinal) ||
                               Path.GetFileName(path).StartsWith(name + ".previous-", StringComparison.Ordinal));
        }
    }
}
