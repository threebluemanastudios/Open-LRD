using System.Globalization;
using System.Text;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.Skills
{
    /// <summary>Read-only, bounded knowledge-graph functions exposed to the tool dispatcher.</summary>
    public static class KnowledgeSkills
    {
        private const int MaximumItems = 16;
        private const int MaximumOutputCharacters = 4096;

        /// <summary>Searches trusted sentences and their provenance. Staged text is never included by this tool.</summary>
        [FunctionCapability(isDeterministic: false)]
        public static string SearchSentences(string query) =>
            new KnowledgeRetriever(LRD_Core.Instance).Retrieve(query, includeUntrusted: false,
                maxResults: MaximumItems, maxCharacters: MaximumOutputCharacters);

        /// <summary>Returns up to 16 trusted sentences in a trusted group, in sentence-ID order.</summary>
        [FunctionCapability(isDeterministic: false)]
        public static string GetGroupSentences(string groupId)
        {
            Guid id = ParseId(groupId, nameof(groupId));
            GroupBox? group = LRD_Core.Instance.GetTrustedGroupBox(id);
            if (group == null) return string.Empty;
            var output = new StringBuilder();
            foreach (Guid sentenceId in (group.GetSentenceIDs() ?? new List<Guid>()).OrderBy(value => value).Take(MaximumItems))
            {
                AppendBounded(output, $"[TRUSTED][GROUP id={id:D}][SENTENCE id={sentenceId:D}] " +
                    $"{LRD_Core.Instance.ReconstructSentenceText(sentenceId)}\n");
            }
            return output.ToString();
        }

        /// <summary>Searches trusted node labels, target IDs, kinds, and reconstructed word/sentence text.</summary>
        [FunctionCapability(isDeterministic: false)]
        public static string SearchGraphNodes(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) throw new ArgumentException("A node query is required.", nameof(query));
            string normalized = query.Trim();
            var output = new StringBuilder();
            foreach (Node node in LRD_Core.Instance.GetTrustedNodes(limit: 128))
            {
                Guid targetId = node.GetTargetID();
                string text = node.GetTargetKind() == NodeTargetKind.Sentence
                    ? LRD_Core.Instance.ReconstructSentenceText(targetId)
                    : node.GetTargetKind() == NodeTargetKind.Word
                        ? LRD_Core.Instance.ReconstructWordText(targetId)
                        : string.Empty;
                string searchable = $"{node.GetLabel()} {targetId:D} {node.GetTargetKind()} {text}";
                if (!searchable.Contains(normalized, StringComparison.OrdinalIgnoreCase)) continue;
                AppendBounded(output, $"[TRUSTED][NODE id={node.GetNodeID():D} kind={node.GetTargetKind()} " +
                    $"target={targetId:D} label={node.GetLabel() ?? ""}] {text}\n");
                if (output.Length >= MaximumOutputCharacters) break;
            }
            return output.ToString();
        }

        /// <summary>Returns a bounded deterministic snapshot of a trusted node's incoming and outgoing links.</summary>
        [FunctionCapability(isDeterministic: false)]
        public static string GetNodeLinks(string nodeId)
        {
            Guid id = ParseId(nodeId, nameof(nodeId));
            var output = new StringBuilder();
            IEnumerable<NodeLink> links = LRD_Core.Instance.GetOutgoingLinks(id, limit: MaximumItems)
                .Concat(LRD_Core.Instance.GetIncomingLinks(id, limit: MaximumItems))
                .OrderBy(link => link.Provenance.AssertionId)
                .ThenBy(link => link.SourceNodeId)
                .ThenBy(link => link.TargetNodeId)
                .Take(MaximumItems);
            foreach (NodeLink link in links)
            {
                AppendBounded(output, $"[TRUSTED][LINK assertion={link.Provenance.AssertionId:D} relation={link.RelationType} " +
                    $"confidence={link.Weight.ToString("R", CultureInfo.InvariantCulture)}] " +
                    $"{link.SourceNodeId:D} -> {link.TargetNodeId:D}\n");
            }
            return output.ToString();
        }

        /// <summary>Finds the best bounded path between two trusted nodes and returns its assertion IDs.</summary>
        [FunctionCapability(isDeterministic: false)]
        public static string FindBestGraphPath(string sourceNodeId, string targetNodeId)
        {
            Guid source = ParseId(sourceNodeId, nameof(sourceNodeId));
            Guid target = ParseId(targetNodeId, nameof(targetNodeId));
            var options = new LinkLearningOptions(1.0, 100.0, 0.5, 0.0, 1.0, 6, 8192);
            LinkPathSearchResult result = LRD_Core.Instance.FindBestLinkPath(source, target, options);
            if (result.Best == null) return string.Empty;
            return $"[TRUSTED][PATH source={source:D} target={target:D} " +
                $"score={result.Score.ToString("R", CultureInfo.InvariantCulture)}] " +
                string.Join(" -> ", result.Best.AssertionIds.Select(id => id.ToString("D")));
        }

        private static Guid ParseId(string value, string parameterName)
        {
            if (!Guid.TryParse(value, out Guid id) || id == Guid.Empty)
                throw new ArgumentException("A non-empty GUID is required.", parameterName);
            return id;
        }

        private static void AppendBounded(StringBuilder output, string value)
        {
            if (output.Length >= MaximumOutputCharacters) return;
            int remaining = MaximumOutputCharacters - output.Length;
            output.Append(value.Length <= remaining ? value : value[..remaining]);
        }
    }
}
