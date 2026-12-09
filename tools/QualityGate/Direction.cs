using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OPEN_LRD;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning;

namespace QualityGate
{
    internal sealed class DirectionItem
    {
        public string Id { get; set; } = "";
        public string Problem { get; set; } = "";
        public string Answer { get; set; } = "";
        public string AnswerType { get; set; } = "number";
        public string Reasoning { get; set; } = "";
        public double Outcome { get; set; }
    }

    internal sealed class DirectionItemResult
    {
        public string Id { get; set; } = "";
        public string ProblemNodeId { get; set; } = "";
        public string AnswerNodeId { get; set; } = "";
        public string Label { get; set; } = "";
        public string AssertionId { get; set; } = "";
        public double Outcome { get; set; }
        public double InitialConfidence { get; set; }
        public double UpdatedConfidence { get; set; }
        public int Hops { get; set; }
        public bool Applied { get; set; }
        public bool PathChanged { get; set; }
        public double PathScoreAfter { get; set; }
        public double BaseCost { get; set; }
        public double Penalty { get; set; }
    }

    internal sealed class DirectionReport
    {
        public string Mode { get; set; } = "direction";
        public bool LabelRanking { get; set; }
        public double LearningRate { get; set; }
        public int Items { get; set; }
        public int CorrectItems { get; set; }
        public int IncorrectItems { get; set; }
        public int CorrectDirection { get; set; }
        public int IncorrectDirection { get; set; }
        public int Applied { get; set; }
        public int PathChanges { get; set; }
        public bool PersistenceVerified { get; set; }
        public string PersistenceStore { get; set; } = "";
        public List<DirectionItemResult> Results { get; set; } = new List<DirectionItemResult>();
    }

    internal static class DirectionHarness
    {
        public const double LearningRate = 0.05;
        public const double InitialWeight = 0.5;
        public const double PenaltyThreshold = 0.5;

        public static LinkLearningOptions CreateOptions(bool labelRanking)
        {
            IReadOnlyDictionary<string, double>? ranking = labelRanking
                ? new Dictionary<string, double>(StringComparer.Ordinal) { ["step"] = Math.Log(2.0) }
                : null;
            return new LinkLearningOptions(
                costWeight: 1.0,
                maxCost: 10.0,
                penaltyThreshold: PenaltyThreshold,
                penaltyStep: 0.2,
                penaltyDecay: 0.5,
                maxHops: 4,
                maxRelaxations: 1_000_000,
                labelRanking: ranking);
        }

        public static DirectionReport Apply(LRD_Core core, IReadOnlyList<DirectionItem> items, bool labelRanking)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentNullException.ThrowIfNull(items);
            LinkLearningOptions options = CreateOptions(labelRanking);
            var report = new DirectionReport
            {
                LabelRanking = labelRanking,
                LearningRate = LearningRate,
                Items = items.Count,
            };

            using (core.SuspendPresentationRecalculation())
            {
                foreach (DirectionItem item in items)
                {
                    string problemText = item.Problem + "\n\n[c12-problem:" + item.Id + "]";
                    string answerText = item.Answer + "\n\n[c12-answer:" + item.Id + "]";
                    Guid problemTarget = core.StageTrustedText(problemText);
                    Guid answerTarget = core.StageTrustedText(answerText);
                    Guid problem = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, problemTarget)?.GetNodeID()
                        ?? throw new InvalidOperationException($"Problem text for '{item.Id}' did not produce a trusted sentence node.");
                    Guid answer = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, answerTarget)?.GetNodeID()
                        ?? throw new InvalidOperationException($"Answer text for '{item.Id}' did not produce a trusted sentence node.");
                    string label = "step:" + item.Id + ":" + CompactReasoning(item.Reasoning);
                    if (!core.AddReasoningLink(problem, answer, NodeRelationType.Custom, InitialWeight, label))
                        throw new InvalidOperationException($"Could not add the problem-to-answer edge for item '{item.Id}'.");

