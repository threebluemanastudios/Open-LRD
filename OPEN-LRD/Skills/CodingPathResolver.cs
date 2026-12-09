using System;
using System.IO;
using System.Linq;

namespace OPEN_LRD.Skills
{
    internal readonly record struct ResolvedCodingPath(string FullPath, string RelativePath, bool IsDirectory);

    internal sealed class CodingPathException : Exception
    {
        internal CodingPathException(string message) : base(message) { }
    }

    internal static class CodingPathResolver
    {
        internal static ResolvedCodingPath ResolveAny(CodingToolPolicy policy, string path, bool requireExisting)
        {
            string relative = Normalize(path);
            if (policy.IsDenied(relative)) throw new CodingPathException("path is denied by the coding policy");
            string full = Path.GetFullPath(Path.Combine(policy.WorkspaceRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!policy.IsWithinRoot(full)) throw new CodingPathException("path escapes the workspace root");

            WalkExistingSegments(policy, relative, full);

            bool isDirectory = Directory.Exists(full);
            bool isFile = File.Exists(full);
            if (requireExisting && !isDirectory && !isFile) throw new CodingPathException("file or directory not found");
            return new ResolvedCodingPath(full, relative, isDirectory);
        }

        internal static ResolvedCodingPath ResolveFile(CodingToolPolicy policy, string path)
        {
            ResolvedCodingPath resolved = ResolveAny(policy, path, requireExisting: true);
            if (resolved.IsDirectory) throw new CodingPathException("path is a directory; use CodingSkills.Glob to list files");
            return resolved;
        }

        internal static ResolvedCodingPath ResolveNewFile(CodingToolPolicy policy, string path)
        {
            string relative = Normalize(path);
            if (policy.IsDenied(relative)) throw new CodingPathException("path is denied by the coding policy");
            string full = Path.GetFullPath(Path.Combine(policy.WorkspaceRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!policy.IsWithinRoot(full)) throw new CodingPathException("path escapes the workspace root");
            if (File.Exists(full) || Directory.Exists(full)) throw new CodingPathException("file already exists; use EDIT for existing files");
            string? parent = Path.GetDirectoryName(full);
            if (parent is null || !Directory.Exists(parent)) throw new CodingPathException("parent directory does not exist");
            if (!policy.IsWithinRoot(parent)) throw new CodingPathException("path escapes the workspace root");
            string parentRelative = RelativeTo(policy, parent);
            WalkExistingSegments(policy, parentRelative == "." ? "" : parentRelative, parent);
            return new ResolvedCodingPath(full, relative, IsDirectory: false);
        }

        internal static string Normalize(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new CodingPathException("path is required");
            if (path.Length > 512) throw new CodingPathException("path is longer than 512 characters");
            if (path.Any(char.IsControl)) throw new CodingPathException("path contains control characters");
            if (path.Contains('\\')) throw new CodingPathException("path must use '/' separators");
            if (path.Contains(':')) throw new CodingPathException("path must not contain ':'");
            if (path.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(path))
                throw new CodingPathException("path must be workspace-relative");

            string[] segments = path.Split('/');
            foreach (string segment in segments)
            {
                if (segment.Length == 0) throw new CodingPathException("path contains an empty segment");
                if (segment == ".") throw new CodingPathException("path must not contain '.' segments");
                if (segment == "..") throw new CodingPathException("path must not contain '..' segments");
            }
            return string.Join("/", segments);
        }

        internal static void ValidateGlobPattern(string? pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) throw new CodingPathException("glob pattern is required");
            if (pattern.Length > 256) throw new CodingPathException("glob pattern is longer than 256 characters");
            if (pattern.Contains('\\')) throw new CodingPathException("glob pattern must use '/' separators");
            if (pattern.Contains(':')) throw new CodingPathException("glob pattern must not contain ':'");
            if (pattern.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(pattern))
                throw new CodingPathException("glob pattern must be workspace-relative");
            foreach (string segment in pattern.Split('/'))
            {
                if (segment == "..") throw new CodingPathException("glob pattern must not contain '..' segments");
            }
        }

        internal static string RelativeTo(CodingToolPolicy policy, string fullPath)
        {
            string relative = Path.GetRelativePath(policy.WorkspaceRoot, fullPath).Replace('\\', '/');
            return relative;
        }

        private static void WalkExistingSegments(CodingToolPolicy policy, string relative, string full)
        {
            string current = policy.WorkspaceRoot;
            string[] segments = relative.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                current = Path.Combine(current, segments[i]);
                if (!File.Exists(current) && !Directory.Exists(current)) return;
                FileAttributes attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new CodingPathException("path contains a symlink or reparse point");
            }

            FileSystemInfo? target = Directory.Exists(full)
                ? new DirectoryInfo(full).ResolveLinkTarget(returnFinalTarget: true)
                : new FileInfo(full).ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null && !policy.IsWithinRoot(Path.GetFullPath(target.FullName)))
                throw new CodingPathException("path link target escapes the workspace root");
        }
    }
}
