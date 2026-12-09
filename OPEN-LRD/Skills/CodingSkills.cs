using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.Skills
{
    /// <summary>
    /// Read-only coding workspace tools. Every call requires an ambient <see cref="CodingToolPolicy"/>; without one it
    /// fails closed. Paths are workspace-relative with '/' separators, results are bounded, and file text is untrusted.
    /// </summary>
    public static class CodingSkills
    {
        private const int MaximumResultCharacters = 4_000;
        private const int MaximumDisplayLineCharacters = 512;

        /// <summary>Reads a numbered line range from one UTF-8 file.</summary>
        /// <param name="path">Workspace-relative file path using '/'.</param>
        /// <param name="startLine">First line to return, one-based.</param>
        /// <param name="maxLines">Maximum lines to return, 1 to 400.</param>
        /// <returns>A bounded text result or one error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string Read(string path, int startLine, int maxLines)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            string relative = "";
            string hash = "";
            try
            {
                if (startLine < 1) throw new CodingPathException("startLine must be >= 1");
                if (maxLines < 1 || maxLines > 400) throw new CodingPathException("maxLines must be between 1 and 400");
                ResolvedCodingPath resolved = CodingPathResolver.ResolveFile(policy, path);
                relative = resolved.RelativePath;
                var info = new FileInfo(resolved.FullPath);
                if (info.Length > CodingToolPolicy.MaximumFileBytes) throw new CodingPathException("file is larger than 1 MiB");
                byte[] bytes = File.ReadAllBytes(resolved.FullPath);
                if (bytes.Length > CodingToolPolicy.MaximumFileBytes) throw new CodingPathException("file is larger than 1 MiB");
                if (IsBinary(bytes)) throw new CodingPathException("file is binary (contains NUL bytes)");
                hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

                bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                string text = DecodeUtf8(bytes, bom ? 3 : 0);
                string eol = DetectEol(text);
                string[] lines = SplitDisplayLines(text);
                if (lines.Length == 0)
                {
                    string empty = $"[FILE {resolved.RelativePath} lines 0-0 of 0 sha256={hash} eol={eol}{(bom ? " bom=true" : "")}]";
                    Audit(policy, "CodingSkills.Read", resolved.RelativePath, hash, true, bytes.Length, 0, watch, "read", path, startLine, maxLines);
                    return empty;
                }
                if (startLine > lines.Length) throw new CodingPathException($"startLine {startLine} is past the end of the file ({lines.Length} lines)");

                int endLine = Math.Min(lines.Length, startLine + maxLines - 1);
                var sb = new StringBuilder();
                sb.Append("[FILE ").Append(resolved.RelativePath)
                    .Append(" lines ").Append(startLine).Append('-').Append(endLine)
                    .Append(" of ").Append(lines.Length)
                    .Append(" sha256=").Append(hash)
                    .Append(" eol=").Append(eol)
                    .Append(bom ? " bom=true" : "").Append("]\n");
                bool truncated = false;
                for (int lineNumber = startLine; lineNumber <= endLine; lineNumber++)
                {
                    string line = lines[lineNumber - 1];
                    if (line.Length > MaximumDisplayLineCharacters)
                        line = line.Substring(0, MaximumDisplayLineCharacters) + "... [line truncated]";
                    string formatted = "  " + lineNumber.ToString(CultureInfo.InvariantCulture) + ": " + line + "\n";
                    string footer = "[TRUNCATED nextStartLine=" + (lineNumber + 1).ToString(CultureInfo.InvariantCulture) + "]";
                    if (sb.Length + formatted.Length + footer.Length + 1 > MaximumResultCharacters)
                    {
                        sb.Append(footer).Append('\n');
                        truncated = true;
                        break;
                    }
                    sb.Append(formatted);
                }
                if (!truncated && endLine < lines.Length && sb.Length + 40 > MaximumResultCharacters)
                    sb.Append("[TRUNCATED nextStartLine=").Append(endLine + 1).Append("]\n");
                Audit(policy, "CodingSkills.Read", resolved.RelativePath, hash, true, bytes.Length, 0, watch, truncated ? "truncated" : "read", path, startLine, maxLines);
                return sb.ToString().TrimEnd('\n');
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return Error(policy, "CodingSkills.Read", relative, CodingToolAudit.HashArguments(path, startLine.ToString(CultureInfo.InvariantCulture), maxLines.ToString(CultureInfo.InvariantCulture)), watch, e.Message, path, startLine, maxLines);
            }
        }

        /// <summary>Searches files under a workspace path with a bounded regular expression.</summary>
        /// <param name="pattern">Regular expression, at most 256 characters, run by the non-backtracking engine.</param>
        /// <param name="path">Workspace-relative file or directory path.</param>
        /// <param name="fileGlob">Workspace-relative glob matched against the search-relative path; empty means all files.</param>
        /// <param name="caseSensitive">True to use ordinal case-sensitive matching.</param>
        /// <param name="maxMatches">Maximum matches to report, 1 to 100.</param>
        /// <param name="contextLines">Context lines before and after each match, 0 to 3.</param>
        /// <returns>A bounded grouped result or one error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string Grep(string pattern, string path, string fileGlob, bool caseSensitive, int maxMatches, int contextLines)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            string relative = "";
            try
            {
                if (string.IsNullOrEmpty(pattern)) throw new CodingPathException("pattern is required");
                if (pattern.Length > 256) throw new CodingPathException("pattern is longer than 256 characters");
                if (maxMatches < 1 || maxMatches > 100) throw new CodingPathException("maxMatches must be between 1 and 100");
                if (contextLines < 0 || contextLines > 3) throw new CodingPathException("contextLines must be between 0 and 3");
                if (fileGlob.Length > 256) throw new CodingPathException("fileGlob is longer than 256 characters");
                RegexOptions options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
                if (!caseSensitive) options |= RegexOptions.IgnoreCase;
                Regex regex;
                try
                {
                    regex = new Regex(pattern, options, TimeSpan.FromMilliseconds(200));
                }
                catch (Exception e) when (e is ArgumentException or NotSupportedException)
                {
                    throw new CodingPathException("pattern is not supported by the non-backtracking regex engine; use a literal or simpler pattern");
                }
                ResolvedCodingPath target = CodingPathResolver.ResolveAny(policy, path, requireExisting: true);
                relative = target.RelativePath;
                string searchRoot = target.IsDirectory ? target.FullPath : Path.GetDirectoryName(target.FullPath) ?? target.FullPath;
                Regex glob = CodingToolPolicy.CompileUserGlob(string.IsNullOrEmpty(fileGlob) ? "**/*" : fileGlob);

                List<string> files;
                long entriesVisited = 0;
                bool enumerationTruncated;
                if (target.IsDirectory)
                {
                    files = CollectFiles(policy, target.FullPath, CodingToolPolicy.MaximumGrepFiles, watch,
                        out entriesVisited, out enumerationTruncated);
                }
                else
                {
                    files = new List<string> { target.FullPath };
                    enumerationTruncated = false;
                }
                files.Sort(StringComparer.Ordinal);

                var sb = new StringBuilder();
                long scannedBytes = 0;
                int matches = 0;
                bool matchTruncated = false;
                bool budgetTruncated = enumerationTruncated;
                foreach (string file in files)
                {
                    if (watch.ElapsedMilliseconds > CodingToolPolicy.MaximumScanMilliseconds)
                    {
                        budgetTruncated = true;
                        break;
                    }
                    string workspaceRelative = CodingPathResolver.RelativeTo(policy, file);
                    if (policy.IsDenied(workspaceRelative)) continue;
                    string globRelative = target.IsDirectory
                        ? Path.GetRelativePath(searchRoot, file).Replace('\\', '/')
                        : Path.GetFileName(file);
                    if (!glob.IsMatch(globRelative)) continue;

                    var info = new FileInfo(file);
                    if (info.Length > CodingToolPolicy.MaximumFileBytes) continue;
                    if (scannedBytes + info.Length > CodingToolPolicy.MaximumGrepBytes)
                    {
                        budgetTruncated = true;
                        break;
                    }
                    byte[] bytes = File.ReadAllBytes(file);
                    scannedBytes += bytes.Length;
                    if (IsBinary(bytes)) continue;
                    string text;
                    try { text = DecodeUtf8(bytes, bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0); }
                    catch (DecoderFallbackException) { continue; }
                    string[] lines = SplitDisplayLines(text);
                    var displayLines = new SortedSet<int>();
                    int fileMatches = 0;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (watch.ElapsedMilliseconds > CodingToolPolicy.MaximumScanMilliseconds)
                        {
                            budgetTruncated = true;
                            break;
                        }
                        bool isMatch;
                        try { isMatch = regex.IsMatch(lines[i]); }
                        catch (RegexMatchTimeoutException) { throw new CodingPathException("pattern exceeded the 200 ms regex timeout"); }
                        if (!isMatch) continue;
                        fileMatches++;
                        matches++;
                        for (int context = Math.Max(0, i - contextLines); context <= Math.Min(lines.Length - 1, i + contextLines); context++)
                            displayLines.Add(context);
                        if (matches >= maxMatches)
                        {
                            matchTruncated = true;
                            break;
                        }
                    }
                    if (fileMatches > 0)
                    {
                        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                        string header = $"[FILE {workspaceRelative} sha256={hash}]\n";
                        var block = new StringBuilder(header);
                        foreach (int lineIndex in displayLines)
                        {
                            string line = lines[lineIndex];
                            if (line.Length > MaximumDisplayLineCharacters)
                                line = line.Substring(0, MaximumDisplayLineCharacters) + "... [line truncated]";
                            block.Append("  ").Append(lineIndex + 1).Append(": ").Append(line).Append('\n');
                        }
                        if (sb.Length + block.Length + 30 > MaximumResultCharacters)
                        {
                            budgetTruncated = true;
                            break;
                        }
                        sb.Append(block);
                    }
                    if (matches >= maxMatches)
                    {
                        matchTruncated = true;
                        break;
                    }
                }

                if (matches == 0) return Error(policy, "CodingSkills.Grep", relative,
                    CodingToolAudit.HashArguments(pattern, path, fileGlob, caseSensitive.ToString(), maxMatches.ToString(CultureInfo.InvariantCulture), contextLines.ToString(CultureInfo.InvariantCulture)),
                    watch, "no matches", path);
                if (matchTruncated && sb.Length + 40 < MaximumResultCharacters)
                    sb.Append("[TRUNCATED matches=").Append(matches).Append("]\n");
                else if (budgetTruncated && sb.Length + 40 < MaximumResultCharacters)
                    sb.Append("[TRUNCATED scan budget]\n");
                Audit(policy, "CodingSkills.Grep", relative,
                    CodingToolAudit.HashArguments(pattern, path, fileGlob, caseSensitive.ToString(), maxMatches.ToString(CultureInfo.InvariantCulture), contextLines.ToString(CultureInfo.InvariantCulture)),
                    true, scannedBytes, matches, watch, matchTruncated ? "truncated" : "searched", pattern, path, fileGlob);
                return sb.ToString().TrimEnd('\n');
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return Error(policy, "CodingSkills.Grep", relative,
                    CodingToolAudit.HashArguments(pattern, path, fileGlob, caseSensitive.ToString(), maxMatches.ToString(CultureInfo.InvariantCulture), contextLines.ToString(CultureInfo.InvariantCulture)),
                    watch, e.Message, pattern, path, fileGlob);
            }
        }

        /// <summary>Finds workspace files by a bounded '*'/'?'/'**' glob and returns sorted relative paths.</summary>
        /// <param name="pattern">Workspace-relative glob, at most 256 characters.</param>
        /// <param name="maxResults">Maximum paths to return, 1 to 200.</param>
        /// <returns>A bounded sorted list or one error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string Glob(string pattern, int maxResults)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            try
            {
                if (maxResults < 1 || maxResults > 200) throw new CodingPathException("maxResults must be between 1 and 200");
                CodingPathResolver.ValidateGlobPattern(pattern);
                Regex regex = CodingToolPolicy.CompileUserGlob(pattern);
                List<string> files = CollectFiles(policy, policy.WorkspaceRoot, CodingToolPolicy.MaximumGlobEntries, watch,
                    out long entriesVisited, out bool truncated);
                var matches = new List<string>();
                foreach (string file in files)
                {
                    if (watch.ElapsedMilliseconds > CodingToolPolicy.MaximumScanMilliseconds)
                    {
                        truncated = true;
                        break;
                    }
                    string relative = CodingPathResolver.RelativeTo(policy, file);
                    if (policy.IsDenied(relative)) continue;
                    if (regex.IsMatch(relative)) matches.Add(relative);
                }
                matches.Sort(StringComparer.Ordinal);
                var sb = new StringBuilder();
                int shown = 0;
                foreach (string match in matches)
                {
                    if (shown >= maxResults)
                    {
                        truncated = true;
                        break;
                    }
                    if (sb.Length + match.Length + 30 > MaximumResultCharacters)
                    {
                        truncated = true;
                        break;
                    }
                    sb.Append(match).Append('\n');
                    shown++;
                }
                if (shown == 0) return Error(policy, "CodingSkills.Glob", "",
                    CodingToolAudit.HashArguments(pattern, maxResults.ToString(CultureInfo.InvariantCulture)), watch, "no matches", pattern);
                if (truncated && sb.Length + 40 < MaximumResultCharacters)
                    sb.Append("[TRUNCATED entries=").Append(entriesVisited).Append("]\n");
                Audit(policy, "CodingSkills.Glob", "", CodingToolAudit.HashArguments(pattern, maxResults.ToString(CultureInfo.InvariantCulture)),
                    true, 0, shown, watch, truncated ? "truncated" : "searched", pattern);
                return sb.ToString().TrimEnd('\n');
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                return Error(policy, "CodingSkills.Glob", "",
                    CodingToolAudit.HashArguments(pattern, maxResults.ToString(CultureInfo.InvariantCulture)), watch, e.Message, pattern);
            }
        }

        /// <summary>Replaces exact text in one existing UTF-8 file after per-call approval.</summary>
        /// <param name="path">Workspace-relative file path using '/'.</param>
        /// <param name="oldText">Exact text to replace, including whitespace and line endings.</param>
        /// <param name="newText">Replacement text; may be empty.</param>
        /// <param name="expectedSha256">Current file SHA-256 from a prior READ.</param>
        /// <param name="replaceAll">True to replace every exact match; false requires exactly one.</param>
        /// <returns>A bounded edit result or one error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string Edit(string path, string oldText, string newText, string expectedSha256, bool replaceAll)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            string relative = "";
            try
            {
                if (string.IsNullOrEmpty(oldText)) throw new CodingPathException("oldText must not be empty");
                if (newText is null) throw new CodingPathException("newText is required");
                if (oldText.Length + newText.Length > 8_192) throw new CodingPathException("edit texts exceed the 8 KB payload budget");
                if (expectedSha256 is null || expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit))
                    throw new CodingPathException("expectedSha256 must be 64 hexadecimal characters");
                RequireWrites(policy);
                ResolvedCodingPath resolved = CodingPathResolver.ResolveFile(policy, path);
                relative = resolved.RelativePath;
                var info = new FileInfo(resolved.FullPath);
                if (info.Length > CodingToolPolicy.MaximumFileBytes) throw new CodingPathException("file is larger than 1 MiB");
                byte[] beforeBytes = File.ReadAllBytes(resolved.FullPath);
                if (IsBinary(beforeBytes)) throw new CodingPathException("file is binary (contains NUL bytes)");
                string beforeHash = Convert.ToHexString(SHA256.HashData(beforeBytes)).ToLowerInvariant();
                if (!string.Equals(beforeHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                    throw new CodingPathException("file hash mismatch; current sha256=" + beforeHash + "; READ the file again");
                bool bom = beforeBytes.Length >= 3 && beforeBytes[0] == 0xEF && beforeBytes[1] == 0xBB && beforeBytes[2] == 0xBF;
                string text = DecodeUtf8(beforeBytes, bom ? 3 : 0);
                int matches = CountOccurrences(text, oldText);
                if (matches == 0) throw new CodingPathException("oldText has zero matches");
                if (matches > 1 && !replaceAll) throw new CodingPathException("oldText matched " + matches + " times; use replaceAll or a unique match");
                string updated = replaceAll ? text.Replace(oldText, newText, StringComparison.Ordinal) : ReplaceFirst(text, oldText, newText);
                byte[] afterBytes = EncodeUtf8(updated, bom);
                string afterHash = Convert.ToHexString(SHA256.HashData(afterBytes)).ToLowerInvariant();
                string diff = BuildEditDiff(relative, text, updated);
                var request = new CodingWriteApprovalRequest
                {
                    ApprovalId = Guid.NewGuid().ToString("N"),
                    Operation = "EDIT",
                    RelativePath = relative,
                    BeforeSha256 = beforeHash,
                    AfterSha256 = afterHash,
                    Bytes = afterBytes.Length,
                    Diff = diff,
                };
                if (policy.Approval is null || !policy.Approval.Approve(request))
                    throw new CodingPathException("write approval denied");

                lock (GetWriteLock(resolved.FullPath))
                {
                    byte[] current = File.ReadAllBytes(resolved.FullPath);
                    if (Convert.ToHexString(SHA256.HashData(current)).ToLowerInvariant() != beforeHash)
                        throw new CodingPathException("file changed before the write; READ the file again");
                    WriteAtomicReplace(resolved.FullPath, afterBytes);
                }
                string finalHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(resolved.FullPath))).ToLowerInvariant();
                if (finalHash != afterHash) throw new IOException("post-write hash does not match the approved content");
                AuditWrite(policy, "CodingSkills.Edit", relative, beforeHash, afterHash, afterBytes.Length,
                    watch, request.ApprovalId, "edited", path, expectedSha256, replaceAll.ToString());
                return $"[EDIT {relative} sha256Before={beforeHash} sha256After={afterHash} lines={CountLines(updated)}]\n{diff}".TrimEnd();
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return Error(policy, "CodingSkills.Edit", relative,
                    CodingToolAudit.HashArguments(path, expectedSha256, replaceAll.ToString()), watch, e.Message,
                    path, expectedSha256, replaceAll.ToString());
            }
        }

        /// <summary>Creates one new UTF-8 file after per-call approval. Existing files are refused.</summary>
        /// <param name="path">Workspace-relative new file path using '/'.</param>
        /// <param name="content">File content, at most the 8 KB tool-call payload budget.</param>
        /// <returns>A creation result or one error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string Create(string path, string content)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            string relative = "";
            try
            {
                if (content is null) throw new CodingPathException("content is required");
                if (content.Length > 8_192) throw new CodingPathException("content exceeds the 8 KB payload budget");
                RequireWrites(policy);
                ResolvedCodingPath resolved = CodingPathResolver.ResolveNewFile(policy, path);
                relative = resolved.RelativePath;
                byte[] bytes = Encoding.UTF8.GetBytes(content);
                string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                string diff = BuildCreateDiff(relative, content);
                var request = new CodingWriteApprovalRequest
                {
                    ApprovalId = Guid.NewGuid().ToString("N"),
                    Operation = "CREATE",
                    RelativePath = relative,
                    BeforeSha256 = "",
                    AfterSha256 = hash,
                    Bytes = bytes.Length,
                    Diff = diff,
                };
                if (policy.Approval is null || !policy.Approval.Approve(request))
                    throw new CodingPathException("write approval denied");

                lock (GetWriteLock(resolved.FullPath))
                {
                    if (File.Exists(resolved.FullPath) || Directory.Exists(resolved.FullPath))
                        throw new CodingPathException("file already exists; use EDIT for existing files");
                    WriteAtomicNew(resolved.FullPath, bytes);
                }
                AuditWrite(policy, "CodingSkills.Create", relative, "", hash, bytes.Length,
                    watch, request.ApprovalId, "created", path);
                return $"[CREATE {relative} sha256={hash} bytes={bytes.Length} lines={CountLines(content)}]\n{diff}".TrimEnd();
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return Error(policy, "CodingSkills.Create", relative,
                    CodingToolAudit.HashArguments(path), watch, e.Message, path);
            }
        }

        /// <summary>Lists one directory's immediate children with bounded, sorted workspace-relative paths.</summary>
        /// <param name="path">Workspace-relative directory path using '/'.</param>
        /// <param name="maxEntries">Maximum entries to return, 1 to 200.</param>
        /// <returns>A bounded listing or one error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string ListDirectory(string path, int maxEntries)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            string relative = "";
            try
            {
                if (maxEntries < 1 || maxEntries > 200) throw new CodingPathException("maxEntries must be between 1 and 200");
                ResolvedCodingPath resolved = CodingPathResolver.ResolveAny(policy, path, requireExisting: true);
                relative = resolved.RelativePath;
                if (!resolved.IsDirectory) throw new CodingPathException("path is not a directory");
                string[] entries;
                try { entries = Directory.GetFileSystemEntries(resolved.FullPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new CodingPathException("directory could not be read");
                }
                Array.Sort(entries, StringComparer.Ordinal);
                var sb = new StringBuilder();
                int shown = 0;
                bool truncated = false;
                foreach (string entry in entries)
                {
                    string childRelative = CodingPathResolver.RelativeTo(policy, entry);
                    if (policy.IsDenied(childRelative)) continue;
                    FileAttributes attributes;
                    try { attributes = File.GetAttributes(entry); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (shown >= maxEntries || sb.Length + childRelative.Length + 8 > MaximumResultCharacters)
                    {
                        truncated = true;
                        break;
                    }
                    bool directory = (attributes & FileAttributes.Directory) != 0;
                    sb.Append(directory ? "D " : "F ").Append(childRelative).Append(directory ? "/" : "").Append('\n');
                    shown++;
                }
                if (shown == 0) return Error(policy, "CodingSkills.ListDirectory", relative,
                    CodingToolAudit.HashArguments(path, maxEntries.ToString()), watch, "directory is empty or fully denied", path);
                if (truncated && sb.Length + 40 < MaximumResultCharacters)
                    sb.Append("[TRUNCATED entries=").Append(entries.Length).Append("]\n");
                Audit(policy, "CodingSkills.ListDirectory", relative,
                    CodingToolAudit.HashArguments(path, maxEntries.ToString()), true, 0, shown, watch,
                    truncated ? "truncated" : "listed", path, maxEntries.ToString());
                return sb.ToString().TrimEnd('\n');
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException)
            {
                return Error(policy, "CodingSkills.ListDirectory", relative,
                    CodingToolAudit.HashArguments(path, maxEntries.ToString()), watch, e.Message, path, maxEntries.ToString());
            }
        }

        /// <summary>Returns bounded metadata for one workspace file or directory.</summary>
        /// <param name="path">Workspace-relative path using '/'.</param>
        /// <returns>One metadata line or an error line.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string FileInfo(string path)
        {
            CodingToolPolicy? policy = CodingToolPolicy.Current;
            if (policy is null) return NoPolicy();
            var watch = Stopwatch.StartNew();
            string relative = "";
            try
            {
                ResolvedCodingPath resolved = CodingPathResolver.ResolveAny(policy, path, requireExisting: true);
                relative = resolved.RelativePath;
                if (resolved.IsDirectory)
                {
                    int count = 0;
                    try { count = Directory.GetFileSystemEntries(resolved.FullPath).Length; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    Audit(policy, "CodingSkills.FileInfo", relative, CodingToolAudit.HashArguments(path), true, 0, count, watch, "directory", path);
                    return $"[INFO {relative} kind=directory entries={count}]";
                }
                var info = new FileInfo(resolved.FullPath);
                if (info.Length > CodingToolPolicy.MaximumFileBytes)
                {
                    Audit(policy, "CodingSkills.FileInfo", relative, CodingToolAudit.HashArguments(path), true, info.Length, 0, watch, "large-file", path);
                    return $"[INFO {relative} kind=file bytes={info.Length} sha256=skipped lines=skipped eol=unknown]";
                }
                byte[] bytes = File.ReadAllBytes(resolved.FullPath);
                string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (IsBinary(bytes))
                {
                    Audit(policy, "CodingSkills.FileInfo", relative, CodingToolAudit.HashArguments(path), true, bytes.Length, 0, watch, "binary", path);
                    return $"[INFO {relative} kind=file bytes={bytes.Length} sha256={hash} lines=skipped eol=binary]";
                }
                string text = DecodeUtf8(bytes, bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0);
                string eol = DetectEol(text);
                int lines = SplitDisplayLines(text).Length;
                Audit(policy, "CodingSkills.FileInfo", relative, CodingToolAudit.HashArguments(path), true, bytes.Length, 0, watch, "file", path);
                return $"[INFO {relative} kind=file bytes={bytes.Length} sha256={hash} lines={lines} eol={eol}]";
            }
            catch (Exception e) when (e is CodingPathException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return Error(policy, "CodingSkills.FileInfo", relative, CodingToolAudit.HashArguments(path), watch, e.Message, path);
            }
        }

        private static readonly ConcurrentDictionary<string, object> WriteLocks =
            new ConcurrentDictionary<string, object>(StringComparer.Ordinal);

        private static object GetWriteLock(string fullPath) =>
            WriteLocks.GetOrAdd(Path.GetFullPath(fullPath), _ => new object());

        private static void RequireWrites(CodingToolPolicy policy)
        {
            if (policy.ReadOnly) throw new CodingPathException("coding writes are disabled by the current policy");
            if (policy.Approval is null) throw new CodingPathException("coding writes require an approval sink");
        }

        private static int CountOccurrences(string text, string value)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

        private static string ReplaceFirst(string text, string oldText, string newText)
        {
            int index = text.IndexOf(oldText, StringComparison.Ordinal);
            return index < 0 ? text : text.Substring(0, index) + newText + text.Substring(index + oldText.Length);
        }

        private static byte[] EncodeUtf8(string text, bool bom)
        {
            byte[] body = Encoding.UTF8.GetBytes(text);
            if (!bom) return body;
            byte[] result = new byte[body.Length + 3];
            result[0] = 0xEF; result[1] = 0xBB; result[2] = 0xBF;
            body.CopyTo(result, 3);
            return result;
        }

        private static string BuildEditDiff(string relative, string before, string after)
        {
            string[] oldLines = before.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            string[] newLines = after.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            int prefix = 0;
            while (prefix < oldLines.Length && prefix < newLines.Length &&
                   string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal)) prefix++;
            int suffix = 0;
            while (suffix < oldLines.Length - prefix && suffix < newLines.Length - prefix &&
                   string.Equals(oldLines[oldLines.Length - 1 - suffix], newLines[newLines.Length - 1 - suffix], StringComparison.Ordinal)) suffix++;
            int removed = oldLines.Length - prefix - suffix;
            int added = newLines.Length - prefix - suffix;
            var builder = new StringBuilder();
            builder.Append("--- a/").Append(relative).Append('\n');
            builder.Append("+++ b/").Append(relative).Append('\n');
            builder.Append("@@ -").Append(prefix + 1).Append(',').Append(removed)
                .Append(" +").Append(prefix + 1).Append(',').Append(added).Append(" @@\n");
            for (int i = 0; i < removed; i++) AppendDiffLine(builder, '-', oldLines[prefix + i]);
            for (int i = 0; i < added; i++) AppendDiffLine(builder, '+', newLines[prefix + i]);
            return BoundDiff(builder.ToString());
        }

        private static string BuildCreateDiff(string relative, string content)
        {
            var builder = new StringBuilder();
            builder.Append("--- /dev/null\n+++ b/").Append(relative).Append('\n');
            string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++) AppendDiffLine(builder, '+', lines[i]);
            return BoundDiff(builder.ToString());
        }

        private static void AppendDiffLine(StringBuilder builder, char marker, string line)
        {
            builder.Append(marker);
            string text = line.Length <= MaximumDisplayLineCharacters ? line : line.Substring(0, MaximumDisplayLineCharacters) + "... [line truncated]";
            builder.Append(text).Append('\n');
        }

        private static string BoundDiff(string diff)
        {
            string[] lines = diff.Split('\n');
            if (lines.Length > 40) lines = lines.Take(40).ToArray();
            string bounded = string.Join('\n', lines);
            return bounded.Length <= 2_000 ? bounded : bounded.Substring(0, 2_000);
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int count = 1;
            foreach (char c in text) if (c == '\n') count++;
            if (text.EndsWith('\n')) count--;
            return count;
        }

        private static void WriteAtomicReplace(string fullPath, byte[] bytes)
        {
            string directory = Path.GetDirectoryName(fullPath) ?? "";
            string temp = Path.Combine(directory, "." + Path.GetFileName(fullPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
            string backup = Path.Combine(directory, "." + Path.GetFileName(fullPath) + ".bak-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }
                if (OperatingSystem.IsWindows())
                {
                    File.Replace(temp, fullPath, backup, ignoreMetadataErrors: true);
                    if (File.Exists(backup)) File.Delete(backup);
                }
                else
                {
                    File.Move(temp, fullPath, overwrite: true);
                }
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (File.Exists(backup)) File.Delete(backup);
            }
        }

        private static void WriteAtomicNew(string fullPath, byte[] bytes)
        {
            string directory = Path.GetDirectoryName(fullPath) ?? "";
            string temp = Path.Combine(directory, "." + Path.GetFileName(fullPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, fullPath);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static List<string> CollectFiles(CodingToolPolicy policy, string root, int maximumEntries,
            Stopwatch watch, out long entriesVisited, out bool truncated)
        {
            var files = new List<string>();
            entriesVisited = 0;
            truncated = false;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                if (entriesVisited >= maximumEntries || watch.ElapsedMilliseconds > CodingToolPolicy.MaximumScanMilliseconds)
                {
                    truncated = true;
                    break;
                }
                string directory = pending.Pop();
                string[] entries;
                try { entries = Directory.GetFileSystemEntries(directory); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                Array.Sort(entries, StringComparer.Ordinal);
                for (int i = entries.Length - 1; i >= 0; i--)
                {
                    string entry = entries[i];
                    entriesVisited++;
                    if (entriesVisited > maximumEntries)
                    {
                        truncated = true;
                        break;
                    }
                    FileAttributes attributes;
                    try { attributes = File.GetAttributes(entry); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                    string relative = CodingPathResolver.RelativeTo(policy, entry);
                    if (policy.IsDenied(relative)) continue;
                    if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                    else files.Add(entry);
                }
            }
            return files;
        }

        private static bool IsBinary(byte[] bytes)
        {
            int limit = Math.Min(bytes.Length, 8 * 1024);
            for (int i = 0; i < limit; i++)
            {
                if (bytes[i] == 0) return true;
            }
            return false;
        }

        private static string DecodeUtf8(byte[] bytes, int start)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes, start, bytes.Length - start);
        }

        private static string DetectEol(string text)
        {
            int crlf = 0, lf = 0, cr = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                    else cr++;
                }
                else if (text[i] == '\n') lf++;
            }
            if (crlf > 0 && lf == 0 && cr == 0) return "crlf";
            if (lf > 0 && crlf == 0 && cr == 0) return "lf";
            if (cr > 0 && crlf == 0 && lf == 0) return "cr";
            if (crlf == 0 && lf == 0 && cr == 0) return "lf";
            return "mixed";
        }

        private static string[] SplitDisplayLines(string text)
        {
            string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (normalized.Length == 0) return Array.Empty<string>();
            string[] lines = normalized.Split('\n');
            if (lines.Length > 0 && lines[^1].Length == 0)
                Array.Resize(ref lines, lines.Length - 1);
            return lines;
        }

        private static void AuditWrite(CodingToolPolicy policy, string tool, string relative, string beforeHash,
            string afterHash, long bytes, Stopwatch watch, string approvalId, string message, params object[] arguments)
        {
            policy.Audit.Record(new CodingToolAuditRecord
            {
                Tool = tool,
                RelativePath = relative,
                ArgsSha256 = CodingToolAudit.HashArguments(arguments.Select(value => value?.ToString()).ToArray()),
                Ok = true,
                FileSha256Before = beforeHash,
                FileSha256After = afterHash,
                Bytes = bytes,
                DurationMs = watch.Elapsed.TotalMilliseconds,
                ApprovalId = approvalId,
                Message = message,
                TimestampUtc = DateTimeOffset.UtcNow,
            });
        }

        private static string NoPolicy() => "[ERROR] coding tools are disabled; no coding workspace policy is active";

        private static string Error(CodingToolPolicy policy, string tool, string relative, string argsHash,
            Stopwatch watch, string message, params object[] arguments)
        {
            Audit(policy, tool, relative, argsHash, false, 0, 0, watch, message, arguments);
            return "[ERROR] " + message;
        }

        private static void Audit(CodingToolPolicy policy, string tool, string relative, string hash, bool ok,
            long bytes, int matches, Stopwatch watch, string message, params object[] arguments)
        {
            string argsHash = arguments.Length == 0
                ? hash
                : CodingToolAudit.HashArguments(arguments.Select(value => value?.ToString()).ToArray());
            policy.Audit.Record(new CodingToolAuditRecord
            {
                Tool = tool,
                RelativePath = relative,
                ArgsSha256 = argsHash,
                Ok = ok,
                FileSha256Before = ok && tool == "CodingSkills.Read" ? hash : "",
                Bytes = bytes,
                Matches = matches,
                DurationMs = watch.Elapsed.TotalMilliseconds,
                Message = message,
                TimestampUtc = DateTimeOffset.UtcNow,
            });
        }
    }
}