                    double initial = core.GetAggregatedLinkConfidence(problem, answer, NodeRelationType.Custom);
                    LinkPathSearchResult before = core.FindBestLinkPath(problem, answer, options);
                    LinkFeedbackResult feedback = core.ApplyOutcomeFeedback(
                        problem, answer, item.Outcome, LearningRate, options);
                    double updated = core.GetAggregatedLinkConfidence(problem, answer, NodeRelationType.Custom);
                    LinkPathSearchResult after = core.FindBestLinkPath(problem, answer, options);
                    bool pathChanged = !SamePath(before.Best, after.Best);
                    Guid assertionId = Guid.Empty;
                    foreach (NodeLink link in core.GetOutgoingLinks(problem))
                    {
                        if (link.TargetNodeId == answer && link.RelationType == NodeRelationType.Custom &&
                            string.Equals(link.Label, label, StringComparison.Ordinal))
                        {
                            assertionId = link.Provenance.AssertionId;
                            break;
                        }
                    }
                    LinkCost? cost = assertionId == Guid.Empty ? null : core.GetLinkCost(assertionId);

                    if (item.Outcome >= PenaltyThreshold)
                    {
                        report.CorrectItems++;
                        if (updated > initial) report.CorrectDirection++;
                    }
                    else
                    {
                        report.IncorrectItems++;
                        if (updated < initial) report.IncorrectDirection++;
                    }
                    if (feedback.Applied) report.Applied++;
                    if (pathChanged) report.PathChanges++;

                    report.Results.Add(new DirectionItemResult
                    {
                        Id = item.Id,
                        ProblemNodeId = problem.ToString("D"),
                        AnswerNodeId = answer.ToString("D"),
                        Label = label,
                        AssertionId = assertionId.ToString("D"),
                        Outcome = item.Outcome,
                        InitialConfidence = initial,
                        UpdatedConfidence = updated,
                        Hops = after.Best?.Hops ?? 0,
                        Applied = feedback.Applied,
                        PathChanged = pathChanged,
                        PathScoreAfter = after.Score,
                        BaseCost = cost?.Base ?? 0.0,
                        Penalty = cost?.Penalty ?? 0.0,
                    });
                }
            }
            return report;
        }

        public static void SelfTest()
        {
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                var items = new List<DirectionItem>
                {
                    new() { Id = "correct", Problem = "2 + 2", Answer = "4", Outcome = 1.0, Reasoning = "add" },
                    new() { Id = "wrong", Problem = "3 + 3", Answer = "7", Outcome = 0.0, Reasoning = "guess" },
                };
                DirectionReport report = Apply(core, items, labelRanking: true);
                if (report.CorrectDirection != 1 || report.IncorrectDirection != 1)
                    throw new InvalidOperationException("Synthetic feedback did not move both directions.");
                if (report.PathChanges != 0)
                    throw new InvalidOperationException("Single-edge paths must not change.");

                string directory = Path.Combine(Path.GetTempPath(), "open-lrd-direction-selftest-" + Guid.NewGuid().ToString("N"));
                try
                {
                    core.StreamTrustedDictionariesToDisk(directory, replaceExisting: false);
                    core.ResetCore();
                    core.InitializeCore();
                    core.OpenDiskStore(directory);
                    core.MaterializeDiskStore();
                    LinkLearningOptions options = CreateOptions(labelRanking: true);
                    foreach (DirectionItemResult item in report.Results)
                    {
                        Guid problem = Guid.Parse(item.ProblemNodeId);
                        Guid answer = Guid.Parse(item.AnswerNodeId);
                        double confidence = core.GetAggregatedLinkConfidence(problem, answer, NodeRelationType.Custom);
                        LinkPathSearchResult path = core.FindBestLinkPath(problem, answer, options);
                        LinkCost? cost = core.GetLinkCost(Guid.Parse(item.AssertionId));
                        if (confidence != item.UpdatedConfidence || path.Score != item.PathScoreAfter ||
                            (cost?.Base ?? 0.0) != item.BaseCost || (cost?.Penalty ?? 0.0) != item.Penalty)
                            throw new InvalidOperationException("Synthetic direction state did not round-trip exactly.");
                    }
                }
                finally
                {
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
            }
            finally
            {
                core.ResetCore();
            }
        }

        private static string CompactReasoning(string text)
        {
            string compact = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return compact.Length <= 80 ? compact : compact.Substring(0, 80);
        }

        private static bool SamePath(LinkPathCandidate? left, LinkPathCandidate? right)
        {
            if (left is null || right is null) return left is null && right is null;
            return left.AssertionIds.SequenceEqual(right.AssertionIds);
        }
    }
}
