using System.Globalization;
using System.Text;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Builds bounded pre-turn context from core knowledge. Trusted and staged records are always labelled,
    /// staged records are opt-in, and output order is deterministic for a stable graph snapshot.
    /// </summary>
    internal sealed class KnowledgeRetriever
    {
        internal const int DefaultMaxResults = 8;
        internal const int DefaultMaxCharacters = 4096;
        private const int CandidateScanLimit = 128;
        private readonly LRD_Core core;

        internal KnowledgeRetriever(LRD_Core core)
        {
            this.core = core ?? throw new ArgumentNullException(nameof(core));
        }

        /// <summary>
        /// Retrieves matching trusted/staged sentences, source/group provenance, conversations, incident links,
        /// and best paths between matched trusted sentence nodes. At most 128 records per source are scanned,
        /// 32 results are returned, and output is clipped to maxCharacters.
        /// </summary>
        internal string Retrieve(string query, bool includeUntrusted = false,
            int maxResults = DefaultMaxResults, int maxCharacters = DefaultMaxCharacters)
        {
            if (string.IsNullOrWhiteSpace(query)) throw new ArgumentException("A retrieval query is required.", nameof(query));
            if (maxResults < 1 || maxResults > 32) throw new ArgumentOutOfRangeException(nameof(maxResults));
            if (maxCharacters < 1 || maxCharacters > 65536) throw new ArgumentOutOfRangeException(nameof(maxCharacters));
            string[] terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(term => term.ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (terms.Length == 0) return string.Empty;

            var candidates = new List<Candidate>();
            foreach (Guid sentenceId in core.GetTrustedTargetIds(NodeTargetKind.Sentence, CandidateScanLimit))
            {
                string text = core.ReconstructSentenceText(sentenceId);
                int score = Score(text, terms);
                if (score > 0) candidates.Add(new Candidate(0, score, sentenceId, true, text));
            }
            if (includeUntrusted)
            {
                foreach (Guid sentenceId in core.GetUntrustedSentenceIds(CandidateScanLimit))
                {
                    string text = core.ReconstructSentenceText(sentenceId);
                    int score = Score(text, terms);
                    if (score > 0) candidates.Add(new Candidate(1, score, sentenceId, false, text));
                }
            }
            foreach (Guid conversationId in core.GetTextConversationIds(CandidateScanLimit))
            {
                ConversationText? conversation = core.GetTextConversation(conversationId);
                if (conversation == null) continue;
                ConversationSymbolic? symbolic = core.GetSymbolicConversation(conversationId);
                foreach (KeyValuePair<UInt128, string> entry in conversation.GetTextArray().OrderBy(entry => entry.Key).Take(CandidateScanLimit))
                {
                    bool staged = symbolic?.GetSymbolicById(entry.Key)?.Any(id => core.GetUntrustedSentenceBox(id) != null) == true;
                    if (staged && !includeUntrusted) continue;
                    int score = Score(entry.Value, terms);
                    if (score > 0)
                    {
                        candidates.Add(new Candidate(staged ? 3 : 2, score, conversationId, !staged, entry.Value, entry.Key));
                    }
                }
            }

            List<Candidate> selected = candidates
                .OrderBy(candidate => candidate.Kind)
                .ThenByDescending(candidate => candidate.Score)
                .ThenBy(candidate => candidate.Id)
                .ThenBy(candidate => candidate.EntryId)
                .Take(maxResults)
                .ToList();
            var output = new BoundedText(maxCharacters);
            var trustedSentenceNodeIds = new List<Guid>();
            foreach (Candidate candidate in selected)
            {
                if (candidate.Kind is 2 or 3)
                {
                    string conversationTrust = candidate.Trusted ? "[TRUSTED]" : "[UNTRUSTED/STAGED]";
                    output.AppendLine($"{conversationTrust}[CONVERSATION id={candidate.Id:D} entry={candidate.EntryId}] {candidate.Text}");
                    continue;
                }
                string trust = candidate.Trusted ? "[TRUSTED]" : "[UNTRUSTED/STAGED]";
                output.Append($"[SENTENCE id={candidate.Id:D}] ", trust);
                if (candidate.Trusted)
                {
                    AppendSentenceProvenance(output, candidate.Id);
                    Node? node = core.GetTrustedNodeByTarget(NodeTargetKind.Sentence, candidate.Id);
                    if (node != null) trustedSentenceNodeIds.Add(node.GetNodeID());
                }
                output.AppendLine(candidate.Text);
            }

            foreach (Guid nodeId in trustedSentenceNodeIds.Take(4))
            {
                foreach (NodeLink link in core.GetOutgoingLinks(nodeId, limit: 2)
                             .Concat(core.GetIncomingLinks(nodeId, limit: 2))
                             .OrderBy(link => link.Provenance.AssertionId)
                             .Take(4))
                {
                    output.AppendLine($"[TRUSTED][LINK assertion={link.Provenance.AssertionId:D} relation={link.RelationType} " +
                        $"confidence={link.Weight.ToString("R", CultureInfo.InvariantCulture)}] " +
                        $"{link.SourceNodeId:D} -> {link.TargetNodeId:D}");
                }
            }
            AppendBestPaths(output, trustedSentenceNodeIds.Distinct().Take(4).ToList());
            return output.ToString();
        }

        private void AppendSentenceProvenance(BoundedText output, Guid sentenceId)
        {
            foreach (Guid groupId in core.GetTrustedGroupsContainingSentence(sentenceId).OrderBy(id => id).Take(8))
            {
                GroupBox? group = core.GetTrustedGroupBox(groupId);
                output.Append($"[GROUP id={groupId:D} name={group?.GetGroupingName() ?? ""}] ");
                foreach (Guid sourceId in core.GetTrustedSourcesContainingGroup(groupId).OrderBy(id => id).Take(8))
                {
                    SourceBox? source = core.GetTrustedSourceBox(sourceId);
                    output.Append($"[SOURCE id={sourceId:D} name={source?.GetSourceName() ?? ""}] ");
                }
            }
        }

        private void AppendBestPaths(BoundedText output, IReadOnlyList<Guid> nodeIds)
        {
            var options = new LinkLearningOptions(1.0, 100.0, 0.5, 0.0, 1.0, 4, 4096);
            for (int source = 0; source < nodeIds.Count; source++)
            {
                for (int target = source + 1; target < nodeIds.Count; target++)
                {
                    LinkPathSearchResult result = core.FindBestLinkPath(nodeIds[source], nodeIds[target], options);
                    if (result.Best == null) continue;
                    output.AppendLine($"[TRUSTED][PATH source={nodeIds[source]:D} target={nodeIds[target]:D} " +
                        $"score={result.Score.ToString("R", CultureInfo.InvariantCulture)}] " +
                        string.Join(" -> ", result.Best.AssertionIds.Select(id => id.ToString("D"))));
                    if (output.IsFull) return;
                }
            }
        }

        private static int Score(string text, IEnumerable<string> terms)
        {
            string upper = text.ToUpperInvariant();
            return terms.Count(term => upper.Contains(term, StringComparison.Ordinal));
        }

        private sealed record Candidate(int Kind, int Score, Guid Id, bool Trusted, string Text, UInt128? EntryId = null);

        private sealed class BoundedText
        {
            private readonly int maximum;
            private readonly StringBuilder text = new StringBuilder();
            internal BoundedText(int maximum) => this.maximum = maximum;
            internal bool IsFull => text.Length >= maximum;
            internal void Append(string value, string prefix = "")
            {
                if (IsFull) return;
                int remaining = maximum - text.Length;
                string combined = prefix + value;
                text.Append(combined.Length <= remaining ? combined : combined[..remaining]);
            }
            internal void AppendLine(string value)
            {
                Append(value);
                if (!IsFull) text.Append('\n');
            }
            public override string ToString() => text.ToString();
        }
    }
}
