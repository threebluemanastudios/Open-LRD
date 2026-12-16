using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.PhysicsSim.Bridge
{
    /// <summary>Where imported graph-lattice layout coordinates came from.</summary>
    public enum GraphLatticeImportLayoutSource
    {
        /// <summary>Layout positions were copied from the source OPEN-LRD node presentations.</summary>
        ExistingCoreLayout = 0,

        /// <summary>Layout positions were computed deterministically from the imported topology.</summary>
        ComputedBfsLayout = 1,
    }

    /// <summary>Layout-coordinate selection mode for a graph-lattice subgraph import.</summary>
    public enum GraphLatticeImportLayoutMode
    {
        /// <summary>Use existing core presentation positions when every selected node has one; otherwise compute.</summary>
        Auto = 0,

        /// <summary>Require existing core presentation positions for every selected node.</summary>
        ExistingCoreLayout = 1,

        /// <summary>Always compute deterministic BFS ring layout positions from the imported topology.</summary>
        ComputedBfsLayout = 2,
    }

    /// <summary>
    /// Options controlling deterministic selection, edge aggregation, and layout coordinates when importing a
    /// real OPEN-LRD trusted graph slice as a graph-lattice topology.
    /// </summary>
    public sealed class GraphLatticeImportOptions
    {
        /// <summary>Maximum number of lattice nodes to import. Defaults to 256.</summary>
        public int MaxNodes { get; init; } = 256;

        /// <summary>Maximum number of collapsed undirected lattice edges to import. Defaults to 1024.</summary>
        public int MaxEdges { get; init; } = 1024;

        /// <summary>Maximum undirected link hops from seed nodes during selection. Defaults to 2.</summary>
        public int MaxHops { get; init; } = 2;

        /// <summary>Optional trusted graph node IDs used as deterministic BFS seeds. Null/empty selects in node order.</summary>
        public IReadOnlyCollection<Guid>? SeedNodeIds { get; init; }

        /// <summary>Optional allowed node target kinds; null/empty allows every kind.</summary>
        public IReadOnlyCollection<NodeTargetKind>? TargetKinds { get; init; }

        /// <summary>Optional allowed link relation types; null/empty allows every relation.</summary>
        public IReadOnlyCollection<NodeRelationType>? RelationTypes { get; init; }

        /// <summary>Optional case-insensitive link author filter.</summary>
        public string? AuthorFilter { get; init; }

        /// <summary>Minimum link weight included (inclusive). Defaults to 0; non-positive weights are skipped.</summary>
        public double MinimumWeight { get; init; }

        /// <summary>Layout coordinate source mode. Defaults to <see cref="GraphLatticeImportLayoutMode.Auto"/>.</summary>
        public GraphLatticeImportLayoutMode LayoutMode { get; init; } = GraphLatticeImportLayoutMode.Auto;
    }

    /// <summary>One imported undirected lattice edge mapped from one or more directed OPEN-LRD assertions.</summary>
    public sealed class GraphLatticeImportedEdge
    {
        internal GraphLatticeImportedEdge(int edgeIndex, int nodeA, int nodeB, Guid nodeIdA, Guid nodeIdB, double baseWeight,
            IReadOnlyList<Guid> assertionIds, IReadOnlyList<NodeRelationType> relationTypes, IReadOnlyList<string?> labels)
        {
            EdgeIndex = edgeIndex;
            NodeA = nodeA;
            NodeB = nodeB;
            NodeIdA = nodeIdA;
            NodeIdB = nodeIdB;
            BaseWeight = baseWeight;
            AssertionIds = assertionIds;
            RelationTypes = relationTypes;
            Labels = labels;
        }

        /// <summary>Index of this edge in the imported topology.</summary>
        public int EdgeIndex { get; }

        /// <summary>First lattice node index (less than <see cref="NodeB"/>).</summary>
        public int NodeA { get; }

        /// <summary>Second lattice node index.</summary>
        public int NodeB { get; }

        /// <summary>Trusted graph node ID mapped to <see cref="NodeA"/>.</summary>
        public Guid NodeIdA { get; }

        /// <summary>Trusted graph node ID mapped to <see cref="NodeB"/>.</summary>
        public Guid NodeIdB { get; }

        /// <summary>Aggregated positive topology base weight (sum of selected assertion weights).</summary>
        public double BaseWeight { get; }

        /// <summary>Number of directed source assertions collapsed into this undirected edge.</summary>
        public int DirectedLinkCount => AssertionIds.Count;

        /// <summary>Source assertion IDs in deterministic assertion order.</summary>
        public IReadOnlyList<Guid> AssertionIds { get; }

        /// <summary>Source relation types in the same order as <see cref="AssertionIds"/>.</summary>
        public IReadOnlyList<NodeRelationType> RelationTypes { get; }

        /// <summary>Source link labels in the same order as <see cref="AssertionIds"/>.</summary>
        public IReadOnlyList<string?> Labels { get; }
    }

    /// <summary>
    /// Imported real OPEN-LRD subgraph mapped to a graph-lattice topology: deterministic node-index mapping,
    /// collapsed undirected edge mapping with source assertion provenance, and retained layout coordinates.
    /// </summary>
    public sealed class GraphLatticeSubgraphImport
    {
        private readonly ReadOnlyCollection<Guid> nodeIds;
        private readonly ReadOnlyCollection<NodeTargetKind> nodeKinds;
        private readonly ReadOnlyCollection<string?> nodeLabels;
        private readonly ReadOnlyCollection<GraphLatticeImportedEdge> importedEdges;
        private readonly ReadOnlyDictionary<Guid, int> nodeIndexByNodeId;

        internal GraphLatticeSubgraphImport(GraphLatticeTopology topology, IReadOnlyList<Guid> nodeIds,
            IReadOnlyList<NodeTargetKind> nodeKinds, IReadOnlyList<string?> nodeLabels,
            IReadOnlyList<GraphLatticeImportedEdge> importedEdges, GraphLatticeImportLayoutSource layoutSource)
        {
            Topology = topology;
            this.nodeIds = Array.AsReadOnly(new List<Guid>(nodeIds).ToArray());
            this.nodeKinds = Array.AsReadOnly(new List<NodeTargetKind>(nodeKinds).ToArray());
            this.nodeLabels = Array.AsReadOnly(new List<string?>(nodeLabels).ToArray());
            this.importedEdges = Array.AsReadOnly(new List<GraphLatticeImportedEdge>(importedEdges).ToArray());
            Dictionary<Guid, int> index = new Dictionary<Guid, int>(nodeIds.Count);
            for (int i = 0; i < nodeIds.Count; i++) index.Add(nodeIds[i], i);
            nodeIndexByNodeId = new ReadOnlyDictionary<Guid, int>(index);
            LayoutSource = layoutSource;
        }

        /// <summary>Imported lattice topology with deterministic layout coordinates.</summary>
        public GraphLatticeTopology Topology { get; }

        /// <summary>Trusted graph node ID for each lattice node index.</summary>
        public IReadOnlyList<Guid> NodeIds => nodeIds;

        /// <summary>Trusted node target kind for each lattice node index.</summary>
        public IReadOnlyList<NodeTargetKind> NodeKinds => nodeKinds;

        /// <summary>Trusted node label for each lattice node index (may be null).</summary>
        public IReadOnlyList<string?> NodeLabels => nodeLabels;

        /// <summary>Lattice node index for each trusted graph node ID.</summary>
        public IReadOnlyDictionary<Guid, int> NodeIndexByNodeId => nodeIndexByNodeId;

        /// <summary>Imported edge mappings in topology edge order.</summary>
        public IReadOnlyList<GraphLatticeImportedEdge> ImportedEdges => importedEdges;

        /// <summary>Source of the layout coordinates stored in <see cref="Topology"/>.</summary>
        public GraphLatticeImportLayoutSource LayoutSource { get; }

        /// <summary>Returns the trusted node ID mapped to a lattice node index.</summary>
        /// <param name="nodeIndex">Lattice node index.</param>
        public Guid GetNodeId(int nodeIndex)
        {
            if (nodeIndex < 0 || nodeIndex >= nodeIds.Count) throw new ArgumentOutOfRangeException(nameof(nodeIndex));
            return nodeIds[nodeIndex];
        }

        /// <summary>Returns the lattice node index mapped from a trusted node ID.</summary>
        /// <param name="nodeId">Trusted graph node ID.</param>
        public int GetNodeIndex(Guid nodeId)
        {
            if (!nodeIndexByNodeId.TryGetValue(nodeId, out int index))
                throw new KeyNotFoundException($"Node ID '{nodeId}' is not part of the imported subgraph.");
            return index;
        }

        /// <summary>Tries to resolve a trusted node ID to a lattice node index.</summary>
        /// <param name="nodeId">Trusted graph node ID.</param>
        /// <param name="nodeIndex">Resolved index when present.</param>
        public bool TryGetNodeIndex(Guid nodeId, out int nodeIndex) => nodeIndexByNodeId.TryGetValue(nodeId, out nodeIndex);
    }

    /// <summary>
    /// Imports a bounded, deterministic real OPEN-LRD trusted subgraph as a graph-lattice topology. Node IDs map
    /// to deterministic lattice indices, directed assertions collapse into undirected positive-weight edges, and
    /// layout coordinates come from existing core presentations or a deterministic BFS ring fallback.
    /// </summary>
    internal static class GraphLatticeGraphImport
    {
        internal static GraphLatticeSubgraphImport Import(LRD_Core core, GraphLatticeImportOptions? options = null)
        {
            if (core is null) throw new ArgumentNullException(nameof(core));
            options ??= new GraphLatticeImportOptions();
            ValidateOptions(options);

            TrustedKnowledgeGraphSnapshot snapshot = core.BuildTrustedKnowledgeGraphSnapshot();
            HashSet<NodeTargetKind>? targetKindFilter = options.TargetKinds is { Count: > 0 }
                ? new HashSet<NodeTargetKind>(options.TargetKinds)
                : null;
            HashSet<NodeRelationType>? relationFilter = options.RelationTypes is { Count: > 0 }
                ? new HashSet<NodeRelationType>(options.RelationTypes)
                : null;
            string? authorFilter = string.IsNullOrWhiteSpace(options.AuthorFilter) ? null : options.AuthorFilter.Trim();

            List<KnowledgeNodeSnapshot> eligibleNodes = new List<KnowledgeNodeSnapshot>();
            foreach (KnowledgeNodeSnapshot node in snapshot.Nodes)
            {
                if (targetKindFilter is not null && !targetKindFilter.Contains(node.TargetKind)) continue;
                eligibleNodes.Add(node);
            }
            eligibleNodes.Sort(CompareNodes);
            if (eligibleNodes.Count == 0)
                throw new InvalidOperationException("No trusted nodes match the graph-lattice import filters.");

            Dictionary<Guid, int> eligibleRank = new Dictionary<Guid, int>(eligibleNodes.Count);
            for (int i = 0; i < eligibleNodes.Count; i++) eligibleRank.Add(eligibleNodes[i].NodeId, i);

            int[][] adjacency = new int[eligibleNodes.Count][];
            List<int>[] neighborLists = new List<int>[eligibleNodes.Count];
            for (int i = 0; i < eligibleNodes.Count; i++) neighborLists[i] = new List<int>();
            foreach (NodeLink link in snapshot.Links)
            {
                if (!LinkPassesFilters(link, relationFilter, authorFilter, options.MinimumWeight)) continue;
                if (link.SourceNodeId == link.TargetNodeId) continue;
                if (!eligibleRank.TryGetValue(link.SourceNodeId, out int a) ||
                    !eligibleRank.TryGetValue(link.TargetNodeId, out int b))
                    continue;
                neighborLists[a].Add(b);
                neighborLists[b].Add(a);
            }
            for (int i = 0; i < neighborLists.Length; i++)
            {
                neighborLists[i].Sort();
                List<int> unique = new List<int>();
                int previous = -1;
                foreach (int value in neighborLists[i])
                {
                    if (value == previous) continue;
                    unique.Add(value);
                    previous = value;
                }
                adjacency[i] = unique.ToArray();
            }

            List<int> selectedRanks = SelectNodeRanks(eligibleNodes, eligibleRank, adjacency, options);
            List<KnowledgeNodeSnapshot> selectedNodes = new List<KnowledgeNodeSnapshot>(selectedRanks.Count);
            Dictionary<Guid, int> nodeIndexByNodeId = new Dictionary<Guid, int>(selectedRanks.Count);
            List<Guid> nodeIds = new List<Guid>(selectedRanks.Count);
            List<NodeTargetKind> nodeKinds = new List<NodeTargetKind>(selectedRanks.Count);
            List<string?> nodeLabels = new List<string?>(selectedRanks.Count);
            for (int i = 0; i < selectedRanks.Count; i++)
            {
                KnowledgeNodeSnapshot node = eligibleNodes[selectedRanks[i]];
                selectedNodes.Add(node);
                nodeIds.Add(node.NodeId);
                nodeKinds.Add(node.TargetKind);
                nodeLabels.Add(node.Label);
                nodeIndexByNodeId.Add(node.NodeId, i);
            }

            Dictionary<long, EdgeAccumulator> aggregated = new Dictionary<long, EdgeAccumulator>();
            foreach (NodeLink link in snapshot.Links)
            {
                if (!LinkPassesFilters(link, relationFilter, authorFilter, options.MinimumWeight)) continue;
                if (link.SourceNodeId == link.TargetNodeId) continue;
                if (!nodeIndexByNodeId.TryGetValue(link.SourceNodeId, out int source) ||
                    !nodeIndexByNodeId.TryGetValue(link.TargetNodeId, out int target))
                    continue;
                int a = Math.Min(source, target);
                int b = Math.Max(source, target);
                long key = ((long)a << 32) | (uint)b;
                if (!aggregated.TryGetValue(key, out EdgeAccumulator? accumulator))
                {
                    accumulator = new EdgeAccumulator(a, b);
                    aggregated.Add(key, accumulator);
                }
                accumulator.Weight += link.Weight;
                accumulator.AssertionIds.Add(link.Provenance.AssertionId);
                accumulator.RelationTypes.Add(link.RelationType);
                accumulator.Labels.Add(link.Label);
            }

            List<EdgeAccumulator> edgeCandidates = new List<EdgeAccumulator>(aggregated.Values);
            if (edgeCandidates.Count > options.MaxEdges)
            {
                edgeCandidates.Sort((left, right) =>
                {
                    int cmp = right.Weight.CompareTo(left.Weight);
                    if (cmp != 0) return cmp;
                    cmp = left.A.CompareTo(right.A);
                    return cmp != 0 ? cmp : left.B.CompareTo(right.B);
                });
                edgeCandidates.RemoveRange(options.MaxEdges, edgeCandidates.Count - options.MaxEdges);
            }
            edgeCandidates.Sort((left, right) =>
            {
                int cmp = left.A.CompareTo(right.A);
                return cmp != 0 ? cmp : left.B.CompareTo(right.B);
            });

            List<GraphLatticeEdge> topologyEdges = new List<GraphLatticeEdge>(edgeCandidates.Count);
            List<GraphLatticeImportedEdge> importedEdges = new List<GraphLatticeImportedEdge>(edgeCandidates.Count);
            for (int i = 0; i < edgeCandidates.Count; i++)
            {
                EdgeAccumulator edge = edgeCandidates[i];
                double weight = edge.Weight > 0.0 ? edge.Weight : 1e-6;
                topologyEdges.Add(new GraphLatticeEdge(edge.A, edge.B, weight));
                importedEdges.Add(new GraphLatticeImportedEdge(i, edge.A, edge.B, nodeIds[edge.A], nodeIds[edge.B], weight,
                    edge.AssertionIds.AsReadOnly(), edge.RelationTypes.AsReadOnly(), edge.Labels.AsReadOnly()));
            }

            Dictionary<Guid, Vector3>? existingPositions = null;
            if (options.LayoutMode != GraphLatticeImportLayoutMode.ComputedBfsLayout)
                existingPositions = ReadExistingPositions(core);
            GraphLatticeImportLayoutSource layoutSource;
            int layoutDimension;
            double[] layoutPositions;
            if (options.LayoutMode != GraphLatticeImportLayoutMode.ComputedBfsLayout &&
                TryBuildExistingLayout(nodeIds, existingPositions, out layoutPositions))
            {
                layoutSource = GraphLatticeImportLayoutSource.ExistingCoreLayout;
                layoutDimension = 3;
            }
            else
            {
                if (options.LayoutMode == GraphLatticeImportLayoutMode.ExistingCoreLayout)
                    throw new InvalidOperationException("One or more selected nodes have no finite core layout position.");
                layoutSource = GraphLatticeImportLayoutSource.ComputedBfsLayout;
                layoutDimension = 2;
                layoutPositions = ComputeBfsLayout(selectedRanks.Count, topologyEdges);
            }

            GraphLatticeTopology topology = new GraphLatticeTopology(selectedRanks.Count, topologyEdges, layoutDimension, layoutPositions);
            return new GraphLatticeSubgraphImport(topology, nodeIds, nodeKinds, nodeLabels, importedEdges, layoutSource);
        }

        private static void ValidateOptions(GraphLatticeImportOptions options)
        {
            if (options.MaxNodes < 1 || options.MaxNodes > SimLimits.MaxGraphNodes)
                throw new ArgumentOutOfRangeException(nameof(options), $"MaxNodes must be between 1 and {SimLimits.MaxGraphNodes}.");
            if (options.MaxEdges < 0 || options.MaxEdges > 2_000_000)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxEdges must be between 0 and 2,000,000.");
            if (options.MaxHops < 0 || options.MaxHops > 1000)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxHops must be between 0 and 1000.");
            if (!double.IsFinite(options.MinimumWeight) || options.MinimumWeight < 0.0 || options.MinimumWeight > 1.0)
                throw new ArgumentOutOfRangeException(nameof(options), "MinimumWeight must be finite and in [0, 1].");
            if (options.TargetKinds is not null)
            {
                foreach (NodeTargetKind kind in options.TargetKinds)
                    if (!Enum.IsDefined(typeof(NodeTargetKind), kind))
                        throw new ArgumentOutOfRangeException(nameof(options), "TargetKinds contains an undefined value.");
            }
            if (options.RelationTypes is not null)
            {
                foreach (NodeRelationType relation in options.RelationTypes)
                    if (!Enum.IsDefined(typeof(NodeRelationType), relation))
                        throw new ArgumentOutOfRangeException(nameof(options), "RelationTypes contains an undefined value.");
            }
            if (!Enum.IsDefined(typeof(GraphLatticeImportLayoutMode), options.LayoutMode))
                throw new ArgumentOutOfRangeException(nameof(options), "Undefined layout mode.");
        }

        private static bool LinkPassesFilters(NodeLink link, HashSet<NodeRelationType>? relationFilter, string? authorFilter,
            double minimumWeight)
        {
            if (link.Weight <= 0.0 || link.Weight < minimumWeight) return false;
            if (relationFilter is not null && !relationFilter.Contains(link.RelationType)) return false;
            if (authorFilter is not null)
            {
                string? author = link.Provenance.Author;
                if (author is null || !string.Equals(author.Trim(), authorFilter, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        private static int CompareNodes(KnowledgeNodeSnapshot left, KnowledgeNodeSnapshot right)
        {
            int cmp = left.TargetKind.CompareTo(right.TargetKind);
            if (cmp != 0) return cmp;
            cmp = left.TargetId.CompareTo(right.TargetId);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(left.Label, right.Label);
            if (cmp != 0) return cmp;
            return left.NodeId.CompareTo(right.NodeId);
        }

        private static List<int> SelectNodeRanks(List<KnowledgeNodeSnapshot> eligibleNodes, Dictionary<Guid, int> eligibleRank,
            int[][] adjacency, GraphLatticeImportOptions options)
        {
            if (options.SeedNodeIds is null || options.SeedNodeIds.Count == 0)
            {
                int count = Math.Min(options.MaxNodes, eligibleNodes.Count);
                List<int> all = new List<int>(count);
                for (int i = 0; i < count; i++) all.Add(i);
                return all;
            }

            SortedSet<int> seedRanks = new SortedSet<int>();
            foreach (Guid seed in options.SeedNodeIds)
            {
                if (eligibleRank.TryGetValue(seed, out int rank)) seedRanks.Add(rank);
            }
            if (seedRanks.Count == 0)
                throw new InvalidOperationException("None of the supplied seed node IDs exist in the filtered graph.");

            int[] depth = new int[eligibleNodes.Count];
            Array.Fill(depth, -1);
            Queue<int> queue = new Queue<int>();
            int selectedCount = 0;
            foreach (int seed in seedRanks)
            {
                if (selectedCount >= options.MaxNodes) break;
                depth[seed] = 0;
                queue.Enqueue(seed);
                selectedCount++;
            }
            while (queue.Count > 0 && selectedCount < options.MaxNodes)
            {
                int current = queue.Dequeue();
                if (depth[current] >= options.MaxHops) continue;
                foreach (int neighbor in adjacency[current])
                {
                    if (depth[neighbor] >= 0) continue;
                    if (selectedCount >= options.MaxNodes) break;
                    depth[neighbor] = depth[current] + 1;
                    queue.Enqueue(neighbor);
                    selectedCount++;
                }
            }
            List<int> selected = new List<int>(selectedCount);
            for (int i = 0; i < depth.Length; i++)
            {
                if (depth[i] >= 0) selected.Add(i);
            }
            return selected;
        }

        private static Dictionary<Guid, Vector3> ReadExistingPositions(LRD_Core core)
        {
            Dictionary<Guid, Vector3> positions = new Dictionary<Guid, Vector3>();
            IReadOnlyDictionary<UInt128, NodeRepresentation> presentations = core.GetNodePresentations();
            foreach (NodeRepresentation representation in presentations.Values)
            {
                Guid nodeId = representation.GetNodeID();
                Vector3 position = representation.GetPosition();
                if (double.IsFinite(position.X) && double.IsFinite(position.Y) && double.IsFinite(position.Z))
                    positions[nodeId] = position;
            }
            return positions;
        }

        private static bool TryBuildExistingLayout(IReadOnlyList<Guid> nodeIds, Dictionary<Guid, Vector3>? positions,
            out double[] layoutPositions)
        {
            if (positions is null)
            {
                layoutPositions = Array.Empty<double>();
                return false;
            }
            double[] result = new double[nodeIds.Count * 3];
            for (int i = 0; i < nodeIds.Count; i++)
            {
                if (!positions.TryGetValue(nodeIds[i], out Vector3 position))
                {
                    layoutPositions = Array.Empty<double>();
                    return false;
                }
                result[i * 3] = position.X;
                result[i * 3 + 1] = position.Y;
                result[i * 3 + 2] = position.Z;
            }
            layoutPositions = result;
            return true;
        }

        private static double[] ComputeBfsLayout(int nodeCount, IReadOnlyList<GraphLatticeEdge> edges)
        {
            List<int>[] adjacency = new List<int>[nodeCount];
            for (int i = 0; i < nodeCount; i++) adjacency[i] = new List<int>();
            foreach (GraphLatticeEdge edge in edges)
            {
                adjacency[edge.A].Add(edge.B);
                adjacency[edge.B].Add(edge.A);
            }
            for (int i = 0; i < nodeCount; i++) adjacency[i].Sort();

            double[] positions = new double[nodeCount * 2];
            int[] depth = new int[nodeCount];
            Array.Fill(depth, -1);
            Queue<int> queue = new Queue<int>();
            const double goldenAngle = 2.399963229728653;
            double maxRadius = 0.0;
            int componentIndex = 0;
            for (int start = 0; start < nodeCount; start++)
            {
                if (depth[start] >= 0) continue;
                List<List<int>> layers = new List<List<int>>();
                depth[start] = 0;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int current = queue.Dequeue();
                    int layer = depth[current];
                    while (layers.Count <= layer) layers.Add(new List<int>());
                    layers[layer].Add(current);
                    foreach (int neighbor in adjacency[current])
                    {
                        if (depth[neighbor] >= 0) continue;
                        depth[neighbor] = layer + 1;
                        queue.Enqueue(neighbor);
                    }
                }
                double centerX = 0.0, centerY = 0.0;
                if (componentIndex > 0)
                {
                    double outer = maxRadius + 1.5;
                    double angle = componentIndex * goldenAngle;
                    centerX = Math.Cos(angle) * outer;
                    centerY = Math.Sin(angle) * outer;
                }
                for (int layer = 0; layer < layers.Count; layer++)
                {
                    List<int> nodes = layers[layer];
                    nodes.Sort();
                    if (layer == 0 && nodes.Count == 1)
                    {
                        int node = nodes[0];
                        positions[node * 2] = centerX;
                        positions[node * 2 + 1] = centerY;
                        continue;
                    }
                    double radius = Math.Max(0.75, layer * 0.9);
                    double baseAngle = goldenAngle * (layer + 1) + componentIndex * goldenAngle * 0.5;
                    for (int k = 0; k < nodes.Count; k++)
                    {
                        double angle = baseAngle + 2.0 * Math.PI * k / nodes.Count;
                        int node = nodes[k];
                        positions[node * 2] = centerX + Math.Cos(angle) * radius;
                        positions[node * 2 + 1] = centerY + Math.Sin(angle) * radius;
                    }
                }
                for (int layer = 0; layer < layers.Count; layer++)
                {
                    foreach (int node in layers[layer])
                    {
                        double x = positions[node * 2], y = positions[node * 2 + 1];
                        double radius = Math.Sqrt(x * x + y * y);
                        if (radius > maxRadius) maxRadius = radius;
                    }
                }
                componentIndex++;
            }
            if (maxRadius > 1e-12)
            {
                double scale = 1.0 / maxRadius;
                for (int i = 0; i < positions.Length; i++) positions[i] *= scale;
            }
            return positions;
        }

        private sealed class EdgeAccumulator
        {
            internal EdgeAccumulator(int a, int b)
            {
                A = a;
                B = b;
            }

            internal int A { get; }
            internal int B { get; }
            internal double Weight { get; set; }
            internal List<Guid> AssertionIds { get; } = new List<Guid>();
            internal List<NodeRelationType> RelationTypes { get; } = new List<NodeRelationType>();
            internal List<string?> Labels { get; } = new List<string?>();
        }
    }
}
