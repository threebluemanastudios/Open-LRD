using System;
using System.Collections.Generic;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>3D projection mode used by a <see cref="GraphLatticeCostEmbedding"/>.</summary>
    public enum GraphLatticeEmbeddingMode
    {
        /// <summary>Fixed/precomputed deterministic projection from layout coordinates or a sphere distribution.</summary>
        Fixed = 0,

        /// <summary>Warm-started incremental spring relaxation with rest lengths proportional to routing costs.</summary>
        RoutingCostSprings = 1,
    }

    /// <summary>
    /// Decoupled 3D visualization embedding for a graph-lattice topology. Positions are projection state only
    /// and never feed back into solver conservation or determinism. Fixed mode uses retained layout coordinates
    /// or a deterministic Fibonacci sphere; routing-cost spring mode performs a bounded, warm-started relaxation
    /// per snapshot with low-load landmark anchoring and weak tethering to the initial projection.
    /// </summary>
    public sealed class GraphLatticeCostEmbedding
    {
        private readonly int nodeCount;
        private readonly int edgeCount;
        private readonly int[] edgeA;
        private readonly int[] edgeB;
        private readonly double[] positions;
        private readonly double[] anchors;
        private readonly double[] forces;
        private readonly int[] landmarks;
        private readonly bool[] isLandmark;
        private readonly double baseRestLength;
        private readonly int iterationsPerUpdate;
        private int updateCount;

        /// <summary>Creates a deterministic 3D projection embedding from one snapshot's topology/layout.</summary>
        /// <param name="snapshot">Snapshot supplying counts, edge endpoints, layout positions, and diagnostics.</param>
        /// <param name="mode">Projection mode; defaults to fixed/precomputed.</param>
        /// <param name="iterationsPerUpdate">Bounded spring relaxation iterations per update, at least 1.</param>
        /// <param name="landmarkCount">Number of low-load landmark nodes anchored in spring mode.</param>
        public GraphLatticeCostEmbedding(GraphLatticeSnapshot snapshot, GraphLatticeEmbeddingMode mode = GraphLatticeEmbeddingMode.Fixed,
            int iterationsPerUpdate = 2, int landmarkCount = 4)
        {
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (!Enum.IsDefined(typeof(GraphLatticeEmbeddingMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (iterationsPerUpdate < 1 || iterationsPerUpdate > 1000)
                throw new ArgumentOutOfRangeException(nameof(iterationsPerUpdate));
            if (landmarkCount < 0 || landmarkCount > snapshot.NodeCount)
                throw new ArgumentOutOfRangeException(nameof(landmarkCount));
            nodeCount = snapshot.NodeCount;
            edgeCount = snapshot.EdgeCount;
            edgeA = new int[edgeCount];
            edgeB = new int[edgeCount];
            for (int e = 0; e < edgeCount; e++)
            {
                edgeA[e] = snapshot.EdgeA[e];
                edgeB[e] = snapshot.EdgeB[e];
            }
            Mode = mode;
            this.iterationsPerUpdate = iterationsPerUpdate;
            positions = new double[nodeCount * 3];
            anchors = new double[nodeCount * 3];
            forces = new double[nodeCount * 3];
            isLandmark = new bool[nodeCount];

            InitializeFixedPositions(snapshot);
            NormalizeAndCenter(positions);
            Array.Copy(positions, anchors, positions.Length);

            int count = Math.Min(landmarkCount, nodeCount);
            int[] order = new int[nodeCount];
            for (int i = 0; i < nodeCount; i++) order[i] = i;
            Array.Sort(order, (left, right) =>
            {
                int cmp = Math.Abs(snapshot.GetSaturation(left)).CompareTo(Math.Abs(snapshot.GetSaturation(right)));
                return cmp != 0 ? cmp : left.CompareTo(right);
            });
            landmarks = new int[count];
            for (int i = 0; i < count; i++)
            {
                landmarks[i] = order[i];
                isLandmark[landmarks[i]] = true;
            }
            Array.Sort(landmarks);

            double averageEdgeLength = 0.0;
            for (int e = 0; e < edgeCount; e++)
            {
                int aBase = edgeA[e] * 3, bBase = edgeB[e] * 3;
                double dx = positions[aBase] - positions[bBase];
                double dy = positions[aBase + 1] - positions[bBase + 1];
                double dz = positions[aBase + 2] - positions[bBase + 2];
                averageEdgeLength += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            averageEdgeLength = edgeCount > 0 ? averageEdgeLength / edgeCount : 0.1;
            baseRestLength = Math.Max(0.02, averageEdgeLength);
        }

        /// <summary>Number of nodes.</summary>
        public int NodeCount => nodeCount;

        /// <summary>Number of edges.</summary>
        public int EdgeCount => edgeCount;

        /// <summary>Active projection mode.</summary>
        public GraphLatticeEmbeddingMode Mode { get; }

        /// <summary>Number of spring relaxation iterations per <see cref="Update"/> call.</summary>
        public int IterationsPerUpdate => iterationsPerUpdate;

        /// <summary>Sorted node indices anchored as low-load landmarks.</summary>
        public IReadOnlyList<int> Landmarks => landmarks;

        /// <summary>Number of completed routing-cost spring updates.</summary>
        public int UpdateCount => updateCount;

        /// <summary>Returns a copy of a node's 3D projected position.</summary>
        /// <param name="node">Node index.</param>
        public VecN GetPosition(int node)
        {
            if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            VecN result = new VecN(3);
            int baseIndex = node * 3;
            result[0] = positions[baseIndex];
            result[1] = positions[baseIndex + 1];
            result[2] = positions[baseIndex + 2];
            return result;
        }

        /// <summary>Returns a copy of all projected positions as flat x, y, z triples.</summary>
        public double[] CopyPositions() => (double[])positions.Clone();

        /// <summary>Returns true when a snapshot has the same node/edge counts and endpoint arrays as this embedding.</summary>
        /// <param name="snapshot">Snapshot to compare.</param>
        public bool MatchesTopology(GraphLatticeSnapshot snapshot)
        {
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.NodeCount != nodeCount || snapshot.EdgeCount != edgeCount) return false;
            for (int e = 0; e < edgeCount; e++)
                if (snapshot.EdgeA[e] != edgeA[e] || snapshot.EdgeB[e] != edgeB[e]) return false;
            return true;
        }

        /// <summary>
        /// Advances the visualization embedding for a new snapshot. Fixed mode leaves the projection unchanged;
        /// routing-cost spring mode performs a bounded warm-started relaxation using edge costs as rest lengths.
        /// </summary>
        /// <param name="snapshot">Snapshot with matching topology.</param>
        public void Update(GraphLatticeSnapshot snapshot)
        {
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (!MatchesTopology(snapshot))
                throw new ArgumentException("Snapshot topology does not match the embedding.", nameof(snapshot));
            if (Mode != GraphLatticeEmbeddingMode.RoutingCostSprings) return;
            if (edgeCount == 0) return;

            double averageCost = 0.0;
            for (int e = 0; e < edgeCount; e++) averageCost += snapshot.GetEdgeCost(e);
            averageCost /= edgeCount;
            if (!(averageCost > 0.0)) averageCost = 1.0;
            const double relax = 0.05;
            const double maxStep = 0.2;
            const double landmarkAnchor = 0.12;
            const double regularAnchor = 0.004;

            for (int iteration = 0; iteration < iterationsPerUpdate; iteration++)
            {
                Array.Clear(forces, 0, forces.Length);
                for (int e = 0; e < edgeCount; e++)
                {
                    int a = edgeA[e], b = edgeB[e];
                    double costFactor = snapshot.GetEdgeCost(e) / averageCost;
                    if (costFactor < 0.25) costFactor = 0.25;
                    else if (costFactor > 4.0) costFactor = 4.0;
                    double rest = baseRestLength * costFactor;
                    int aBase = a * 3, bBase = b * 3;
                    double dx = positions[bBase] - positions[aBase];
                    double dy = positions[bBase + 1] - positions[aBase + 1];
                    double dz = positions[bBase + 2] - positions[aBase + 2];
                    double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (distance <= 1e-12) continue;
                    double scale = 0.5 * (distance - rest) / distance;
                    double fx = dx * scale, fy = dy * scale, fz = dz * scale;
                    forces[aBase] += fx;
                    forces[aBase + 1] += fy;
                    forces[aBase + 2] += fz;
                    forces[bBase] -= fx;
                    forces[bBase + 1] -= fy;
                    forces[bBase + 2] -= fz;
                }

                for (int node = 0; node < nodeCount; node++)
                {
                    int baseIndex = node * 3;
                    double anchorStrength = isLandmark[node] ? landmarkAnchor : regularAnchor;
                    for (int d = 0; d < 3; d++)
                    {
                        double step = relax * forces[baseIndex + d];
                        if (step > maxStep) step = maxStep;
                        else if (step < -maxStep) step = -maxStep;
                        double current = positions[baseIndex + d];
                        double value = current + step + anchorStrength * (anchors[baseIndex + d] - current);
                        positions[baseIndex + d] = value;
                    }
                    double x = positions[baseIndex], y = positions[baseIndex + 1], z = positions[baseIndex + 2];
                    double radiusSquared = x * x + y * y + z * z;
                    if (radiusSquared > 6.25)
                    {
                        double scale = Math.Sqrt(6.25 / radiusSquared);
                        positions[baseIndex] *= scale;
                        positions[baseIndex + 1] *= scale;
                        positions[baseIndex + 2] *= scale;
                    }
                }
            }
            updateCount++;
        }

        private void InitializeFixedPositions(GraphLatticeSnapshot snapshot)
        {
            if (snapshot.LayoutDimension > 0)
            {
                int layout = snapshot.LayoutDimension;
                for (int node = 0; node < nodeCount; node++)
                {
                    int baseIndex = node * 3;
                    for (int d = 0; d < 3; d++)
                    {
                        if (d < layout)
                            positions[baseIndex + d] = snapshot.LayoutPositions[node * layout + d];
                        else if (d == 2 && layout == 2)
                            positions[baseIndex + d] = 0.08 * Math.Sin(node * 2.399963229728653);
                        else
                            positions[baseIndex + d] = 0.0;
                    }
                }
                return;
            }

            const double goldenAngle = 2.399963229728653;
            for (int node = 0; node < nodeCount; node++)
            {
                double y = 1.0 - 2.0 * (node + 0.5) / nodeCount;
                double radius = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                double theta = node * goldenAngle;
                int baseIndex = node * 3;
                positions[baseIndex] = radius * Math.Cos(theta);
                positions[baseIndex + 1] = y;
                positions[baseIndex + 2] = radius * Math.Sin(theta);
            }
        }

        private static void NormalizeAndCenter(double[] data)
        {
            int count = data.Length / 3;
            double cx = 0.0, cy = 0.0, cz = 0.0;
            for (int i = 0; i < count; i++)
            {
                cx += data[i * 3];
                cy += data[i * 3 + 1];
                cz += data[i * 3 + 2];
            }
            cx /= count;
            cy /= count;
            cz /= count;
            double maxRadiusSquared = 0.0;
            for (int i = 0; i < count; i++)
            {
                data[i * 3] -= cx;
                data[i * 3 + 1] -= cy;
                data[i * 3 + 2] -= cz;
                double r2 = data[i * 3] * data[i * 3] + data[i * 3 + 1] * data[i * 3 + 1] + data[i * 3 + 2] * data[i * 3 + 2];
                if (r2 > maxRadiusSquared) maxRadiusSquared = r2;
            }
            if (maxRadiusSquared > 1e-24)
            {
                double scale = 1.0 / Math.Sqrt(maxRadiusSquared);
                for (int i = 0; i < data.Length; i++) data[i] *= scale;
            }
            else
            {
                double side = Math.Ceiling(Math.Sqrt(count));
                for (int i = 0; i < count; i++)
                {
                    int row = i / (int)side;
                    int column = i % (int)side;
                    data[i * 3] = column / Math.Max(1.0, side - 1.0) - 0.5;
                    data[i * 3 + 1] = row / Math.Max(1.0, side - 1.0) - 0.5;
                    data[i * 3 + 2] = 0.0;
                }
            }
        }
    }

    /// <summary>Rendering helpers for thresholding, saturation sizing/opacity, and top-flux edge selection.</summary>
    public static class GraphLatticeVisualization
    {
        /// <summary>Returns the saturation magnitude |S_i| of a snapshot node.</summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="node">Node index.</param>
        public static double SaturationMagnitude(GraphLatticeSnapshot snapshot, int node) =>
            Math.Abs(snapshot.GetSaturation(node));

        /// <summary>True when a node passes the live minimum-saturation threshold.</summary>
        /// <param name="saturationMagnitude">Absolute saturation |S_i|.</param>
        /// <param name="minimumSaturation">Live threshold S_min (negative treated as zero).</param>
        public static bool IsVisibleAtThreshold(double saturationMagnitude, double minimumSaturation)
        {
            double threshold = minimumSaturation > 0.0 ? minimumSaturation : 0.0;
            return saturationMagnitude >= threshold;
        }

        /// <summary>Normalized node size factor in [0, 1] rising smoothly with saturation magnitude.</summary>
        /// <param name="saturationMagnitude">Absolute saturation |S_i|.</param>
        public static double NodeSizeFactor(double saturationMagnitude)
        {
            double clamped = Math.Min(1.0, Math.Abs(saturationMagnitude));
            return Math.Pow(clamped, 0.7);
        }

        /// <summary>Node opacity factor in [0.1, 1] rising with saturation magnitude.</summary>
        /// <param name="saturationMagnitude">Absolute saturation |S_i|.</param>
        public static double NodeOpacityFactor(double saturationMagnitude)
        {
            double clamped = Math.Min(1.0, Math.Abs(saturationMagnitude));
            return 0.1 + 0.9 * clamped;
        }

        /// <summary>Returns true when a component index is enabled in a solo/mute bitmask (mask bit 0 = component 0).</summary>
        /// <param name="componentMask">Enabled component bitmask; indices at or above 64 are treated as enabled.</param>
        /// <param name="component">Component index.</param>
        public static bool IsComponentEnabled(ulong componentMask, int component)
        {
            if (component < 0) return false;
            if (component >= 64) return true;
            return (componentMask & (1UL << component)) != 0;
        }

        /// <summary>Signed saturation using only enabled components (directional solo/mute view).</summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="node">Node index.</param>
        /// <param name="componentMask">Enabled component bitmask.</param>
        public static double EffectiveSaturation(GraphLatticeSnapshot snapshot, int node, ulong componentMask)
        {
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (node < 0 || node >= snapshot.NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            double sum = 0.0;
            int baseIndex = node * snapshot.Dimension;
            for (int c = 0; c < snapshot.Dimension; c++)
            {
                if (IsComponentEnabled(componentMask, c)) sum += snapshot.NodeStates[baseIndex + c];
            }
            return sum;
        }

        /// <summary>Dominant component among enabled components (ties to lower index), or zero when all are muted.</summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="node">Node index.</param>
        /// <param name="componentMask">Enabled component bitmask.</param>
        public static int EffectiveDominantComponent(GraphLatticeSnapshot snapshot, int node, ulong componentMask)
        {
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (node < 0 || node >= snapshot.NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            double bestMagnitude = -1.0;
            int bestComponent = 0;
            int baseIndex = node * snapshot.Dimension;
            for (int c = 0; c < snapshot.Dimension; c++)
            {
                if (!IsComponentEnabled(componentMask, c)) continue;
                double magnitude = Math.Abs(snapshot.NodeStates[baseIndex + c]);
                if (magnitude > bestMagnitude)
                {
                    bestMagnitude = magnitude;
                    bestComponent = c;
                }
            }
            return bestComponent;
        }

        /// <summary>Returns the summed absolute edge flux magnitude across all components.</summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="edge">Edge index.</param>
        public static double EdgeFluxMagnitude(GraphLatticeSnapshot snapshot, int edge) =>
            EdgeFluxMagnitude(snapshot, edge, ulong.MaxValue);

        /// <summary>Returns the summed absolute edge flux magnitude across enabled components.</summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="edge">Edge index.</param>
        /// <param name="componentMask">Enabled component bitmask.</param>
        public static double EdgeFluxMagnitude(GraphLatticeSnapshot snapshot, int edge, ulong componentMask)
        {
            double magnitude = 0.0;
            for (int c = 0; c < snapshot.Dimension; c++)
            {
                if (!IsComponentEnabled(componentMask, c)) continue;
                magnitude += Math.Abs(snapshot.GetEdgeFlux(edge, c));
            }
            return magnitude;
        }

        /// <summary>
        /// Selects the highest-flux edges for rendering, sorted by descending magnitude then ascending edge index.
        /// The fraction is clamped to [0, 1]; a positive fraction of non-empty edges selects at least one edge.
        /// </summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="fraction">Fraction of edges to keep, typically 0.01..0.05 (1-5%).</param>
        public static int[] TopFluxEdgeIndices(GraphLatticeSnapshot snapshot, double fraction) =>
            TopFluxEdgeIndices(snapshot, fraction, ulong.MaxValue);

        /// <summary>
        /// Selects the highest-flux edges using only enabled components, sorted by descending magnitude then
        /// ascending edge index.
        /// </summary>
        /// <param name="snapshot">Snapshot.</param>
        /// <param name="fraction">Fraction of edges to keep, typically 0.01..0.05 (1-5%).</param>
        /// <param name="componentMask">Enabled component bitmask.</param>
        public static int[] TopFluxEdgeIndices(GraphLatticeSnapshot snapshot, double fraction, ulong componentMask)
        {
            if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.EdgeCount == 0 || !(fraction > 0.0)) return Array.Empty<int>();
            double clamped = Math.Min(1.0, fraction);
            int count = (int)Math.Ceiling(snapshot.EdgeCount * clamped);
            if (count < 1) count = 1;
            if (count > snapshot.EdgeCount) count = snapshot.EdgeCount;
            double[] magnitudes = new double[snapshot.EdgeCount];
            int[] order = new int[snapshot.EdgeCount];
            for (int e = 0; e < snapshot.EdgeCount; e++)
            {
                magnitudes[e] = EdgeFluxMagnitude(snapshot, e, componentMask);
                order[e] = e;
            }
            Array.Sort(order, (left, right) =>
            {
                int cmp = magnitudes[right].CompareTo(magnitudes[left]);
                return cmp != 0 ? cmp : left.CompareTo(right);
            });
            int[] result = new int[count];
            Array.Copy(order, result, count);
            return result;
        }
    }
}
