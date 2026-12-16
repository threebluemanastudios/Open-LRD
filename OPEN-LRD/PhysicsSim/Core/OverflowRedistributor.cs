using System;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>Outcome of one overflow-redistribution pass.</summary>
    /// <param name="OverflowNodeCount">Number of nodes whose proposed load exceeded a boundary.</param>
    /// <param name="OverflowVolume">Sum of absolute excess load clamped at all overflowing nodes.</param>
    /// <param name="RedistributedVolume">Absolute excess accepted by neighbors (including cascades).</param>
    /// <param name="ResidualLoad">Signed unabsorbable residual left after the cascade cap.</param>
    /// <param name="ResidualMagnitude">Absolute unabsorbable residual left after the cascade cap.</param>
    public readonly record struct OverflowStats(int OverflowNodeCount, double OverflowVolume, double RedistributedVolume,
        double ResidualLoad, double ResidualMagnitude);

    /// <summary>
    /// Law-independent directional saturation and capacity-aware overflow redistribution on a graph lattice.
    /// Nodes with proposed signed load outside [-1, 1] are clamped at the offending bound by changing only the
    /// canonical load component; the excess is split among capacity-available neighbors in ascending routing-cost
    /// order, weighted by 1 / C_ij, capped by each neighbor's remaining capacity, and cascaded outward up to a
    /// bounded hop count. Any unabsorbable leftover is reported as the signed residual, never silently dropped.
    /// </summary>
    public sealed class OverflowRedistributor
    {
        private readonly GraphLatticeTopology topology;
        private readonly int nodeCount;
        private readonly int dimension;
        private readonly int canonicalLoadChannel;
        private readonly int maxCascadeHops;
        private readonly int[] edgeA;
        private readonly int[] edgeB;
        private readonly int[] offsets;
        private readonly int[] neighbors;
        private readonly int[] adjacencyEdges;

        private readonly double[] loads;
        private readonly double[] excess;
        private double[] frontAmounts;
        private double[] nextAmounts;
        private int[] frontNodes;
        private int[] nextNodes;
        private readonly int[] orderedPositions;
        private readonly int[] activePositions;

        private readonly double? componentBound;

        /// <summary>Creates a redistributor bound to a topology and canonical load channel.</summary>
        /// <param name="topology">Lattice topology.</param>
        /// <param name="dimension">Components per node, at least 1.</param>
        /// <param name="canonicalLoadChannel">Component index receiving all redirected overflow.</param>
        /// <param name="maxCascadeHops">Maximum edge hops for overflow cascades, at least 1.</param>
        /// <param name="componentBound">
        /// Optional positive per-component magnitude bound for non-canonical components. Clamped excess is moved
        /// into the canonical load channel before the signed-load clamp, so total load stays conserved.
        /// </param>
        public OverflowRedistributor(GraphLatticeTopology topology, int dimension, int canonicalLoadChannel, int maxCascadeHops,
            double? componentBound = null)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            if (dimension < 1) throw new ArgumentOutOfRangeException(nameof(dimension));
            if (canonicalLoadChannel < 0 || canonicalLoadChannel >= dimension)
                throw new ArgumentOutOfRangeException(nameof(canonicalLoadChannel));
            if (maxCascadeHops < 1) throw new ArgumentOutOfRangeException(nameof(maxCascadeHops));
            if (componentBound is double bound && (!double.IsFinite(bound) || bound <= 0.0))
                throw new ArgumentOutOfRangeException(nameof(componentBound), "Component bound must be finite and positive.");
            this.dimension = dimension;
            this.canonicalLoadChannel = canonicalLoadChannel;
            this.maxCascadeHops = maxCascadeHops;
            this.componentBound = componentBound;
            nodeCount = topology.NodeCount;
            edgeA = topology.EdgeAArray;
            edgeB = topology.EdgeBArray;
            offsets = topology.OffsetsArray;
            neighbors = topology.NeighborsArray;
            adjacencyEdges = topology.AdjacencyEdgesArray;

            loads = new double[nodeCount];
            excess = new double[nodeCount];
            frontAmounts = new double[nodeCount];
            nextAmounts = new double[nodeCount];
            frontNodes = new int[nodeCount];
            nextNodes = new int[nodeCount];
            int width = Math.Max(1, topology.MaxDegree);
            orderedPositions = new int[width];
            activePositions = new int[width];
        }

        /// <summary>Topology bound to this redistributor.</summary>
        public GraphLatticeTopology Topology => topology;

        /// <summary>Canonical load component index.</summary>
        public int CanonicalLoadChannel => canonicalLoadChannel;

        /// <summary>Maximum cascade hop count.</summary>
        public int MaxCascadeHops => maxCascadeHops;

        /// <summary>
        /// Clamps out-of-bounds proposed loads and redistributes excess in place. Only the canonical component is
        /// modified by overflow redistribution; wave components are untouched unless a component bound was supplied,
        /// in which case non-canonical components are first clamped to that bound with the excess moved into the
        /// canonical channel (conserving the signed total load). <paramref name="edgeCosts"/> is frozen during the pass.
        /// </summary>
        /// <param name="state">Row-major node state vectors, length <c>NodeCount * Dimension</c>.</param>
        /// <param name="edgeCosts">Positive finite routing costs per undirected edge, frozen for the pass.</param>
        /// <returns>Overflow statistics including the signed residual.</returns>
        public OverflowStats Redistribute(double[] state, double[] edgeCosts)
        {
            if (state is null) throw new ArgumentNullException(nameof(state));
            if (edgeCosts is null) throw new ArgumentNullException(nameof(edgeCosts));
            if (state.Length != nodeCount * dimension)
                throw new ArgumentException($"State length must be {nodeCount * dimension}.", nameof(state));
            if (edgeCosts.Length != topology.EdgeCount)
                throw new ArgumentException($"Edge cost length must be {topology.EdgeCount}.", nameof(edgeCosts));
            for (int e = 0; e < edgeCosts.Length; e++)
            {
                if (!double.IsFinite(edgeCosts[e]) || edgeCosts[e] <= 0.0)
                    throw new ArgumentException($"Edge cost {e} must be finite and positive.", nameof(edgeCosts));
            }

            double overflowVolume = 0.0;
            int overflowNodeCount = 0;
            for (int node = 0; node < nodeCount; node++)
            {
                int baseIndex = node * dimension;
                if (componentBound is double bound)
                {
                    for (int c = 0; c < dimension; c++)
                    {
                        if (c == canonicalLoadChannel) continue;
                        double value = state[baseIndex + c];
                        if (value > bound)
                        {
                            state[baseIndex + c] = bound;
                            state[baseIndex + canonicalLoadChannel] += value - bound;
                        }
                        else if (value < -bound)
                        {
                            state[baseIndex + c] = -bound;
                            state[baseIndex + canonicalLoadChannel] += value + bound;
                        }
                    }
                }
                double load = 0.0;
                for (int c = 0; c < dimension; c++)
                {
                    double value = state[baseIndex + c];
                    if (!double.IsFinite(value))
                        throw new SimulationException($"Node {node} has a non-finite component {c} before overflow redistribution.");
                    load += value;
                }
                if (!double.IsFinite(load))
                    throw new SimulationException($"Node {node} has a non-finite signed load.");
                excess[node] = 0.0;
                if (load > 1.0 || load < -1.0)
                {
                    double clamped = load > 1.0 ? 1.0 : -1.0;
                    double overflow = load - clamped;
                    state[baseIndex + canonicalLoadChannel] -= overflow;
                    loads[node] = clamped;
                    if (overflow != 0.0)
                    {
                        excess[node] = overflow;
                        overflowVolume += Math.Abs(overflow);
                        overflowNodeCount++;
                    }
                }
                else
                {
                    loads[node] = load;
                }
            }

            double residualLoad = 0.0;
            double residualMagnitude = 0.0;
            for (int node = 0; node < nodeCount; node++)
            {
                if (excess[node] == 0.0) continue;
                double signedExcess = excess[node];
                excess[node] = 0.0;
                (double Signed, double Magnitude) result = RouteExcess(node, signedExcess, state, edgeCosts);
                residualLoad += result.Signed;
                residualMagnitude += result.Magnitude;
            }

            double redistributed = overflowVolume - residualMagnitude;
            if (redistributed < 0.0 && redistributed > -1e-12 * Math.Max(1.0, overflowVolume)) redistributed = 0.0;
            return new OverflowStats(overflowNodeCount, overflowVolume, redistributed, residualLoad, residualMagnitude);
        }

        private (double Signed, double Magnitude) RouteExcess(int origin, double signedExcess, double[] state, double[] edgeCosts)
        {
            double direction = signedExcess > 0.0 ? 1.0 : -1.0;
            double amount = Math.Abs(signedExcess);
            double residualMagnitude = 0.0;

            int frontCount = 1;
            frontNodes[0] = origin;
            frontAmounts[origin] = amount;

            for (int hop = 1; hop <= maxCascadeHops && frontCount > 0; hop++)
            {
                int nextCount = 0;
                for (int fi = 0; fi < frontCount; fi++)
                {
                    int node = frontNodes[fi];
                    double nodeAmount = frontAmounts[node];
                    frontAmounts[node] = 0.0;
                    int degree = offsets[node + 1] - offsets[node];
                    if (degree == 0)
                    {
                        residualMagnitude += nodeAmount;
                        continue;
                    }

                    SortNeighbors(node, edgeCosts);
                    int activeCount = 0;
                    int start = offsets[node];
                    for (int i = 0; i < degree; i++)
                    {
                        int position = orderedPositions[i];
                        int neighbor = neighbors[position];
                        if (Capacity(neighbor, direction) > 0.0)
                        {
                            activePositions[activeCount++] = position;
                        }
                    }

                    double remaining = nodeAmount;
                    while (remaining > 0.0 && activeCount > 0)
                    {
                        double oldRemaining = remaining;
                        double weightSum = 0.0;
                        for (int i = 0; i < activeCount; i++)
                        {
                            int position = activePositions[i];
                            weightSum += 1.0 / edgeCosts[adjacencyEdges[position]];
                        }

                        bool anyCapped = false;
                        for (int i = 0; i < activeCount; i++)
                        {
                            int position = activePositions[i];
                            int neighbor = neighbors[position];
                            double weight = 1.0 / edgeCosts[adjacencyEdges[position]];
                            double share = oldRemaining * weight / weightSum;
                            double cap = Capacity(neighbor, direction);
                            if (share >= cap)
                            {
                                anyCapped = true;
                                break;
                            }
                        }

                        if (anyCapped)
                        {
                            int kept = 0;
                            double acceptedNow = 0.0;
                            for (int i = 0; i < activeCount; i++)
                            {
                                int position = activePositions[i];
                                int neighbor = neighbors[position];
                                double weight = 1.0 / edgeCosts[adjacencyEdges[position]];
                                double share = oldRemaining * weight / weightSum;
                                double cap = Capacity(neighbor, direction);
                                if (share >= cap)
                                {
                                    if (cap > 0.0)
                                    {
                                        Apply(state, neighbor, direction * cap);
                                        acceptedNow += cap;
                                    }
                                }
                                else
                                {
                                    activePositions[kept++] = position;
                                }
                            }
                            remaining = oldRemaining - acceptedNow;
                            activeCount = kept;
                        }
                        else
                        {
                            double allocated = 0.0;
                            bool clipped = false;
                            for (int i = 0; i < activeCount; i++)
                            {
                                int position = activePositions[i];
                                int neighbor = neighbors[position];
                                double weight = 1.0 / edgeCosts[adjacencyEdges[position]];
                                double share = i == activeCount - 1
                                    ? oldRemaining - allocated
                                    : oldRemaining * weight / weightSum;
                                if (share < 0.0) share = 0.0;
                                double cap = Capacity(neighbor, direction);
                                if (share > cap)
                                {
                                    share = cap;
                                    clipped = true;
                                }
                                if (share > 0.0)
                                {
                                    Apply(state, neighbor, direction * share);
                                    allocated += share;
                                }
                            }
                            remaining = clipped ? oldRemaining - allocated : 0.0;
                            if (remaining < 0.0) remaining = 0.0;
                        }
                    }

                    if (remaining <= 0.0) continue;
                    if (hop == maxCascadeHops)
                    {
                        residualMagnitude += remaining;
                        continue;
                    }

                    double transitWeightSum = 0.0;
                    for (int i = 0; i < degree; i++)
                    {
                        int position = orderedPositions[i];
                        transitWeightSum += 1.0 / edgeCosts[adjacencyEdges[position]];
                    }
                    double transitAllocated = 0.0;
                    for (int i = 0; i < degree; i++)
                    {
                        int position = orderedPositions[i];
                        int neighbor = neighbors[position];
                        double weight = 1.0 / edgeCosts[adjacencyEdges[position]];
                        double share = i == degree - 1
                            ? remaining - transitAllocated
                            : remaining * weight / transitWeightSum;
                        if (share <= 0.0) continue;
                        if (nextAmounts[neighbor] == 0.0) nextNodes[nextCount++] = neighbor;
                        nextAmounts[neighbor] += share;
                        transitAllocated += share;
                    }
                }

                frontCount = 0;
                if (hop == maxCascadeHops || nextCount == 0) break;
                Array.Sort(nextNodes, 0, nextCount);
                (frontNodes, nextNodes) = (nextNodes, frontNodes);
                (frontAmounts, nextAmounts) = (nextAmounts, frontAmounts);
                frontCount = nextCount;
            }

            return (direction * residualMagnitude, residualMagnitude);
        }

        private double Capacity(int node, double direction)
        {
            double capacity = direction > 0.0 ? 1.0 - loads[node] : loads[node] + 1.0;
            return capacity > 0.0 ? capacity : 0.0;
        }

        private void Apply(double[] state, int node, double signedAmount)
        {
            state[node * dimension + canonicalLoadChannel] += signedAmount;
            loads[node] += signedAmount;
        }

        private void SortNeighbors(int node, double[] edgeCosts)
        {
            int start = offsets[node];
            int degree = offsets[node + 1] - start;
            for (int i = 0; i < degree; i++) orderedPositions[i] = start + i;
            for (int i = 1; i < degree; i++)
            {
                int position = orderedPositions[i];
                int j = i - 1;
                while (j >= 0 && Compare(position, orderedPositions[j], edgeCosts) < 0)
                {
                    orderedPositions[j + 1] = orderedPositions[j];
                    j--;
                }
                orderedPositions[j + 1] = position;
            }
        }

        private int Compare(int positionA, int positionB, double[] edgeCosts)
        {
            int cmp = edgeCosts[adjacencyEdges[positionA]].CompareTo(edgeCosts[adjacencyEdges[positionB]]);
            if (cmp != 0) return cmp;
            return neighbors[positionA].CompareTo(neighbors[positionB]);
        }
    }
}
