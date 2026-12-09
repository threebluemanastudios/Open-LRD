using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace OPEN_LRD.Skills
{
    /// <summary>A bounded request shown to the operator before a coding write.</summary>
    public sealed class CodingWriteApprovalRequest
    {
        /// <summary>Unique approval identifier recorded in the audit.</summary>
        public string ApprovalId { get; init; } = "";
        /// <summary>Operation name: EDIT or CREATE.</summary>
        public string Operation { get; init; } = "";
        /// <summary>Workspace-relative path using '/'.</summary>
        public string RelativePath { get; init; } = "";
        /// <summary>Hash before the write, or an empty string for CREATE.</summary>
        public string BeforeSha256 { get; init; } = "";
        /// <summary>Hash the file will have after the write.</summary>
        public string AfterSha256 { get; init; } = "";
        /// <summary>Bytes written.</summary>
        public long Bytes { get; init; }
        /// <summary>Bounded unified diff or one-line summary; never exceeds 2,000 characters.</summary>
        public string Diff { get; init; } = "";
    }

    /// <summary>Out-of-band approval sink for coding writes. Headless runs must not install one.</summary>
    public interface ICodingWriteApproval
    {
        /// <summary>Shows one write request and returns true only when the operator approves it.</summary>
        /// <param name="request">Bounded request details.</param>
        bool Approve(CodingWriteApprovalRequest request);
    }

    /// <summary>
    /// One immutable coding-workspace policy. The root is selected by the operator and cannot be changed by a model.
    /// A missing ambient policy refuses every coding call. v1 always permits reads only.
    /// </summary>
    public sealed class CodingToolPolicy
    {
        /// <summary>Maximum bytes read from one file.</summary>
        public const int MaximumFileBytes = 1024 * 1024;

        /// <summary>Maximum number of directory entries visited by GLOB.</summary>
        public const int MaximumGlobEntries = 20_000;

        /// <summary>Maximum number of files inspected by GREP.</summary>
        public const int MaximumGrepFiles = 2_000;

        /// <summary>Maximum bytes read by GREP.</summary>
        public const int MaximumGrepBytes = 64 * 1024 * 1024;

        /// <summary>Maximum wall-clock time for GREP or GLOB.</summary>
        public const int MaximumScanMilliseconds = 1_000;

        private static readonly AsyncLocal<CodingToolPolicy?> Ambient = new AsyncLocal<CodingToolPolicy?>();

        private static readonly string[] DenyGlobs =
        {
            ".git/**", ".svn/**", ".hg/**",
            "**/bin/**", "**/obj/**", "**/.vs/**", "**/.idea/**",
            ".Storage/**", "**/*.lrdpart", "**/*.lrdidx", "**/*.lrdmeta", "**/store-operations.log",
            "OPEN-LRD/Config/output-gate.json", "OPEN-LRD/Config/tool-allowlist.json",
            "OPEN-LRD/Config/sim-skills.json", "OPEN-LRD/Config/coding-tools.json",
            "**/*.pfx", "**/*.snk", "**/*.key", "**/*.pem", "**/id_rsa*", "**/.env*", "**/secrets.*", "**/*.kdbx",
            "Open-LRDv1.0/**", "Phi-4-mini-reasoning-GGUF/**",
            "**/*.a12", "**/*.gguf", "**/*.safetensors", "**/*.lora",
        };

        private static readonly Regex[] DenyPatterns = DenyGlobs.Select(CompileGlob).ToArray();

        private CodingToolPolicy(string workspaceRoot, CodingToolAudit audit, bool enableWrites,
            ICodingWriteApproval? approval)
        {
            WorkspaceRoot = workspaceRoot;
            Audit = audit;
            EnableWrites = enableWrites;
            Approval = approval;
        }

        /// <summary>The ambient policy for the current async flow, or null when coding tools are disabled.</summary>
        public static CodingToolPolicy? Current => Ambient.Value;

        /// <summary>Canonical absolute workspace root. It is never returned to the model.</summary>
        public string WorkspaceRoot { get; }

        /// <summary>Bounded call audit for this run.</summary>
        public CodingToolAudit Audit { get; }

        /// <summary>True when write tools are disabled.</summary>
        public bool ReadOnly => !EnableWrites;

        /// <summary>True when EDIT/CREATE are permitted by this policy.</summary>
        public bool EnableWrites { get; }

        /// <summary>Per-call write approval sink, or null when writes are disabled.</summary>
        public ICodingWriteApproval? Approval { get; }

        /// <summary>Validates an operator-selected workspace root and creates a policy.</summary>
        /// <param name="workspaceRoot">Directory selected by the operator.</param>
        /// <param name="auditLogPath">Optional JSONL audit path; null keeps only the bounded ring buffer.</param>
        /// <param name="enableWrites">True to permit EDIT/CREATE; requires an approval sink.</param>
        /// <param name="approval">Per-call write approval sink. Writes stay disabled when null.</param>
        /// <exception cref="ArgumentException">The root is empty, malformed, refused, missing, a file, or a reparse point.</exception>
        public static CodingToolPolicy Create(string workspaceRoot, string? auditLogPath = null,
            bool enableWrites = false, ICodingWriteApproval? approval = null)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot))
                throw new ArgumentException("A coding workspace root is required.", nameof(workspaceRoot));
            string trimmed = workspaceRoot.Trim();
            if (trimmed.Length > 512 || trimmed.Any(char.IsControl))
                throw new ArgumentException("The coding workspace root is malformed.", nameof(workspaceRoot));
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith(@"\\?\", StringComparison.Ordinal) || trimmed.StartsWith(@"\\.\", StringComparison.Ordinal))
                throw new ArgumentException("UNC and device workspace roots are refused.", nameof(workspaceRoot));

            string full = Path.GetFullPath(trimmed);
            if (!Directory.Exists(full))
                throw new ArgumentException("The coding workspace root must be an existing directory.", nameof(workspaceRoot));
            FileAttributes attributes = File.GetAttributes(full);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("The coding workspace root cannot be a reparse point.", nameof(workspaceRoot));

            string normalized = Path.TrimEndingDirectorySeparator(full);
            string pathRoot = Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? "");
            if (normalized.Length == 0 || string.Equals(normalized, pathRoot, PathComparison))
                throw new ArgumentException("A filesystem root cannot be the coding workspace.", nameof(workspaceRoot));
            foreach (string refused in RefusedRoots())
            {
                if (refused.Length > 0 && string.Equals(normalized, Path.TrimEndingDirectorySeparator(refused), PathComparison))
                    throw new ArgumentException("Well-known system and profile roots cannot be the coding workspace.", nameof(workspaceRoot));
            }

            bool writes = enableWrites && approval is not null;
            return new CodingToolPolicy(full, new CodingToolAudit(auditLogPath), writes, writes ? approval : null);
        }

        /// <summary>Installs a policy in the current async flow until the returned scope is disposed.</summary>
        /// <param name="policy">Policy to install.</param>
        public static IDisposable Use(CodingToolPolicy policy)
        {
            ArgumentNullException.ThrowIfNull(policy);
            CodingToolPolicy? previous = Ambient.Value;
            Ambient.Value = policy;
            return new Scope(previous);
        }

        internal static StringComparison PathComparison =>
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        internal bool IsWithinRoot(string fullPath)
        {
            string relative = Path.GetRelativePath(WorkspaceRoot, fullPath);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                   !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                   !relative.StartsWith("../", StringComparison.Ordinal);
        }

        internal bool IsDenied(string relativePath)
        {
            string normalized = relativePath.Replace('\\', '/').TrimStart('/');
            foreach (string candidate in PathForms(normalized))
            {
                foreach (Regex pattern in DenyPatterns)
                {
                    if (pattern.IsMatch(candidate)) return true;
                }
            }
            return false;
        }

        internal static Regex CompileGlob(string glob)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(glob);
            var regex = new StringBuilder("^");
            for (int i = 0; i < glob.Length; i++)
            {
                char c = glob[i];
                if (c == '*')
                {
                    if (i + 1 < glob.Length && glob[i + 1] == '*')
                    {
                        i++;
                        if (i + 1 < glob.Length && glob[i + 1] == '/')
                        {
                            i++;
                            regex.Append("(?:.*/)?");
                        }
                        else
                        {
                            regex.Append(".*");
                        }
                    }
                    else
                    {
                        regex.Append("[^/]*");
                    }
                }
                else if (c == '?')
                {
                    regex.Append("[^/]");
                }
                else
                {
                    regex.Append(Regex.Escape(c.ToString()));
                }
            }
            regex.Append('$');
            return new Regex(regex.ToString(), RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));
        }

        internal static Regex CompileUserGlob(string glob) => CompileGlob(glob);

        private static IEnumerable<string> PathForms(string relative)
        {
            if (relative.Length == 0) yield break;
            yield return relative;
            yield return relative + "/";
            for (int i = 0; i < relative.Length; i++)
            {
                if (relative[i] == '/') yield return relative.Substring(0, i + 1);
            }
        }

        private static IEnumerable<string> RefusedRoots()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        private sealed class Scope : IDisposable
        {
            private readonly CodingToolPolicy? previous;
            private bool disposed;

            internal Scope(CodingToolPolicy? previous) => this.previous = previous;

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                Ambient.Value = previous;
            }
        }
    }
}
