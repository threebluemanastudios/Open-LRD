using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning.Consensus;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class TrustPathTests
    {
        private const string ApproveJson = "{\"verdict\":\"APPROVE\",\"confidence\":0.9,\"normalized_claim\":\"claim\",\"rationale\":\"ok\",\"contradictions\":[]}";
        private const string RejectJson = "{\"verdict\":\"REJECT\",\"confidence\":0.9,\"normalized_claim\":\"claim\",\"rationale\":\"no\",\"contradictions\":[]}";

        public static void RunAll()
        {
            Run("Trust path: symbol promotion commits through the core and audits", TestSymbolPromotion);
            Run("Trust path: sentence subgraph promotes dependencies atomically", TestSentenceSubgraphPromotion);
            Run("Trust path: output gate blocks before any network call", TestOutputGateBlocks);
            Run("Trust path: denylisted claim is refused", TestDenylist);
            Run("Trust path: same-family or malformed consensus retains the candidate", TestFailClosedConsensus);
            Run("Trust path: direct conflict is quarantined", TestConflictQuarantine);
            Run("Trust path: quota is per turn, per run, and refunded on refusal", TestQuota);
            Run("Trust path: a candidate removed before commit is stale", TestStaleCandidate);
            Run("Trust path: audit log appends parseable JSON lines across runs", TestAuditLog);
            Run("Trust path: operator confirmation is the explicit fallback", TestOperatorFallback);
            Run("Trust path: missing classification is diagnosed before the network", TestMissingClassification);
        }

        private static void TestSymbolPromotion()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("abc", senseId);
            Guid symbolId = FirstSymbol(core, sentenceId);
            var sinkRecords = new List<TrustPromotionRecord>();
            var service = CreateService(new StubHandler(_ => Json(Gateway(ApproveJson))), sinkRecords.Add);
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.Symbol, symbolId).GetAwaiter().GetResult();

            Assert(outcome.Status == TrustPromotionStatus.Promoted, "symbol should be promoted: " + outcome.Message);
            Assert(outcome.Reason == TrustPromotionReason.Approved, "approved reason is recorded");
            Assert(core.GetTrustedSymbolBox(symbolId) is not null, "symbol is trusted");
            Assert(outcome.TrustedIds.Contains(symbolId), "added id includes the symbol");
            Assert(outcome.Record is not null && outcome.Record.FirstVerdict?.Verdict == ConsensusVerdict.Approve,
                "audit record captures both verdicts");
            Assert(sinkRecords.Count == 1 && service.Records.Count == 1, "audit sink and log each receive one record");
        }

        private static void TestSentenceSubgraphPromotion()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("hello", senseId);
            SentenceBox sentence = core.GetUntrustedSentenceBox(sentenceId)!;
            List<Guid> wordIds = sentence.GetWords()!;
            List<Guid> symbolIds = wordIds.SelectMany(id => core.GetUntrustedWordBox(id)!.GetSymbols()!).Distinct().ToList();
            Guid usageId = AddUsage(core);
            foreach (Guid wordId in wordIds)
                Assert(core.UpdateUntrustedWord(wordId, senseId, usageId, PartOfSpeech.Noun), "test word classification updates");

            var service = CreateService(new StubHandler(_ => Json(Gateway(ApproveJson))));
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.SentenceSubgraph, sentenceId)
                .GetAwaiter().GetResult();

            Assert(outcome.Status == TrustPromotionStatus.Promoted, "sentence subgraph should promote: " + outcome.Message);
            Assert(core.GetTrustedSentenceBox(sentenceId) is not null, "sentence is trusted");
            Assert(wordIds.All(id => core.GetTrustedWordBox(id) is not null), "words are trusted");
            Assert(symbolIds.All(id => core.GetTrustedSymbolBox(id) is not null), "symbols are trusted");
            Assert(outcome.TrustedIds.Contains(sentenceId) && wordIds.All(outcome.TrustedIds.Contains),
                "audit lists the promoted subgraph");
            Guid? recordedGroupId = outcome.Record?.ProvenanceGroupId;
            Guid? recordedSourceId = outcome.Record?.ProvenanceSourceId;
            Assert(recordedGroupId.HasValue && recordedSourceId.HasValue,
                "audit records provenance group and source");
            Guid groupId = recordedGroupId!.Value;
            Guid sourceId = recordedSourceId!.Value;
            GroupBox? group = core.GetTrustedGroupBox(groupId);
            SourceBox? source = core.GetTrustedSourceBox(sourceId);
            Assert(group is not null && group.ContainsSentence(sentenceId), "sentence joins the provenance group");
            Assert(source is not null && (source.GetGroupingIDs() ?? new List<Guid>()).Contains(groupId),
                "provenance group joins the source");
        }

        private static void TestOutputGateBlocks()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("Process.Start", senseId);
            var handler = new StubHandler(_ => Json(Gateway(ApproveJson)));
            var service = CreateService(handler);
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.SentenceSubgraph, sentenceId)
                .GetAwaiter().GetResult();

            Assert(outcome.Status == TrustPromotionStatus.Retained, "blocked candidate stays untrusted");
            Assert(outcome.Reason == TrustPromotionReason.OutputGateRejected, "gate rejection is named");
            Assert(handler.Calls == 0, "no network call runs for a blocked claim");
        }

        private static void TestDenylist()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("abc", senseId);
            Guid symbolId = FirstSymbol(core, sentenceId);
            var handler = new StubHandler(_ => Json(Gateway(ApproveJson)));
            var service = CreateService(handler);
            service.DenyClaimText("a");
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.Symbol, symbolId).GetAwaiter().GetResult();

            Assert(outcome.Reason == TrustPromotionReason.ClaimDenied, "denylisted claim is refused");
            Assert(handler.Calls == 0, "denylisted claim never reaches the network");
        }

        private static void TestFailClosedConsensus()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("abc", senseId);
            Guid symbolId = FirstSymbol(core, sentenceId);

            var sameFamily = new[]
            {
                ConsensusDefaults.GatewayPrimary,
                new ConsensusProviderOptions
                {
                    Transport = ConsensusTransport.OpenCodeGateway,
                    ModelId = "other-model",
                    Family = ConsensusDefaults.GatewayPrimary.Family,
                },
            };
            var service = new TrustPromotionService(new ExternalModelClient(new HttpClient(new StubHandler(
                _ => Json(Gateway(ApproveJson))))), sameFamily);
            TrustPromotionOutcome sameFamilyOutcome = service.PromoteAsync(TrustCandidateKind.Symbol, symbolId)
                .GetAwaiter().GetResult();
            Assert(sameFamilyOutcome.Status == TrustPromotionStatus.Retained, "same-family pair cannot promote");
            Assert(core.GetTrustedSymbolBox(symbolId) is null, "candidate remains untrusted");

            var malformed = CreateService(new StubHandler(_ => Json(Gateway("not json"))));
            TrustPromotionOutcome malformedOutcome = malformed.PromoteAsync(TrustCandidateKind.Symbol, symbolId)
                .GetAwaiter().GetResult();
            Assert(malformedOutcome.Reason == TrustPromotionReason.TransportError, "malformed JSON is a transport error");
            Assert(core.GetTrustedSymbolBox(symbolId) is null, "malformed verdict never promotes");
        }

        private static void TestConflictQuarantine()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("abc", senseId);
            Guid symbolId = FirstSymbol(core, sentenceId);
            var service = CreateService(new StubHandler(index => Json(Gateway(index == 0 ? ApproveJson : RejectJson))));
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.Symbol, symbolId)
                .GetAwaiter().GetResult();

            Assert(outcome.Status == TrustPromotionStatus.ConflictQuarantined, "direct conflict quarantines");
            Assert(outcome.Reason == TrustPromotionReason.ConflictQuarantine, "conflict reason is named");
            Assert(core.GetTrustedSymbolBox(symbolId) is null, "conflicted candidate stays untrusted");
            Assert(outcome.Record?.Status == TrustPromotionStatus.ConflictQuarantined, "audit records quarantine");
        }

        private static void TestQuota()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid firstSymbol = FirstSymbol(core, ConversationCodec.StageText("abc", senseId));
            Guid secondSymbol = FirstSymbol(core, ConversationCodec.StageText("xyz", senseId));
            var service = CreateService(new StubHandler(_ => Json(Gateway(ApproveJson))));

            TrustPromotionOutcome first = service.PromoteAsync(TrustCandidateKind.Symbol, firstSymbol).GetAwaiter().GetResult();
            Assert(first.Approved, "first trust fits the quota");
            TrustPromotionOutcome second = service.PromoteAsync(TrustCandidateKind.Symbol, secondSymbol).GetAwaiter().GetResult();
            Assert(second.Reason == TrustPromotionReason.QuotaExhausted, "second trust in one turn is refused");

            service.BeginTurn();
            TrustPromotionOutcome third = service.PromoteAsync(TrustCandidateKind.Symbol, secondSymbol).GetAwaiter().GetResult();
            Assert(third.Approved, "a new turn restores the per-turn quota");

            var rejected = CreateService(new StubHandler(index => Json(Gateway(index < 2 ? RejectJson : ApproveJson))));
            TrustPromotionOutcome denied = rejected.PromoteAsync(TrustCandidateKind.Symbol,
                FirstSymbol(core, ConversationCodec.StageText("qrs", senseId))).GetAwaiter().GetResult();
            Assert(denied.Reason == TrustPromotionReason.ConsensusRejected, "rejection is recorded");
            TrustPromotionOutcome retry = rejected.PromoteAsync(TrustCandidateKind.Symbol,
                FirstSymbol(core, ConversationCodec.StageText("tuv", senseId))).GetAwaiter().GetResult();
            Assert(retry.Approved, "refunded quota allows another attempt in the same turn");
        }

        private static void TestStaleCandidate()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("hello", senseId);
            Guid usageId = AddUsage(core);
            foreach (Guid wordId in core.GetUntrustedSentenceBox(sentenceId)!.GetWords()!)
                Assert(core.UpdateUntrustedWord(wordId, senseId, usageId, PartOfSpeech.Noun), "test word classification updates");
            var service = CreateService(new StubHandler(_ =>
            {
                core.RemoveUntrustedSentence(sentenceId);
                return Json(Gateway(ApproveJson));
            }));
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.SentenceSubgraph, sentenceId)
                .GetAwaiter().GetResult();
            Assert(outcome.Reason == TrustPromotionReason.StaleCandidate, "removed candidate is stale: " + outcome.Message);
            Assert(core.GetTrustedSentenceBox(sentenceId) is null, "stale candidate is not trusted");
        }

        private static void TestMissingClassification()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("hello", senseId);
            var handler = new StubHandler(_ => Json(Gateway(ApproveJson)));
            var service = CreateService(handler);
            TrustPromotionOutcome outcome = service.PromoteAsync(TrustCandidateKind.SentenceSubgraph, sentenceId)
                .GetAwaiter().GetResult();
            Assert(outcome.Reason == TrustPromotionReason.MissingTrustedDependency,
                "unclassified dependencies are named: " + outcome.Message);
            Assert(handler.Calls == 0, "missing dependencies do not reach the network");
            Assert(core.GetTrustedSentenceBox(sentenceId) is null, "candidate stays untrusted");
        }

        private static void TestOperatorFallback()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            Guid sentenceId = ConversationCodec.StageText("abc", senseId);
            Guid symbolId = FirstSymbol(core, sentenceId);
            var handler = new StubHandler(_ => Json(Gateway(RejectJson)));

            var approving = new TrustPromotionService(
                new ExternalModelClient(new HttpClient(handler)), ConsensusDefaults.GatewayFreePair,
                auditSink: null, operatorApproval: _ => true);
            TrustPromotionOutcome approved = approving.PromoteAsync(TrustCandidateKind.Symbol, symbolId)
                .GetAwaiter().GetResult();
            Assert(approved.Status == TrustPromotionStatus.Promoted, "operator can approve after model rejection");
            Assert(approved.Reason == TrustPromotionReason.OperatorApproved, "operator approval has its own reason");
            Assert(core.GetTrustedSymbolBox(symbolId) is not null, "operator-approved symbol is trusted");

            Guid secondSymbol = FirstSymbol(core, ConversationCodec.StageText("xyz", senseId));
            var declining = new TrustPromotionService(
                new ExternalModelClient(new HttpClient(new StubHandler(_ => Json(Gateway(RejectJson))))),
                ConsensusDefaults.GatewayFreePair, auditSink: null, operatorApproval: _ => false);
            TrustPromotionOutcome denied = declining.PromoteAsync(TrustCandidateKind.Symbol, secondSymbol)
                .GetAwaiter().GetResult();
            Assert(denied.Status == TrustPromotionStatus.Retained, "operator denial retains the candidate");

            Guid conflictSymbol = FirstSymbol(core, ConversationCodec.StageText("qrs", senseId));
            var conflict = new TrustPromotionService(
                new ExternalModelClient(new HttpClient(new StubHandler(index => Json(Gateway(index == 0 ? ApproveJson : RejectJson))))),
                ConsensusDefaults.GatewayFreePair, auditSink: null, operatorApproval: _ => true);
            TrustPromotionOutcome quarantined = conflict.PromoteAsync(TrustCandidateKind.Symbol, conflictSymbol)
                .GetAwaiter().GetResult();
            Assert(quarantined.Status == TrustPromotionStatus.ConflictQuarantined,
                "operator cannot override a direct model conflict");
        }

        private static void TestAuditLog()
        {
            LRD_Core core = PrepareCore();
            Guid senseId = AddSense(core);
            string directory = Path.Combine(Path.GetTempPath(), "open-lrd-trust-audit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "trust-audit.jsonl");
            try
            {
                var firstLog = new TrustPromotionAuditLog(path);
                var firstService = new TrustPromotionService(
                    new ExternalModelClient(new HttpClient(new StubHandler(_ => Json(Gateway(ApproveJson))))),
                    ConsensusDefaults.GatewayFreePair, firstLog.Append);
                TrustPromotionOutcome first = firstService.PromoteAsync(TrustCandidateKind.Symbol,
                    FirstSymbol(core, ConversationCodec.StageText("abc", senseId))).GetAwaiter().GetResult();
                Assert(first.Approved && firstLog.LastError is null, "first audit write succeeds");

                var secondLog = new TrustPromotionAuditLog(path);
                var secondService = new TrustPromotionService(
                    new ExternalModelClient(new HttpClient(new StubHandler(_ => Json(Gateway(ApproveJson))))),
                    ConsensusDefaults.GatewayFreePair, secondLog.Append);
                TrustPromotionOutcome second = secondService.PromoteAsync(TrustCandidateKind.Symbol,
                    FirstSymbol(core, ConversationCodec.StageText("xyz", senseId))).GetAwaiter().GetResult();
                Assert(second.Approved, "second promotion succeeds");

                string[] lines = File.ReadAllLines(path).Where(line => line.Length > 0).ToArray();
                Assert(lines.Length == 2, "one line is appended per promotion across log instances");
                using JsonDocument document = JsonDocument.Parse(lines[0]);
                JsonElement root = document.RootElement;
                Assert(root.GetProperty("candidate_kind").GetString() == "Symbol", "audit records candidate kind");
                Assert(root.GetProperty("status").GetString() == "Promoted", "audit records final status");
                Assert(root.GetProperty("reason").GetString() == "Approved", "audit records the reason");
                Assert(root.GetProperty("models").GetArrayLength() == 2, "audit records both models");
                Assert(root.GetProperty("trusted_ids_added").GetArrayLength() >= 1, "audit records trusted ids");
                Assert(root.GetProperty("first_verdict").GetProperty("verdict").GetString() == "APPROVE",
                    "audit records the parsed verdict");
                Assert(lines.All(line => !line.Contains("Authorization", StringComparison.Ordinal) &&
                    !line.Contains("secret", StringComparison.OrdinalIgnoreCase)), "audit contains no credentials");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static LRD_Core PrepareCore()
        {
            LRD_Core core = LRD_Core.Instance;
            core.ResetCore();
            OutputGateTests.InitCoreWithTestGate(core);
            return core;
        }

        private static Guid AddSense(LRD_Core core)
        {
            Guid senseId = Guid.NewGuid();
            Assert(core.AddTrustedSense(new SenseBox(senseId)), "test sense should register");
            return senseId;
        }

        private static Guid AddUsage(LRD_Core core)
        {
            Guid usageId = Guid.NewGuid();
            Assert(core.AddTrustedUsage(new UsageBox(usageId)), "test usage should register");
            return usageId;
        }

        private static Guid FirstSymbol(LRD_Core core, Guid sentenceId)
        {
            SentenceBox sentence = core.GetUntrustedSentenceBox(sentenceId)!;
            Guid wordId = sentence.GetWords()![0];
            return core.GetUntrustedWordBox(wordId)!.GetSymbols()![0];
        }

        private static TrustPromotionService CreateService(StubHandler handler,
            Action<TrustPromotionRecord>? sink = null) =>
            new TrustPromotionService(new ExternalModelClient(new HttpClient(handler)),
                ConsensusDefaults.GatewayFreePair, sink);

        private static string Gateway(string text) =>
            "{\"data\":{\"text\":" + JsonSerializer.Serialize(text) + "}}";

        private static HttpResponseMessage Json(string body) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<int, HttpResponseMessage> responder;

            public StubHandler(Func<int, HttpResponseMessage> responder)
            {
                this.responder = responder;
            }

            public int Calls { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                int index = Calls++;
                return Task.FromResult(responder(index));
            }
        }
    }
}
