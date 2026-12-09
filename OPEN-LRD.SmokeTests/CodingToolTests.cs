using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OPEN_LRD.Reasoning.Tools;
using OPEN_LRD.Skills;

namespace OPEN_LRD.SmokeTests
{
    internal static class CodingToolTests
    {
        public static void RunAll()
        {
            Program.Run("Coding tools: registry, scalar exclusion, and fail-closed no-policy behavior", RegistryAndNoPolicy);
            Program.Run("Coding tools: root and path containment", RootAndPathSafety);
            Program.Run("Coding tools: deny globs", DenyGlobs);
            Program.Run("Coding tools: read ranges, hashes, BOM, EOL, and errors", ReadBehavior);
            Program.Run("Coding tools: read truncation and line caps", ReadBounds);
            Program.Run("Coding tools: glob and grep search", GlobAndGrep);
            Program.Run("Coding tools: grep and glob bounds", SearchBounds);
            Program.Run("Coding tools: audit ring and log omit content and roots", AuditBehavior);
            Program.Run("Coding tools: allowlist entries and pinned hashes", AllowlistAndPins);
            Program.Run("Coding tools: ToolRunner resolves the coding allowlist under an active policy", ToolRunnerIntegration);
            Program.Run("Coding tools: approved edit preserves BOM/EOL and audits hashes", EditBehavior);
            Program.Run("Coding tools: edit hash, match, approval, and write-toggle refusals", EditRefusals);
            Program.Run("Coding tools: create is approved and never overwrites", CreateBehavior);
            Program.Run("Coding tools: directory listing and file info are bounded", ListAndInfoBehavior);
        }

        private static void RegistryAndNoPolicy()
        {
            var keys = MathFunctionDispatcher.GetFunctionCapabilities()
                .Where(capability => capability.FunctionKey.StartsWith("CodingSkills.", StringComparison.Ordinal))
                .ToList();
            Program.Assert(keys.Select(key => key.FunctionKey).OrderBy(key => key).SequenceEqual(new[]
                {
                    "CodingSkills.Create", "CodingSkills.Edit", "CodingSkills.FileInfo", "CodingSkills.Glob",
                    "CodingSkills.Grep", "CodingSkills.ListDirectory", "CodingSkills.Read"
                }), "Seven coding tools must be discoverable.");
            Program.Assert(keys.All(key => !key.IsDeterministic), "Coding tools must be non-deterministic.");
            Program.Assert(!MathFunctionDispatcher.GetScalarExpressionFunctionKeys().Any(key => key.StartsWith("CodingSkills.", StringComparison.Ordinal)),
                "Coding tools must not be callable from scalar expressions.");
            Program.Assert(!MathFunctionDispatcher.GetDiscoveryDiagnostics().Any(line => line.Contains("CodingSkills", StringComparison.Ordinal)),
                "CodingSkills discovery must not be rejected.");

            string root = NewRoot();
            try
            {
                File.WriteAllText(Path.Combine(root, "a.txt"), "alpha\n");
                Program.Assert(CodingSkills.Read("a.txt", 1, 1)[0] == '[', "A coding call without a policy must be refused.");
                using (CodingToolPolicy.Use(CodingToolPolicy.Create(root)))
                {
                    Program.Assert(CodingSkills.Read("a.txt", 1, 1).Contains("alpha", StringComparison.Ordinal),
                        "An ambient policy must enable coding reads.");
                }
                Program.Assert(CodingSkills.Read("a.txt", 1, 1).Contains("disabled", StringComparison.Ordinal),
                    "The policy must clear after the scope is disposed.");
            }
            finally { Delete(root); }
        }

