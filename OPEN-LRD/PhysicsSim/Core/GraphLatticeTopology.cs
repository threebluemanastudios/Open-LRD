using System;
using System.Collections.Generic;
using System.Linq;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>One undirected weighted edge of a graph lattice. Endpoints are normalized and validated by the topology.</summary>
    public readonly struct GraphLatticeEdge
    {
        /// <summary>Creates an edge description.</summary>
        /// <param name="a">First endpoint index.</param>
        /// <param name="b">Second endpoint index.</param>
        /// <param name="weight">Positive finite base weight.</param>
        public GraphLatticeEdge(int a, int b, double weight = 1.0)
        {
            A = a;
            B = b;
            Weight = weight;
        }

        /// <summary>First endpoint index.</summary>
        public int A { get; }

        /// <summary>Second endpoint index.</summary>
        public int B { get; }

        /// <summary>Positive finite base weight.</summary>
        public double Weight { get; }
    }

    /// <summary>
    /// Fixed sparse undirected topology stored as CSR-style arrays. Nodes are numbered 0..NodeCount-1;
    /// edges are unique, undirected, sorted by endpoint pair, and adjacency lists are sorted by neighbor index.
    /// Geometric factories also retain deterministic layout coordinates for experiments and visualization.
    /// </summary>
    public sealed class GraphLatticeTopology
    {
        private readonly int[] edgeA;
        private readonly int[] edgeB;
        private readonly double[] baseWeights;
        private readonly int[] offsets;
        private readonly int[] neighbors;
        private readonly int[] adjacencyEdges;
        private readonly int layoutDimension;
        private readonly double[] layoutPositions;

        /// <summary>Creates a topology from node count and edge descriptions.</summary>
        /// <param name="nodeCount">Number of nodes, at least 1.</param>
        /// <param name="edges">Edges. Self-loops, duplicates, bad weights, and out-of-range endpoints are rejected.</param>
        public GraphLatticeTopology(int nodeCount, IReadOnlyList<GraphLatticeEdge> edges)
            : this(nodeCount, edges, 0, null)
        {
        }

        internal GraphLatticeTopology(int nodeCount, IReadOnlyList<GraphLatticeEdge> edges, int layoutDimension, double[]? positions)
        {
            if (nodeCount < 1) throw new ArgumentOutOfRangeException(nameof(nodeCount), "Node count must be at least 1.");
            if (edges is null) throw new ArgumentNullException(nameof(edges));
            if (layoutDimension < 0) throw new ArgumentOutOfRangeException(nameof(layoutDimension));
            if (layoutDimension > 0)
            {
                if (positions is null || positions.Length != nodeCount * layoutDimension)
                    throw new ArgumentException("Layout positions must match node count times layout dimension.", nameof(positions));
                for (int i = 0; i < positions.Length; i++)
                {
                    if (!double.IsFinite(positions[i]))
                        throw new ArgumentException("Layout positions must be finite.", nameof(positions));
                }
            }
            NodeCount = nodeCount;
            this.layoutDimension = layoutDimension;
            layoutPositions = positions ?? Array.Empty<double>();

            List<(int A, int B, double Weight)> normalized = new List<(int, int, double)>(edges.Count);
            HashSet<long> seen = new HashSet<long>();
            for (int i = 0; i < edges.Count; i++)
            {
                GraphLatticeEdge edge = edges[i];
                if (edge.A < 0 || edge.A >= nodeCount || edge.B < 0 || edge.B >= nodeCount)
                    throw new ArgumentException($"Edge {i} has an endpoint outside [0, {nodeCount - 1}].", nameof(edges));
                if (edge.A == edge.B)
                    throw new ArgumentException($"Edge {i} is a self-loop at node {edge.A}.", nameof(edges));
                if (!double.IsFinite(edge.Weight) || edge.Weight <= 0.0)
                    throw new ArgumentException($"Edge {i} weight must be finite and positive.", nameof(edges));
                int a = Math.Min(edge.A, edge.B);
                int b = Math.Max(edge.A, edge.B);
                long key = ((long)a << 32) | (uint)b;
                if (!seen.Add(key))
                    throw new ArgumentException($"Duplicate edge ({a}, {b}).", nameof(edges));
                normalized.Add((a, b, edge.Weight));
            }
            normalized.Sort((left, right) =>
            {
                int cmp = left.A.CompareTo(right.A);
                return cmp != 0 ? cmp : left.B.CompareTo(right.B);
            });

            EdgeCount = normalized.Count;
            edgeA = new int[EdgeCount];
            edgeB = new int[EdgeCount];
            baseWeights = new double[EdgeCount];
            int[] degree = new int[nodeCount];
            for (int e = 0; e < EdgeCount; e++)
            {
                edgeA[e] = normalized[e].A;
                edgeB[e] = normalized[e].B;
                baseWeights[e] = normalized[e].Weight;
                degree[edgeA[e]]++;
                degree[edgeB[e]]++;
            }

            offsets = new int[nodeCount + 1];
            for (int i = 0; i < nodeCount; i++) offsets[i + 1] = offsets[i] + degree[i];
            neighbors = new int[offsets[nodeCount]];
            adjacencyEdges = new int[offsets[nodeCount]];
            int[] cursor = new int[nodeCount];
            Array.Copy(offsets, cursor, nodeCount);
            for (int e = 0; e < EdgeCount; e++)
            {
                int a = edgeA[e], b = edgeB[e];
                int pa = cursor[a]++;
                neighbors[pa] = b;
                adjacencyEdges[pa] = e;
                int pb = cursor[b]++;
                neighbors[pb] = a;
                adjacencyEdges[pb] = e;
            }

            for (int node = 0; node < nodeCount; node++)
            {
                int start = offsets[node];
                int end = offsets[node + 1];
                for (int i = start + 1; i < end; i++)
                {
                    int neighbor = neighbors[i];
                    int edge = adjacencyEdges[i];
                    int j = i - 1;
                    while (j >= start && neighbors[j] > neighbor)
                    {
                        neighbors[j + 1] = neighbors[j];
                        adjacencyEdges[j + 1] = adjacencyEdges[j];
                        j--;
                    }
                    neighbors[j + 1] = neighbor;
                    adjacencyEdges[j + 1] = edge;
                }
            }

            MaxDegree = 0;
            for (int i = 0; i < nodeCount; i++) MaxDegree = Math.Max(MaxDegree, offsets[i + 1] - offsets[i]);
        }

        /// <summary>Number of nodes.</summary>
        public int NodeCount { get; }

        /// <summary>Number of undirected edges.</summary>
        public int EdgeCount { get; }

        /// <summary>Largest node degree.</summary>
        public int MaxDegree { get; }

        /// <summary>True when this topology carries deterministic layout coordinates.</summary>
        public bool HasLayoutPositions => layoutDimension > 0;

        /// <summary>Number of layout coordinate dimensions, or zero when positions are absent.</summary>
        public int LayoutDimension => layoutDimension;

        /// <summary>First endpoint of every edge (always less than the second endpoint).</summary>
        public IReadOnlyList<int> EdgeA => Array.AsReadOnly(edgeA);

        /// <summary>Second endpoint of every edge.</summary>
        public IReadOnlyList<int> EdgeB => Array.AsReadOnly(edgeB);

        /// <summary>Base weight of every edge.</summary>
        public IReadOnlyList<double> BaseWeights => Array.AsReadOnly(baseWeights);

        internal int[] EdgeAArray => edgeA;
        internal int[] EdgeBArray => edgeB;
        internal double[] BaseWeightArray => baseWeights;
        internal int[] OffsetsArray => offsets;
        internal int[] NeighborsArray => neighbors;
        internal int[] AdjacencyEdgesArray => adjacencyEdges;
        internal double[] LayoutPositionArray => layoutPositions;

        /// <summary>Number of incident edges of a node.</summary>
        /// <param name="node">Node index.</param>
        public int Degree(int node)
        {
            if (node < 0 || node >= NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            return offsets[node + 1] - offsets[node];
        }

        /// <summary>Base weight of an edge.</summary>
        /// <param name="edge">Edge index.</param>
        public double GetBaseWeight(int edge)
        {
            if (edge < 0 || edge >= EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            return baseWeights[edge];
        }

        /// <summary>Returns a copy of the sorted neighbor indices of a node.</summary>
        /// <param name="node">Node index.</param>
        public int[] GetNeighbors(int node)
        {
            if (node < 0 || node >= NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            int count = offsets[node + 1] - offsets[node];
            int[] result = new int[count];
            Array.Copy(neighbors, offsets[node], result, 0, count);
            return result;
        }

        /// <summary>Returns a copy of a node's layout coordinates.</summary>
        /// <param name="node">Node index.</param>
        /// <exception cref="InvalidOperationException">The topology has no layout positions.</exception>
        public VecN GetLayoutPosition(int node)
        {
            if (!HasLayoutPositions) throw new InvalidOperationException("This topology has no layout positions.");
            if (node < 0 || node >= NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            VecN result = new VecN(layoutDimension);
            int baseIndex = node * layoutDimension;
            for (int d = 0; d < layoutDimension; d++) result[d] = layoutPositions[baseIndex + d];
            return result;
        }

        /// <summary>Creates a 1D chain with <paramref name="nodes"/> nodes (N-1 edges).</summary>
        /// <param name="nodes">Number of nodes, at least 2.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Chain(int nodes, double weight = 1.0)
        {
            if (nodes < 2) throw new ArgumentOutOfRangeException(nameof(nodes), "A chain needs at least 2 nodes.");
            List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>(nodes - 1);
            for (int i = 0; i < nodes - 1; i++) edges.Add(new GraphLatticeEdge(i, i + 1, weight));
            double[] positions = new double[nodes * 2];
            for (int i = 0; i < nodes; i++) positions[i * 2] = i;
            return new GraphLatticeTopology(nodes, edges, 2, positions);
        }

        /// <summary>Creates a 1D periodic ring with <paramref name="nodes"/> nodes.</summary>
        /// <param name="nodes">Number of nodes, at least 3.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Ring(int nodes, double weight = 1.0)
        {
            if (nodes < 3) throw new ArgumentOutOfRangeException(nameof(nodes), "A ring needs at least 3 nodes.");
            List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>(nodes);
            for (int i = 0; i < nodes; i++) edges.Add(new GraphLatticeEdge(i, (i + 1) % nodes, weight));
            double[] positions = new double[nodes * 2];
            for (int i = 0; i < nodes; i++)
            {
                double angle = 2.0 * Math.PI * i / nodes;
                positions[i * 2] = Math.Cos(angle);
                positions[i * 2 + 1] = Math.Sin(angle);
            }
            return new GraphLatticeTopology(nodes, edges, 2, positions);
        }

        /// <summary>Creates a 2D square lattice with optional periodic wrap-around.</summary>
        /// <param name="rows">Number of rows, at least 2.</param>
        /// <param name="columns">Number of columns, at least 2.</param>
        /// <param name="periodic">True to connect opposite boundaries (torus).</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology SquareLattice(int rows, int columns, bool periodic = false, double weight = 1.0)
        {
            if (rows < 2) throw new ArgumentOutOfRangeException(nameof(rows), "Rows must be at least 2.");
            if (columns < 2) throw new ArgumentOutOfRangeException(nameof(columns), "Columns must be at least 2.");
            List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>();
            HashSet<long> seen = new HashSet<long>();

            void Add(int a, int b)
            {
                if (a == b) return;
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                long key = ((long)lo << 32) | (uint)hi;
                if (seen.Add(key)) edges.Add(new GraphLatticeEdge(lo, hi, weight));
            }

            int Index(int r, int c) => r * columns + c;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    int here = Index(r, c);
                    if (periodic)
                    {
                        Add(here, Index(r, (c + 1) % columns));
                        Add(here, Index((r + 1) % rows, c));
                    }
                    else
                    {
                        if (c + 1 < columns) Add(here, Index(r, c + 1));
                        if (r + 1 < rows) Add(here, Index(r + 1, c));
                    }
                }
            }
            double[] positions = new double[rows * columns * 2];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    int node = r * columns + c;
                    positions[node * 2] = c;
                    positions[node * 2 + 1] = r;
                }
            }
            return new GraphLatticeTopology(rows * columns, edges, 2, positions);
        }

        /// <summary>Creates a 2D triangular lattice with optional periodic wrap-around.</summary>
        /// <param name="rows">Number of rows, at least 2.</param>
        /// <param name="columns">Number of columns, at least 2.</param>
        /// <param name="periodic">True to connect opposite boundaries.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Triangular(int rows, int columns, bool periodic = false, double weight = 1.0)
        {
            if (rows < 2) throw new ArgumentOutOfRangeException(nameof(rows), "Rows must be at least 2.");
            if (columns < 2) throw new ArgumentOutOfRangeException(nameof(columns), "Columns must be at least 2.");
            if (!double.IsFinite(weight) || weight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Weight must be finite and positive.");
            List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>();
            HashSet<long> seen = new HashSet<long>();
            void Add(int a, int b)
            {
                if (a == b) return;
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                long key = ((long)lo << 32) | (uint)hi;
                if (seen.Add(key)) edges.Add(new GraphLatticeEdge(lo, hi, weight));
            }
            int Index(int r, int c) => r * columns + c;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    int here = Index(r, c);
                    int diagonalColumn = (r & 1) == 0 ? c + 1 : c - 1;
                    if (periodic)
                    {
                        Add(here, Index(r, (c + 1) % columns));
                        Add(here, Index((r + 1) % rows, c));
                        int wrappedDiagonal = ((diagonalColumn % columns) + columns) % columns;
                        Add(here, Index((r + 1) % rows, wrappedDiagonal));
                    }
                    else
                    {
                        if (c + 1 < columns) Add(here, Index(r, c + 1));
                        if (r + 1 < rows)
                        {
                            Add(here, Index(r + 1, c));
                            if (diagonalColumn >= 0 && diagonalColumn < columns)
                                Add(here, Index(r + 1, diagonalColumn));
                        }
                    }
                }
            }
            double[] positions = new double[rows * columns * 2];
            double rowSpacing = Math.Sqrt(3.0) * 0.5;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    int node = r * columns + c;
                    positions[node * 2] = c - 0.5 * (r & 1);
                    positions[node * 2 + 1] = r * rowSpacing;
                }
            }
            return new GraphLatticeTopology(rows * columns, edges, 2, positions);
        }

        /// <summary>Creates a 3D cubic lattice with optional periodic wrap-around.</summary>
        /// <param name="rows">Number of x rows, at least 2.</param>
        /// <param name="columns">Number of y columns, at least 2.</param>
        /// <param name="depth">Number of z layers, at least 2.</param>
        /// <param name="periodic">True to connect opposite boundaries.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Cubic(int rows, int columns, int depth, bool periodic = false, double weight = 1.0)
        {
            if (rows < 2) throw new ArgumentOutOfRangeException(nameof(rows), "Rows must be at least 2.");
            if (columns < 2) throw new ArgumentOutOfRangeException(nameof(columns), "Columns must be at least 2.");
            if (depth < 2) throw new ArgumentOutOfRangeException(nameof(depth), "Depth must be at least 2.");
            if (!double.IsFinite(weight) || weight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Weight must be finite and positive.");
            List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>();
            HashSet<long> seen = new HashSet<long>();
            void Add(int a, int b)
            {
                if (a == b) return;
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                long key = ((long)lo << 32) | (uint)hi;
                if (seen.Add(key)) edges.Add(new GraphLatticeEdge(lo, hi, weight));
            }
            int Index(int r, int c, int d) => (r * columns + c) * depth + d;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    for (int d = 0; d < depth; d++)
                    {
                        int here = Index(r, c, d);
                        if (periodic)
                        {
                            Add(here, Index((r + 1) % rows, c, d));
                            Add(here, Index(r, (c + 1) % columns, d));
                            Add(here, Index(r, c, (d + 1) % depth));
                        }
                        else
                        {
                            if (r + 1 < rows) Add(here, Index(r + 1, c, d));
                            if (c + 1 < columns) Add(here, Index(r, c + 1, d));
                            if (d + 1 < depth) Add(here, Index(r, c, d + 1));
                        }
                    }
                }
            }
            double[] positions = new double[rows * columns * depth * 3];
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    for (int d = 0; d < depth; d++)
                    {
                        int node = Index(r, c, d);
                        positions[node * 3] = c;
                        positions[node * 3 + 1] = r;
                        positions[node * 3 + 2] = d;
                    }
                }
            }
            return new GraphLatticeTopology(rows * columns * depth, edges, 3, positions);
        }

        /// <summary>
        /// Creates an octahedron skeleton (frequency 1) or a geodesic-subdivided octahedron on the unit sphere.
        /// Frequency n has 4n^2 + 2 nodes and 12n^2 edges.
        /// </summary>
        /// <param name="frequency">Geodesic subdivision frequency, at least 1 and at most 64.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Octahedron(int frequency = 1, double weight = 1.0)
        {
            double[] raw =
            {
                1, 0, 0, -1, 0, 0,
                0, 1, 0, 0, -1, 0,
                0, 0, 1, 0, 0, -1,
            };
            return CreatePolyhedron(raw, frequency, triangulated: true, weight);
        }

        /// <summary>
        /// Creates an icosahedron skeleton (frequency 1) or a geodesic-subdivided icosahedron on the unit sphere.
        /// Frequency n has 10n^2 + 2 nodes and 30n^2 edges.
        /// </summary>
        /// <param name="frequency">Geodesic subdivision frequency, at least 1 and at most 64.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Icosahedron(int frequency = 1, double weight = 1.0)
        {
            double phi = (1.0 + Math.Sqrt(5.0)) * 0.5;
            List<double> raw = new List<double>();
            foreach (double s1 in new[] { -1.0, 1.0 })
            {
                foreach (double s2 in new[] { -1.0, 1.0 })
                {
                    raw.AddRange(new[] { 0.0, s1, s2 * phi });
                    raw.AddRange(new[] { s1, s2 * phi, 0.0 });
                    raw.AddRange(new[] { s2 * phi, 0.0, s1 });
                }
            }
            return CreatePolyhedron(raw.ToArray(), frequency, triangulated: true, weight);
        }

        /// <summary>Creates the exact dodecahedron skeleton on the unit sphere (20 nodes, 30 edges).</summary>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology Dodecahedron(double weight = 1.0)
        {
            double phi = (1.0 + Math.Sqrt(5.0)) * 0.5;
            double inversePhi = 1.0 / phi;
            List<double> raw = new List<double>();
            foreach (double x in new[] { -1.0, 1.0 })
            {
                foreach (double y in new[] { -1.0, 1.0 })
                {
                    foreach (double z in new[] { -1.0, 1.0 })
                        raw.AddRange(new[] { x, y, z });
                }
            }
            foreach (double s1 in new[] { -1.0, 1.0 })
            {
                foreach (double s2 in new[] { -1.0, 1.0 })
                {
                    raw.AddRange(new[] { 0.0, s1 * inversePhi, s2 * phi });
                    raw.AddRange(new[] { s1 * inversePhi, s2 * phi, 0.0 });
                    raw.AddRange(new[] { s2 * phi, 0.0, s1 * inversePhi });
                }
            }
            return CreatePolyhedron(raw.ToArray(), 1, triangulated: false, weight);
        }

        private static GraphLatticeTopology CreatePolyhedron(double[] rawPositions, int frequency, bool triangulated, double weight)
        {
            if (frequency < 1 || frequency > 64)
                throw new ArgumentOutOfRangeException(nameof(frequency), "Polyhedron frequency must be between 1 and 64.");
            if (!double.IsFinite(weight) || weight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Weight must be finite and positive.");
            if (rawPositions.Length % 3 != 0 || rawPositions.Length == 0)
                throw new ArgumentException("Polyhedron positions must be triples.", nameof(rawPositions));
            int baseCount = rawPositions.Length / 3;
            double[] basePositions = new double[baseCount * 3];
            for (int i = 0; i < baseCount; i++)
            {
                double x = rawPositions[i * 3], y = rawPositions[i * 3 + 1], z = rawPositions[i * 3 + 2];
                double length = Math.Sqrt(x * x + y * y + z * z);
                basePositions[i * 3] = x / length;
                basePositions[i * 3 + 1] = y / length;
                basePositions[i * 3 + 2] = z / length;
            }
            double minimumDistance = double.PositiveInfinity;
            for (int i = 0; i < baseCount; i++)
            {
                for (int j = i + 1; j < baseCount; j++)
                {
                    double distance = Distance3(basePositions, i, j);
                    if (distance < minimumDistance) minimumDistance = distance;
                }
            }
            double threshold = minimumDistance * 1.05;
            HashSet<long> baseEdges = new HashSet<long>();
            for (int i = 0; i < baseCount; i++)
            {
                for (int j = i + 1; j < baseCount; j++)
                {
                    if (Distance3(basePositions, i, j) <= threshold)
                        baseEdges.Add(((long)i << 32) | (uint)j);
                }
            }
            List<int[]> triangles = new List<int[]>();
            if (triangulated)
            {
                for (int i = 0; i < baseCount; i++)
                {
                    for (int j = i + 1; j < baseCount; j++)
                    {
                        if (!HasBaseEdge(baseEdges, i, j)) continue;
                        for (int k = j + 1; k < baseCount; k++)
                        {
                            if (HasBaseEdge(baseEdges, i, k) && HasBaseEdge(baseEdges, j, k))
                                triangles.Add(new[] { i, j, k });
                        }
                    }
                }
            }
            if (frequency == 1)
            {
                List<GraphLatticeEdge> edges = new List<GraphLatticeEdge>();
                foreach (long key in baseEdges.OrderBy(value => value))
                {
                    int a = (int)(key >> 32);
                    int b = (int)(key & 0xFFFFFFFFL);
                    edges.Add(new GraphLatticeEdge(a, b, weight));
                }
                return new GraphLatticeTopology(baseCount, edges, 3, basePositions);
            }
            if (!triangulated)
                throw new ArgumentOutOfRangeException(nameof(frequency), "Only triangle-faced polyhedra support frequency subdivision.");

            Dictionary<(long X, long Y, long Z), int> vertexByKey = new Dictionary<(long, long, long), int>();
            List<double> positions = new List<double>();
            int GetOrAddVertex(double x, double y, double z)
            {
                double length = Math.Sqrt(x * x + y * y + z * z);
                x /= length; y /= length; z /= length;
                (long, long, long) key = (
                    (long)Math.Round(x * 1e7),
                    (long)Math.Round(y * 1e7),
                    (long)Math.Round(z * 1e7));
                if (vertexByKey.TryGetValue(key, out int existing)) return existing;
                int index = positions.Count / 3;
                positions.Add(x); positions.Add(y); positions.Add(z);
                vertexByKey.Add(key, index);
                return index;
            }
            for (int i = 0; i < baseCount; i++)
                _ = GetOrAddVertex(basePositions[i * 3], basePositions[i * 3 + 1], basePositions[i * 3 + 2]);

            HashSet<long> finalEdges = new HashSet<long>();
            void AddFinalEdge(int a, int b)
            {
                if (a == b) return;
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                finalEdges.Add(((long)lo << 32) | (uint)hi);
            }
            int n = frequency;
            int[,] grid = new int[n + 1, n + 1];
            foreach (int[] face in triangles)
            {
                int a = face[0], b = face[1], c = face[2];
                double ax = basePositions[a * 3], ay = basePositions[a * 3 + 1], az = basePositions[a * 3 + 2];
                double bx = basePositions[b * 3], by = basePositions[b * 3 + 1], bz = basePositions[b * 3 + 2];
                double cx = basePositions[c * 3], cy = basePositions[c * 3 + 1], cz = basePositions[c * 3 + 2];
                for (int i = 0; i <= n; i++)
                {
                    for (int j = 0; j <= n - i; j++)
                    {
                        int k = n - i - j;
                        grid[i, j] = GetOrAddVertex(
                            (i * ax + j * bx + k * cx) / n,
                            (i * ay + j * by + k * cy) / n,
                            (i * az + j * bz + k * cz) / n);
                    }
                }
                for (int i = 0; i < n; i++)
                {
                    for (int j = 0; j < n - i; j++)
                    {
                        int v0 = grid[i, j];
                        int v1 = grid[i + 1, j];
                        int v2 = grid[i, j + 1];
                        AddFinalEdge(v0, v1); AddFinalEdge(v1, v2); AddFinalEdge(v2, v0);
                        if (i + j < n - 1)
                        {
                            int v3 = grid[i + 1, j + 1];
                            AddFinalEdge(v1, v3); AddFinalEdge(v3, v2); AddFinalEdge(v2, v1);
                        }
                    }
                }
            }
            int vertexCount = positions.Count / 3;
            if (vertexCount > 100_000)
                throw new ArgumentOutOfRangeException(nameof(frequency), "Subdivided polyhedron exceeds the node limit.");
            List<GraphLatticeEdge> finalEdgeList = new List<GraphLatticeEdge>(finalEdges.Count);
            foreach (long key in finalEdges.OrderBy(value => value))
            {
                int a = (int)(key >> 32);
                int b = (int)(key & 0xFFFFFFFFL);
                finalEdgeList.Add(new GraphLatticeEdge(a, b, weight));
            }
            return new GraphLatticeTopology(vertexCount, finalEdgeList, 3, positions.ToArray());
        }

        private static bool HasBaseEdge(HashSet<long> edges, int a, int b)
        {
            if (a > b) (a, b) = (b, a);
            return edges.Contains(((long)a << 32) | (uint)b);
        }

        private static double Distance3(double[] positions, int i, int j)
        {
            double dx = positions[i * 3] - positions[j * 3];
            double dy = positions[i * 3 + 1] - positions[j * 3 + 1];
            double dz = positions[i * 3 + 2] - positions[j * 3 + 2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// Creates a deterministic random geometric graph in the unit cube of <paramref name="layoutDimensions"/>
        /// dimensions. Pairs within <paramref name="radius"/> are connected. With <paramref name="ensureConnected"/>
        /// true, remaining components are joined by the shortest repaired edges in deterministic order.
        /// </summary>
        /// <param name="nodes">Number of nodes, at least 2.</param>
        /// <param name="radius">Connection radius, positive and finite.</param>
        /// <param name="seed">Seed for point placement and repair ordering.</param>
        /// <param name="layoutDimensions">Layout dimension, between 1 and 8.</param>
        /// <param name="ensureConnected">True to connect disconnected components with shortest repair edges.</param>
        /// <param name="weight">Positive base edge weight.</param>
        public static GraphLatticeTopology RandomGeometric(int nodes, double radius, ulong seed,
            int layoutDimensions = 2, bool ensureConnected = true, double weight = 1.0)
        {
            if (nodes < 2) throw new ArgumentOutOfRangeException(nameof(nodes), "Random geometric graph needs at least 2 nodes.");
            if (!double.IsFinite(radius) || radius <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(radius), "Radius must be finite and positive.");
            if (layoutDimensions < 1 || layoutDimensions > 8)
                throw new ArgumentOutOfRangeException(nameof(layoutDimensions), "Layout dimension must be between 1 and 8.");
            if (!double.IsFinite(weight) || weight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Weight must be finite and positive.");

            double[] positions = new double[nodes * layoutDimensions];
            SeededRandom random = new SeededRandom(seed);
            for (int i = 0; i < positions.Length; i++) positions[i] = random.NextDouble();
            return BuildGeometricTopology(nodes, positions, layoutDimensions, radius, ensureConnected, weight);
        }

        /// <summary>
        /// Creates a deterministic Poisson-disc (blue-noise) graph. Points are generated with Bridson-style
        /// dart throwing in 2D or 3D until <paramref name="nodes"/> points are accepted, so pairwise spacing is at
        /// least <paramref name="radius"/>. Pairs within <paramref name="connectionRadius"/> are connected; the
        /// default connection radius is 1.8 times the minimum spacing.
        /// </summary>
        /// <param name="nodes">Number of nodes, at least 2.</param>
        /// <param name="radius">Minimum point spacing, positive and finite.</param>
        /// <param name="seed">Seed for deterministic placement.</param>
        /// <param name="layoutDimensions">Layout dimension: 2 or 3.</param>
        /// <param name="ensureConnected">True to connect disconnected components with shortest repair edges.</param>
        /// <param name="weight">Positive base edge weight.</param>
        /// <param name="connectionRadius">Connection radius; pass zero or negative to use 1.8 * radius.</param>
        public static GraphLatticeTopology PoissonDisc(int nodes, double radius, ulong seed,
            int layoutDimensions = 2, bool ensureConnected = true, double weight = 1.0, double connectionRadius = 0.0)
        {
            if (nodes < 2) throw new ArgumentOutOfRangeException(nameof(nodes), "Poisson-disc graph needs at least 2 nodes.");
            if (!double.IsFinite(radius) || radius <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(radius), "Radius must be finite and positive.");
            if (layoutDimensions != 2 && layoutDimensions != 3)
                throw new ArgumentOutOfRangeException(nameof(layoutDimensions), "Poisson-disc layout dimension must be 2 or 3.");
            if (!double.IsFinite(weight) || weight <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(weight), "Weight must be finite and positive.");
            if (connectionRadius <= 0.0) connectionRadius = 1.8 * radius;
            if (!double.IsFinite(connectionRadius) || connectionRadius <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(connectionRadius), "Connection radius must be finite and positive.");

            double[] positions = GeneratePoissonDiscPoints(nodes, radius, seed, layoutDimensions);
            return BuildGeometricTopology(nodes, positions, layoutDimensions, connectionRadius, ensureConnected, weight);
        }

        private static double[] GeneratePoissonDiscPoints(int nodes, double radius, ulong seed, int dimensions)
        {
            // A generous domain keeps Bridson's active-list process from running out of room.
            double side = 2.0 * radius * Math.Pow(nodes, 1.0 / dimensions) + 2.0 * radius;
            double cellSize = radius / Math.Sqrt(dimensions);
            int gridN = Math.Max(1, (int)Math.Ceiling(side / cellSize) + 1);
            int gridCount = dimensions == 2 ? gridN * gridN : gridN * gridN * gridN;
            int[] grid = new int[gridCount];
            Array.Fill(grid, -1);
            double[] points = new double[nodes * dimensions];
            int[] active = new int[nodes];
            SeededRandom random = new SeededRandom(seed);
            double radiusSquared = radius * radius;
            int pointCount = 0;
            int activeCount = 0;

            static int CellIndex2(int gx, int gy, int gridN) => gx * gridN + gy;
            static int CellIndex3(int gx, int gy, int gz, int gridN) => (gx * gridN + gy) * gridN + gz;

            int Index(int[] gridArray, int gx, int gy, int gz, int gridN)
                => dimensions == 2 ? CellIndex2(gx, gy, gridN) : CellIndex3(gx, gy, gz, gridN);

            int startIndex = pointCount++;
            double margin = radius;
            for (int d = 0; d < dimensions; d++)
                points[startIndex * dimensions + d] = margin + random.NextDouble() * Math.Max(0.0, side - 2.0 * margin);
            int startX = Math.Min(gridN - 1, (int)(points[startIndex * dimensions] / cellSize));
            int startY = Math.Min(gridN - 1, (int)(points[startIndex * dimensions + 1] / cellSize));
            int startZ = dimensions == 3 ? Math.Min(gridN - 1, (int)(points[startIndex * dimensions + 2] / cellSize)) : 0;
            grid[Index(grid, startX, startY, startZ, gridN)] = startIndex;
            active[activeCount++] = startIndex;

            double[] candidate = new double[dimensions];
            while (pointCount < nodes && activeCount > 0)
            {
                int activeSlot = (int)(random.NextDouble() * activeCount);
                if (activeSlot >= activeCount) activeSlot = activeCount - 1;
                int source = active[activeSlot];
                bool accepted = false;
                for (int attempt = 0; attempt < 30 && !accepted; attempt++)
                {
                    if (dimensions == 2)
                    {
                        double angle = 2.0 * Math.PI * random.NextDouble();
                        double distance = radius * (1.0 + random.NextDouble());
                        candidate[0] = points[source * dimensions] + Math.Cos(angle) * distance;
                        candidate[1] = points[source * dimensions + 1] + Math.Sin(angle) * distance;
                    }
                    else
                    {
                        double z = 2.0 * random.NextDouble() - 1.0;
                        double phi = 2.0 * Math.PI * random.NextDouble();
                        double rxy = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
                        double distance = radius * (1.0 + random.NextDouble());
                        candidate[0] = points[source * dimensions] + rxy * Math.Cos(phi) * distance;
                        candidate[1] = points[source * dimensions + 1] + rxy * Math.Sin(phi) * distance;
                        candidate[2] = points[source * dimensions + 2] + z * distance;
                    }

                    bool inDomain = true;
                    for (int d = 0; d < dimensions; d++)
                    {
                        if (candidate[d] < 0.0 || candidate[d] >= side)
                        {
                            inDomain = false;
                            break;
                        }
                    }
                    if (!inDomain) continue;

                    int gx = Math.Min(gridN - 1, (int)(candidate[0] / cellSize));
                    int gy = Math.Min(gridN - 1, (int)(candidate[1] / cellSize));
                    int gz = dimensions == 3 ? Math.Min(gridN - 1, (int)(candidate[2] / cellSize)) : 0;
                    bool tooClose = false;
                    // Cell size is radius / sqrt(dimensions), so a point closer than radius can be two cells away.
                    int zLo = dimensions == 3 ? Math.Max(0, gz - 2) : 0;
                    int zHi = dimensions == 3 ? Math.Min(gridN - 1, gz + 2) : 0;
                    for (int x = Math.Max(0, gx - 2); x <= Math.Min(gridN - 1, gx + 2) && !tooClose; x++)
                    {
                        for (int y = Math.Max(0, gy - 2); y <= Math.Min(gridN - 1, gy + 2) && !tooClose; y++)
                        {
                            for (int z = zLo; z <= zHi && !tooClose; z++)
                            {
                                int other = grid[Index(grid, x, y, z, gridN)];
                                if (other < 0) continue;
                                double sum = 0.0;
                                for (int d = 0; d < dimensions; d++)
                                {
                                    double delta = candidate[d] - points[other * dimensions + d];
                                    sum += delta * delta;
                                }
                                if (sum < radiusSquared) tooClose = true;
                            }
                        }
                    }
                    if (tooClose) continue;

                    int acceptedIndex = pointCount++;
                    for (int d = 0; d < dimensions; d++)
                        points[acceptedIndex * dimensions + d] = candidate[d];
                    grid[Index(grid, gx, gy, gz, gridN)] = acceptedIndex;
                    active[activeCount++] = acceptedIndex;
                    accepted = true;
                }
                if (!accepted)
                {
                    activeCount--;
                    if (activeSlot < activeCount) active[activeSlot] = active[activeCount];
                }
            }
            if (pointCount < nodes)
                throw new InvalidOperationException($"Poisson-disc generation accepted only {pointCount} of {nodes} points.");
            return points;
        }

        /// <summary>Largest edge set a generated topology may produce, matching the explicit-topology limit.</summary>
        internal const int MaximumGeneratedEdges = 2_000_000;

        // All pairs of nodes within connectionRadius, found through a uniform spatial hash so the
        // cost grows with the number of neighbours instead of n squared. The distance predicate is
        // the same as a brute-force scan, and the result is sorted, so the output is identical.
        private static List<(int A, int B)> FindRadiusPairs(int nodes, double[] positions, int layoutDimensions,
            double connectionRadius)
        {
            List<(int A, int B)> pairs = new List<(int, int)>();
            if (nodes < 2) return pairs;
            double cell = connectionRadius > 0.0 && double.IsFinite(connectionRadius) ? connectionRadius : 1.0;
            double radiusSquared = connectionRadius * connectionRadius;
            Dictionary<(long X, long Y, long Z), List<int>> grid = new Dictionary<(long, long, long), List<int>>();
            (long X, long Y, long Z) CellOf(int node)
            {
                int b = node * layoutDimensions;
                return ((long)Math.Floor(positions[b] / cell),
                    layoutDimensions > 1 ? (long)Math.Floor(positions[b + 1] / cell) : 0L,
                    layoutDimensions > 2 ? (long)Math.Floor(positions[b + 2] / cell) : 0L);
            }

            for (int i = 0; i < nodes; i++)
            {
                (long x, long y, long z) = CellOf(i);
                // A point within the radius lies in the same or an adjacent cell (cell size == radius).
                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        for (long dz = -1; dz <= 1; dz++)
                        {
                            if (!grid.TryGetValue((x + dx, y + dy, z + dz), out List<int>? bucket)) continue;
                            foreach (int j in bucket)
                            {
                                if (SquaredDistance(positions, layoutDimensions, i, j) > radiusSquared) continue;
                                pairs.Add((Math.Min(i, j), Math.Max(i, j)));
                                if (pairs.Count > MaximumGeneratedEdges)
                                {
                                    throw new InvalidOperationException(
                                        $"The geometric topology exceeds the {MaximumGeneratedEdges:N0} edge limit; reduce 'nodes' or 'radius'.");
                                }
                            }
                        }
                    }
                }
                if (!grid.TryGetValue((x, y, z), out List<int>? own))
                {
                    own = new List<int>();
                    grid[(x, y, z)] = own;
                }
                own.Add(i);
            }
            pairs.Sort();
            return pairs;
        }

        private static GraphLatticeTopology BuildGeometricTopology(int nodes, double[] positions, int layoutDimensions,
            double connectionRadius, bool ensureConnected, double weight)
        {
            List<(int A, int B)> pairs = FindRadiusPairs(nodes, positions, layoutDimensions, connectionRadius);
            HashSet<long> existing = new HashSet<long>();
            foreach ((int a, int b) in pairs) existing.Add(((long)a << 32) | (uint)b);

            if (ensureConnected)
            {
                List<int>[] adjacency = new List<int>[nodes];
                for (int i = 0; i < nodes; i++) adjacency[i] = new List<int>();
                foreach ((int a, int b) in pairs)
                {
                    adjacency[a].Add(b);
                    adjacency[b].Add(a);
                }

                int[] components = new int[nodes];
                while (true)
                {
                    Array.Fill(components, -1);
                    int count = 0;
                    Queue<int> queue = new Queue<int>();
                    for (int start = 0; start < nodes; start++)
                    {
                        if (components[start] >= 0) continue;
                        components[start] = count;
                        queue.Enqueue(start);
                        while (queue.Count > 0)
                        {
                            int u = queue.Dequeue();
                            foreach (int v in adjacency[u])
                            {
                                if (components[v] >= 0) continue;
                                components[v] = count;
                                queue.Enqueue(v);
                            }
                        }
                        count++;
                    }
                    if (count <= 1) break;

                    double bestDistance = double.PositiveInfinity;
                    int bestA = -1, bestB = -1;
                    for (int i = 0; i < nodes; i++)
                    {
                        for (int j = i + 1; j < nodes; j++)
                        {
                            if (components[i] == components[j]) continue;
                            double distance = SquaredDistance(positions, layoutDimensions, i, j);
                            if (distance < bestDistance)
                            {
                                bestDistance = distance;
                                bestA = i;
                                bestB = j;
                            }
                        }
                    }
                    if (bestA < 0) break;
                    int lo = Math.Min(bestA, bestB), hi = Math.Max(bestA, bestB);
                    pairs.Add((lo, hi));
                    existing.Add(((long)lo << 32) | (uint)hi);
                    adjacency[lo].Add(hi);
                    adjacency[hi].Add(lo);
                }
            }

            pairs.Sort((left, right) =>
            {
                int cmp = left.A.CompareTo(right.A);
                return cmp != 0 ? cmp : left.B.CompareTo(right.B);
            });
            GraphLatticeEdge[] edges = new GraphLatticeEdge[pairs.Count];
            for (int i = 0; i < pairs.Count; i++) edges[i] = new GraphLatticeEdge(pairs[i].A, pairs[i].B, weight);
            return new GraphLatticeTopology(nodes, edges, layoutDimensions, positions);
        }

        private static double SquaredDistance(double[] positions, int dims, int i, int j)
        {
            double sum = 0.0;
            int baseI = i * dims, baseJ = j * dims;
            for (int d = 0; d < dims; d++)
            {
                double delta = positions[baseI + d] - positions[baseJ + d];
                sum += delta * delta;
            }
            return sum;
        }
    }
}