        private static void RootAndPathSafety()
        {
            string root = NewRoot();
            string outside = NewRoot();
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "src"));
                File.WriteAllText(Path.Combine(root, "src", "a.txt"), "needle\n");
                File.WriteAllText(Path.Combine(outside, "secret.txt"), "outside\n");
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));
                Program.Assert(CodingSkills.Read("src/a.txt", 1, 1).Contains("needle", StringComparison.Ordinal), "valid path");
                foreach (string bad in new[] { "../secret.txt", "/etc/passwd", "C:/secret.txt", "src\\a.txt", "src//a.txt", "src/./a.txt", "src/../src/a.txt", "src/a:b.txt", "", new string('a', 600) })
                {
                    Program.Assert(CodingSkills.Read(bad, 1, 1).StartsWith("[ERROR]", StringComparison.Ordinal), $"path should be refused: {bad}");
                }

                string link = Path.Combine(root, "link.txt");
                try
                {
                    File.CreateSymbolicLink(link, Path.Combine(outside, "secret.txt"));
                    Program.Assert(CodingSkills.Read("link.txt", 1, 1).Contains("symlink", StringComparison.OrdinalIgnoreCase), "symlink escape");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }

                string fileAsRoot = Path.Combine(root, "src", "a.txt");
                Program.AssertThrows<ArgumentException>(() => CodingToolPolicy.Create(fileAsRoot), "a file cannot be a workspace");
                Program.AssertThrows<ArgumentException>(() => CodingToolPolicy.Create(Path.Combine(root, "missing")), "missing workspace");
                string fsRoot = Path.GetPathRoot(Directory.GetCurrentDirectory()) ?? "/";
                Program.AssertThrows<ArgumentException>(() => CodingToolPolicy.Create(fsRoot), "filesystem root");
            }
            finally { Delete(root); Delete(outside); }
        }

        private static void DenyGlobs()
        {
            string root = NewRoot();
            try
            {
                string[] denied = { ".git/config", ".env", "bin/x.cs", "obj/x.cs", "OPEN-LRD/Config/output-gate.json", "weights.a12", "key.pem" };
                foreach (string relative in denied)
                {
                    string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, "secret\n");
                }
                File.WriteAllText(Path.Combine(root, "allowed.cs"), "class A {}\n");
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));
                foreach (string relative in denied)
                    Program.Assert(CodingSkills.Read(relative, 1, 1).StartsWith("[ERROR]", StringComparison.Ordinal), $"denied path: {relative}");
                Program.Assert(CodingSkills.Read("allowed.cs", 1, 1).Contains("class A", StringComparison.Ordinal), "normal source allowed");
            }
            finally { Delete(root); }
        }

        private static void ReadBehavior()
        {
            string root = NewRoot();
            try
            {
                string bom = Path.Combine(root, "bom.txt");
                File.WriteAllBytes(bom, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("one\r\ntwo\r\n")).ToArray());
                File.WriteAllText(Path.Combine(root, "mix.txt"), "a\r\nb\nc\rd");
                File.WriteAllBytes(Path.Combine(root, "binary.bin"), new byte[] { 1, 0, 2 });
                File.WriteAllBytes(Path.Combine(root, "bad.txt"), new byte[] { 0xC3, 0x28 });
                File.WriteAllBytes(Path.Combine(root, "empty.txt"), Array.Empty<byte>());
                Directory.CreateDirectory(Path.Combine(root, "dir"));
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));

                string read = CodingSkills.Read("bom.txt", 1, 2);
                string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(bom))).ToLowerInvariant();
                Program.Assert(read.Contains("bom=true", StringComparison.Ordinal) && read.Contains("eol=crlf", StringComparison.Ordinal), "BOM and CRLF header");
                Program.Assert(read.Contains("sha256=" + hash, StringComparison.Ordinal), "raw-byte hash");
                Program.Assert(!read.Contains('\uFEFF'), "BOM is not content");
                Program.Assert(CodingSkills.Read("mix.txt", 1, 10).Contains("eol=mixed", StringComparison.Ordinal), "mixed EOL");
                Program.Assert(CodingSkills.Read("empty.txt", 1, 1).Contains("lines 0-0 of 0", StringComparison.Ordinal), "empty file");
                Program.Assert(CodingSkills.Read("binary.bin", 1, 1).Contains("binary", StringComparison.OrdinalIgnoreCase), "binary refused");
                Program.Assert(CodingSkills.Read("bad.txt", 1, 1).StartsWith("[ERROR]", StringComparison.Ordinal), "invalid UTF-8 refused");
                Program.Assert(CodingSkills.Read("dir", 1, 1).Contains("directory", StringComparison.OrdinalIgnoreCase), "directory refused");
                Program.Assert(CodingSkills.Read("missing.txt", 1, 1).Contains("not found", StringComparison.OrdinalIgnoreCase), "missing file");
            }
            finally { Delete(root); }
        }

        private static void ReadBounds()
        {
            string root = NewRoot();
            try
            {
                var content = new StringBuilder();
                for (int i = 1; i <= 420; i++) content.Append(i).Append(':').Append(new string('x', 500)).Append('\n');
                File.WriteAllText(Path.Combine(root, "long.txt"), content.ToString());
                File.WriteAllText(Path.Combine(root, "wide.txt"), new string('y', 600) + "\n");
                File.WriteAllBytes(Path.Combine(root, "big.txt"), new byte[CodingToolPolicy.MaximumFileBytes + 1]);
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));
                string truncated = CodingSkills.Read("long.txt", 1, 400);
                Program.Assert(truncated.Contains("[TRUNCATED nextStartLine=", StringComparison.Ordinal), "read truncation");
                Program.Assert(truncated.Length <= 4_100, "read result bound");
                Program.Assert(CodingSkills.Read("wide.txt", 1, 1).Contains("line truncated", StringComparison.Ordinal), "line width cap");
                Program.Assert(CodingSkills.Read("big.txt", 1, 1).Contains("1 MiB", StringComparison.Ordinal), "oversized file refused");
                Program.Assert(CodingSkills.Read("long.txt", 0, 1).StartsWith("[ERROR]", StringComparison.Ordinal), "startLine bound");
                Program.Assert(CodingSkills.Read("long.txt", 1, 401).StartsWith("[ERROR]", StringComparison.Ordinal), "maxLines bound");
            }
            finally { Delete(root); }
        }

        private static void GlobAndGrep()
        {
            string root = NewRoot();
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "src", "sub"));
                Directory.CreateDirectory(Path.Combine(root, "bin"));
                File.WriteAllText(Path.Combine(root, "src", "a.cs"), "needle\r\nsecond\r\nNeedle\r\n");
                File.WriteAllText(Path.Combine(root, "src", "sub", "b.cs"), "context\nneedle\n");
                File.WriteAllText(Path.Combine(root, "src", "c.txt"), "needle\n");
                File.WriteAllText(Path.Combine(root, "bin", "skip.cs"), "needle\n");
                File.WriteAllText(Path.Combine(root, ".env"), "needle\n");
                File.WriteAllBytes(Path.Combine(root, "src", "binary.cs"), new byte[] { 0, 1, 2 });
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));

                string all = CodingSkills.Glob("**/*.cs", 20);
                Program.Assert(all.Contains("src/a.cs", StringComparison.Ordinal) && all.Contains("src/sub/b.cs", StringComparison.Ordinal), "recursive glob");
                Program.Assert(!all.Contains("bin/skip.cs", StringComparison.Ordinal), "denied directory pruned");
                string current = CodingSkills.Glob("src/*.cs", 20);
                Program.Assert(current.Contains("src/a.cs", StringComparison.Ordinal) && !current.Contains("src/sub/b.cs", StringComparison.Ordinal), "single-level glob");
                Program.Assert(CodingSkills.Glob("src/?.cs", 20).Contains("src/a.cs", StringComparison.Ordinal), "question wildcard");
                Program.Assert(CodingSkills.Glob("../*.cs", 20).StartsWith("[ERROR]", StringComparison.Ordinal), "rooted glob refused");

                string grep = CodingSkills.Grep("needle", "src", "**/*.cs", caseSensitive: true, maxMatches: 20, contextLines: 1);
                Program.Assert(grep.Contains("[FILE src/a.cs sha256=", StringComparison.Ordinal), "grep groups and hashes by file");
                Program.Assert(grep.Contains("[FILE src/sub/b.cs sha256=", StringComparison.Ordinal), "grep recursive");
                Program.Assert(!grep.Contains("bin/skip.cs", StringComparison.Ordinal), "grep prunes denied paths");
                Program.Assert(!grep.Contains("second", StringComparison.Ordinal) || grep.Contains("context", StringComparison.Ordinal), "context lines");
                string lower = CodingSkills.Grep("Needle", "src", "*.cs", caseSensitive: false, maxMatches: 20, contextLines: 0);
                Program.Assert(lower.Contains("src/a.cs", StringComparison.Ordinal), "case-insensitive grep");
                Program.Assert(CodingSkills.Grep("(?=needle)", "src", "**/*.cs", true, 20, 0).StartsWith("[ERROR]", StringComparison.Ordinal),
                    "non-backtracking unsupported construct is refused");
                Program.Assert(CodingSkills.Grep("needle", ".env", "", true, 20, 0).StartsWith("[ERROR]", StringComparison.Ordinal), "denied grep path");
                Program.Assert(CodingSkills.Grep("missing-literal", "src", "**/*.cs", true, 20, 0).Contains("no matches", StringComparison.Ordinal), "no matches");
            }
            finally { Delete(root); }
        }

        private static void SearchBounds()
        {
            string root = NewRoot();
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "src"));
                for (int i = 0; i < 12; i++) File.WriteAllText(Path.Combine(root, "src", $"f{i}.cs"), "needle\n");
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));
                string grep = CodingSkills.Grep("needle", "src", "*.cs", true, 3, 0);
                Program.Assert(grep.Contains("[TRUNCATED matches=3]", StringComparison.Ordinal), "grep match cap");
                Program.Assert(CodingSkills.Grep("needle", "src", "*.cs", true, 101, 0).StartsWith("[ERROR]", StringComparison.Ordinal), "grep maxMatches bound");
                string glob = CodingSkills.Glob("src/*.cs", 5);
                Program.Assert(glob.Contains("[TRUNCATED entries=", StringComparison.Ordinal), "glob result cap");
            }
            finally { Delete(root); }
        }

        private static void AuditBehavior()
        {
            string root = NewRoot();
            try
            {
                File.WriteAllText(Path.Combine(root, "a.txt"), "alpha\n");
                string log = Path.Combine(root, "audit.jsonl");
                CodingToolPolicy policy = CodingToolPolicy.Create(root, log);
                using (CodingToolPolicy.Use(policy))
                {
                    Program.Assert(CodingSkills.Read("a.txt", 1, 1).Contains("alpha", StringComparison.Ordinal), "audited read");
                    Program.Assert(CodingSkills.Read("../escape", 1, 1).StartsWith("[ERROR]", StringComparison.Ordinal), "audited refusal");
                }
                IReadOnlyList<CodingToolAuditRecord> records = policy.Audit.Snapshot();
                Program.Assert(records.Count == 2, "one audit record per call");
                Program.Assert(records[0].RelativePath == "a.txt" && records[0].Ok, "relative path and outcome recorded");
                Program.Assert(records[0].ArgsSha256.Length == 64 && !records[0].Message.Contains("alpha", StringComparison.Ordinal), "hashed args, no content");
                Program.Assert(records[1].RelativePath == "" && !records[1].Ok, "refusals audited without paths");
                Program.Assert(!File.ReadAllText(log).Contains(root, StringComparison.Ordinal), "audit log omits absolute root");
                var tiny = new CodingToolAudit();
                for (int i = 0; i < CodingToolAudit.RingCapacity + 10; i++)
                {
                    tiny.Record(new CodingToolAuditRecord { Tool = "CodingSkills.Read", RelativePath = "a", ArgsSha256 = "", Message = "x" });
                }
                Program.Assert(tiny.Snapshot().Count == CodingToolAudit.RingCapacity, "ring buffer bounded");
            }
            finally { Delete(root); }
        }

        private static void AllowlistAndPins()
        {
            string root = FindRepoRoot();
            byte[] bytes = File.ReadAllBytes(Path.Combine(root, "OPEN-LRD", "Config", "tool-allowlist.json"));
            string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            const string pinned = "2bb37c72ed3ee6b8443939ed37aa7765bc86f2785e5b84734e9dc000431ab693";
            Program.Assert(hash == pinned, $"allowlist hash {hash} does not match the pin");
            HashSet<string> registered = MathFunctionDispatcher.GetFunctionCapabilities()
                .Select(capability => capability.FunctionKey).ToHashSet(StringComparer.Ordinal);
            ToolAllowlist allowlist = ToolAllowlist.Load(bytes, pinned, registered);
            Program.Assert(allowlist.Count <= ToolAllowlist.MaximumEntries, "allowlist capacity");
            foreach (string key in new[] { "CodingSkills.Read", "CodingSkills.Grep", "CodingSkills.Glob", "CodingSkills.Edit", "CodingSkills.Create", "CodingSkills.ListDirectory", "CodingSkills.FileInfo", "ScratchpadSkills.Stage" })
                Program.Assert(allowlist.Find(key) is not null, $"allowlist entry {key}");
            Program.Assert(allowlist.Find("CodingSkills.Edit")!.Effect == DictionaryToolEffect.Write, "Edit is a write effect.");
            Program.Assert(!new DictionaryToolPolicy(false, false).Allows(DictionaryToolEffect.Write), "Writes are off by default.");
            Program.Assert(new DictionaryToolPolicy(false, false, true).Allows(DictionaryToolEffect.Write), "Writes need the explicit flag.");
            foreach (string file in new[]
                     {
                         Path.Combine("OPEN-LRD.Desktop", "Services", "CoreEngineService.cs"),
                         Path.Combine("tools", "QualityGate", "Runner.cs"),
                         Path.Combine("tools", "QualityGate", "Program.cs")
                     })
            {
                string source = File.ReadAllText(Path.Combine(root, file));
                Program.Assert(source.Contains(pinned, StringComparison.Ordinal), $"pinned hash missing in {file}");
            }
        }

        private static void ToolRunnerIntegration()
        {
            string root = NewRoot();
            try
            {
                File.WriteAllText(Path.Combine(root, "a.txt"), "hello\n");
                string repo = FindRepoRoot();
                byte[] bytes = File.ReadAllBytes(Path.Combine(repo, "OPEN-LRD", "Config", "tool-allowlist.json"));
                HashSet<string> registered = MathFunctionDispatcher.GetFunctionCapabilities()
                    .Select(capability => capability.FunctionKey).ToHashSet(StringComparer.Ordinal);
                ToolAllowlist allowlist = ToolAllowlist.Load(bytes,
                    "2bb37c72ed3ee6b8443939ed37aa7765bc86f2785e5b84734e9dc000431ab693", registered);
                var runner = new ToolRunner(allowlist);
                IReadOnlyList<ToolCall> calls = ToolCallProtocol.Find(
                    "<tool_call>{\"name\":\"CodingSkills.Read\",\"args\":{\"path\":\"a.txt\",\"startLine\":1,\"maxLines\":1}}</tool_call>");
                Program.Assert(calls.Count == 1, "tool call parse");
                using (CodingToolPolicy.Use(CodingToolPolicy.Create(root)))
                {
                    ToolOutcome outcome = runner.Run(calls[0]);
                    Program.Assert(outcome.Ok && outcome.Payload.Contains("hello", StringComparison.Ordinal), "ToolRunner dispatches coding reads");
                }
            }
            finally { Delete(root); }
        }

        private static void EditBehavior()
        {
            string root = NewRoot();
            try
            {
                string path = Path.Combine(root, "a.cs");
                byte[] body = Encoding.UTF8.GetBytes("one\r\ntwo\r\n");
                byte[] original = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray();
                File.WriteAllBytes(path, original);
                string before = Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant();
                var approval = new TestApproval(true);
                CodingToolPolicy policy = CodingToolPolicy.Create(root, null, enableWrites: true, approval);
                using var scope = CodingToolPolicy.Use(policy);
                string result = CodingSkills.Edit("a.cs", "two", "three", before, replaceAll: false);
                Program.Assert(result.StartsWith("[EDIT a.cs sha256Before=" + before, StringComparison.Ordinal), "edit header");
                byte[] after = File.ReadAllBytes(path);
                Program.Assert(after[0] == 0xEF && after[1] == 0xBB && after[2] == 0xBF, "BOM preserved");
                Program.Assert(Encoding.UTF8.GetString(after, 3, after.Length - 3) == "one\r\nthree\r\n", "CRLF and replacement preserved");
                Program.Assert(approval.Requests.Count == 1 && approval.Requests[0].Operation == "EDIT" &&
                               approval.Requests[0].Diff.Contains("three", StringComparison.Ordinal), "approval request");
                CodingToolAuditRecord record = policy.Audit.Snapshot().Single(item => item.Tool == "CodingSkills.Edit");
                Program.Assert(record.Ok && record.ApprovalId == approval.Requests[0].ApprovalId &&
                               record.FileSha256Before == before, "write audit");
            }
            finally { Delete(root); }
        }

        private static void EditRefusals()
        {
            string root = NewRoot();
            try
            {
                string path = Path.Combine(root, "a.txt");
                File.WriteAllText(path, "alpha beta alpha\n");
                string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
                var approval = new TestApproval(false);
                CodingToolPolicy writes = CodingToolPolicy.Create(root, null, enableWrites: true, approval);
                using (CodingToolPolicy.Use(writes))
                {
                    Program.Assert(CodingSkills.Edit("a.txt", "alpha", "x", hash, false).Contains("matched 2", StringComparison.Ordinal), "multiple match refusal");
                    Program.Assert(CodingSkills.Edit("a.txt", "missing", "x", hash, false).Contains("zero matches", StringComparison.Ordinal), "zero match refusal");
                    Program.Assert(CodingSkills.Edit("a.txt", "alpha", "x", new string('0', 64), false).Contains("hash mismatch", StringComparison.Ordinal), "hash mismatch");
                    string denied = CodingSkills.Edit("a.txt", "alpha", "x", hash, true);
                    Program.Assert(denied.Contains("approval denied", StringComparison.Ordinal), "denied approval");
                    Program.Assert(File.ReadAllText(path) == "alpha beta alpha\n", "refusals leave the file unchanged");
                }
                using (CodingToolPolicy.Use(CodingToolPolicy.Create(root)))
                    Program.Assert(CodingSkills.Edit("a.txt", "alpha", "x", hash, true).Contains("disabled", StringComparison.Ordinal), "write toggle off");
                using (CodingToolPolicy.Use(CodingToolPolicy.Create(root, null, enableWrites: true, approval: null)))
                    Program.Assert(CodingSkills.Edit("a.txt", "alpha", "x", hash, true).Contains("disabled", StringComparison.Ordinal), "missing approval denies writes");
            }
            finally { Delete(root); }
        }

        private static void CreateBehavior()
        {
            string root = NewRoot();
            try
            {
                var approval = new TestApproval(true);
                CodingToolPolicy policy = CodingToolPolicy.Create(root, null, enableWrites: true, approval);
                using (CodingToolPolicy.Use(policy))
                {
                    string result = CodingSkills.Create("new.txt", "hello\nworld");
                    Program.Assert(result.StartsWith("[CREATE new.txt sha256=", StringComparison.Ordinal) && result.Contains("lines=2", StringComparison.Ordinal), "create result");
                    Program.Assert(File.ReadAllText(Path.Combine(root, "new.txt")) == "hello\nworld", "created content");
                    Program.Assert(CodingSkills.Create("new.txt", "again").Contains("already exists", StringComparison.Ordinal), "create refuses overwrite");
                    Program.Assert(CodingSkills.Create("../escape.txt", "x").StartsWith("[ERROR]", StringComparison.Ordinal), "create containment");
                    Program.Assert(CodingSkills.Create(".env", "x").Contains("denied", StringComparison.Ordinal), "create deny glob");
                }
                CodingToolAuditRecord record = policy.Audit.Snapshot().Single(item => item.Tool == "CodingSkills.Create" && item.Ok);
                Program.Assert(record.FileSha256After.Length == 64 && record.ApprovalId == approval.Requests[0].ApprovalId, "create audit");
            }
            finally { Delete(root); }
        }

        private static void ListAndInfoBehavior()
        {
            string root = NewRoot();
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "src", "sub"));
                File.WriteAllText(Path.Combine(root, "src", "a.cs"), "line1\r\nline2\r\n");
                File.WriteAllText(Path.Combine(root, "src", "b.txt"), "b");
                File.WriteAllText(Path.Combine(root, "src", ".env"), "secret");
                using var scope = CodingToolPolicy.Use(CodingToolPolicy.Create(root));
                string listing = CodingSkills.ListDirectory("src", 20);
                Program.Assert(listing.Contains("D src/sub/", StringComparison.Ordinal) && listing.Contains("F src/a.cs", StringComparison.Ordinal), "listing kinds");
                Program.Assert(!listing.Contains(".env", StringComparison.Ordinal), "listing prunes denied entries");
                Program.Assert(CodingSkills.ListDirectory("src/a.cs", 20).StartsWith("[ERROR]", StringComparison.Ordinal), "listing refuses files");
                Program.Assert(CodingSkills.ListDirectory("src", 201).StartsWith("[ERROR]", StringComparison.Ordinal), "listing bound");
                string info = CodingSkills.FileInfo("src/a.cs");
                string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, "src", "a.cs")))).ToLowerInvariant();
                Program.Assert(info.Contains("kind=file", StringComparison.Ordinal) && info.Contains("sha256=" + hash, StringComparison.Ordinal) &&
                               info.Contains("lines=2", StringComparison.Ordinal) && info.Contains("eol=crlf", StringComparison.Ordinal), "file info");
                Program.Assert(CodingSkills.FileInfo("src").Contains("kind=directory", StringComparison.Ordinal), "directory info");
                Program.Assert(CodingSkills.FileInfo("missing").StartsWith("[ERROR]", StringComparison.Ordinal), "missing info");
            }
            finally { Delete(root); }
        }

        private sealed class TestApproval : ICodingWriteApproval
        {
            private readonly bool allow;
            internal TestApproval(bool allow) => this.allow = allow;
            internal List<CodingWriteApprovalRequest> Requests { get; } = new();
            public bool Approve(CodingWriteApprovalRequest request)
            {
                Requests.Add(request);
                return allow;
            }
        }

        private static string NewRoot()
        {
            string path = Path.Combine(Path.GetTempPath(), "open-lrd-coding-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void Delete(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { }
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir is not null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "OPEN-LRD.slnx"))) return dir.FullName;
                    dir = dir.Parent;
                }
            }
            throw new DirectoryNotFoundException("Could not find OPEN-LRD.slnx.");
        }
    }
}
