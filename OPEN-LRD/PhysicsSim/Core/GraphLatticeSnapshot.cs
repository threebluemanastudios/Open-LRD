using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Stable, immutable snapshot contract of a graph-lattice tick: header metadata, topology endpoints,
    /// layout coordinates, node state vectors, signed saturations, dominant components, edge routing costs,
    /// edge fluxes, and diagnostics. Rendering and replay consume this contract and never feed state back
    /// into the solver.
    /// </summary>
    public sealed class GraphLatticeSnapshot
    {
        private readonly int[] edgeA;
        private readonly int[] edgeB;
        private readonly double[] nodeStates;
        private readonly double[] saturations;
        private readonly int[] dominantComponents;
        private readonly double[] edgeCosts;
        private readonly double[] edgeFluxes;
        private readonly double[] layoutPositions;
        private readonly ReadOnlyCollection<int> edgeAView;
        private readonly ReadOnlyCollection<int> edgeBView;
        private readonly ReadOnlyCollection<double> nodeStatesView;
        private readonly ReadOnlyCollection<double> saturationsView;
        private readonly ReadOnlyCollection<int> dominantComponentsView;
        private readonly ReadOnlyCollection<double> edgeCostsView;
        private readonly ReadOnlyCollection<double> edgeFluxesView;
        private readonly ReadOnlyCollection<double> layoutPositionsView;

        /// <summary>Creates a validated snapshot. Arrays are copied.</summary>
        /// <param name="tick">Completed tick count.</param>
        /// <param name="time">Simulation time.</param>
        /// <param name="seed">Run seed.</param>
        /// <param name="dimension">Components per node, at least 1.</param>
        /// <param name="edgeCount">Number of undirected edges, non-negative.</param>
        /// <param name="nodeStates">Row-major node vectors, length <c>nodeCount * dimension</c>.</param>
        /// <param name="saturations">Signed node loads, length nodeCount.</param>
        /// <param name="dominantComponents">Dominant component index per node, length nodeCount.</param>
        /// <param name="edgeA">First endpoint of each edge, length edgeCount.</param>
        /// <param name="edgeB">Second endpoint of each edge, length edgeCount.</param>
        /// <param name="edgeCosts">Edge routing costs, length edgeCount.</param>
        /// <param name="edgeFluxes">Last edge fluxes in row-major <c>edge * dimension + component</c> order.</param>
        /// <param name="layoutDimension">Layout coordinate dimension, zero when no positions are present.</param>
        /// <param name="layoutPositions">Row-major layout coordinates, length <c>nodeCount * layoutDimension</c>.</param>
        /// <param name="diagnostics">Diagnostics for the snapshot tick.</param>
        public GraphLatticeSnapshot(long tick, double time, ulong seed, int dimension, int edgeCount,
            double[] nodeStates, double[] saturations, int[] dominantComponents, int[] edgeA, int[] edgeB,
            double[] edgeCosts, double[] edgeFluxes, int layoutDimension, double[] layoutPositions,
            GraphLatticeDiagnostics diagnostics)
        {
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
            if (dimension < 1) throw new ArgumentOutOfRangeException(nameof(dimension));
            if (edgeCount < 0) throw new ArgumentOutOfRangeException(nameof(edgeCount));
            if (layoutDimension < 0) throw new ArgumentOutOfRangeException(nameof(layoutDimension));
            if (nodeStates is null) throw new ArgumentNullException(nameof(nodeStates));
            if (saturations is null) throw new ArgumentNullException(nameof(saturations));
            if (dominantComponents is null) throw new ArgumentNullException(nameof(dominantComponents));
            if (edgeA is null) throw new ArgumentNullException(nameof(edgeA));
            if (edgeB is null) throw new ArgumentNullException(nameof(edgeB));
            if (edgeCosts is null) throw new ArgumentNullException(nameof(edgeCosts));
            if (edgeFluxes is null) throw new ArgumentNullException(nameof(edgeFluxes));
            if (layoutPositions is null) throw new ArgumentNullException(nameof(layoutPositions));
            int nodeCount = saturations.Length;
            if (nodeCount < 1) throw new ArgumentException("At least one node is required.", nameof(saturations));
            if (nodeStates.Length != checked(nodeCount * dimension))
                throw new ArgumentException("Node state array length does not match node count times dimension.", nameof(nodeStates));
            if (dominantComponents.Length != nodeCount)
                throw new ArgumentException("Dominant component array length must match node count.", nameof(dominantComponents));
            if (edgeA.Length != edgeCount || edgeB.Length != edgeCount)
                throw new ArgumentException("Edge endpoint array lengths must match edge count.", nameof(edgeA));
            if (edgeCosts.Length != edgeCount)
                throw new ArgumentException("Edge cost array length must match edge count.", nameof(edgeCosts));
            if (edgeFluxes.Length != checked(edgeCount * dimension))
                throw new ArgumentException("Edge flux array length must match edge count times dimension.", nameof(edgeFluxes));
            if (layoutPositions.Length != checked(nodeCount * layoutDimension))
                throw new ArgumentException("Layout position array length must match node count times layout dimension.", nameof(layoutPositions));

            for (int i = 0; i < nodeStates.Length; i++)
                if (!double.IsFinite(nodeStates[i])) throw new ArgumentException("Node states must be finite.", nameof(nodeStates));
            for (int i = 0; i < saturations.Length; i++)
                if (!double.IsFinite(saturations[i])) throw new ArgumentException("Saturations must be finite.", nameof(saturations));
            for (int i = 0; i < edgeCosts.Length; i++)
                if (!double.IsFinite(edgeCosts[i])) throw new ArgumentException("Edge costs must be finite.", nameof(edgeCosts));
            for (int i = 0; i < edgeFluxes.Length; i++)
                if (!double.IsFinite(edgeFluxes[i])) throw new ArgumentException("Edge fluxes must be finite.", nameof(edgeFluxes));
            for (int i = 0; i < layoutPositions.Length; i++)
                if (!double.IsFinite(layoutPositions[i])) throw new ArgumentException("Layout positions must be finite.", nameof(layoutPositions));
            for (int i = 0; i < dominantComponents.Length; i++)
                if (dominantComponents[i] < 0 || dominantComponents[i] >= dimension)
                    throw new ArgumentException("Dominant component index is outside dimension.", nameof(dominantComponents));
            for (int i = 0; i < edgeCount; i++)
            {
                if (edgeA[i] < 0 || edgeA[i] >= nodeCount || edgeB[i] < 0 || edgeB[i] >= nodeCount || edgeA[i] == edgeB[i])
                    throw new ArgumentException("Edge endpoints are outside node count or form a self-loop.", nameof(edgeA));
            }

            Tick = tick;
            Time = time;
            Seed = seed;
            Dimension = dimension;
            EdgeCount = edgeCount;
            NodeCount = nodeCount;
            LayoutDimension = layoutDimension;
            Diagnostics = diagnostics;
            this.edgeA = (int[])edgeA.Clone();
            this.edgeB = (int[])edgeB.Clone();
            this.nodeStates = (double[])nodeStates.Clone();
            this.saturations = (double[])saturations.Clone();
            this.dominantComponents = (int[])dominantComponents.Clone();
            this.edgeCosts = (double[])edgeCosts.Clone();
            this.edgeFluxes = (double[])edgeFluxes.Clone();
            this.layoutPositions = (double[])layoutPositions.Clone();
            edgeAView = Array.AsReadOnly(this.edgeA);
            edgeBView = Array.AsReadOnly(this.edgeB);
            nodeStatesView = Array.AsReadOnly(this.nodeStates);
            saturationsView = Array.AsReadOnly(this.saturations);
            dominantComponentsView = Array.AsReadOnly(this.dominantComponents);
            edgeCostsView = Array.AsReadOnly(this.edgeCosts);
            edgeFluxesView = Array.AsReadOnly(this.edgeFluxes);
            layoutPositionsView = Array.AsReadOnly(this.layoutPositions);
        }

        /// <summary>Completed tick count.</summary>
        public long Tick { get; }

        /// <summary>Simulation time.</summary>
        public double Time { get; }

        /// <summary>Run seed.</summary>
        public ulong Seed { get; }

        /// <summary>Number of nodes.</summary>
        public int NodeCount { get; }

        /// <summary>Number of undirected edges.</summary>
        public int EdgeCount { get; }

        /// <summary>Components per node.</summary>
        public int Dimension { get; }

        /// <summary>Layout coordinate dimension, or zero when positions are absent.</summary>
        public int LayoutDimension { get; }

        /// <summary>First endpoint of every undirected edge.</summary>
        public IReadOnlyList<int> EdgeA => edgeAView;

        /// <summary>Second endpoint of every undirected edge.</summary>
        public IReadOnlyList<int> EdgeB => edgeBView;

        /// <summary>Node state vectors in row-major order, <c>node * Dimension + component</c>.</summary>
        public IReadOnlyList<double> NodeStates => nodeStatesView;

        /// <summary>Signed node saturations S_i = sum_d x_i,d.</summary>
        public IReadOnlyList<double> Saturations => saturationsView;

        /// <summary>Dominant component index per node (largest absolute component, ties to lower index).</summary>
        public IReadOnlyList<int> DominantComponents => dominantComponentsView;

        /// <summary>Frozen edge routing costs.</summary>
        public IReadOnlyList<double> EdgeCosts => edgeCostsView;

        /// <summary>Last edge fluxes in <c>edge * Dimension + component</c> order.</summary>
        public IReadOnlyList<double> EdgeFluxes => edgeFluxesView;

        /// <summary>Row-major layout coordinates, length <c>NodeCount * LayoutDimension</c>.</summary>
        public IReadOnlyList<double> LayoutPositions => layoutPositionsView;

        /// <summary>Diagnostics recorded for this snapshot tick.</summary>
        public GraphLatticeDiagnostics Diagnostics { get; }

        internal int[] EdgeAArray => edgeA;
        internal int[] EdgeBArray => edgeB;
        internal double[] NodeStatesArray => nodeStates;
        internal double[] SaturationsArray => saturations;
        internal int[] DominantComponentsArray => dominantComponents;
        internal double[] EdgeCostsArray => edgeCosts;
        internal double[] EdgeFluxesArray => edgeFluxes;
        internal double[] LayoutPositionsArray => layoutPositions;

        /// <summary>Returns a copy of one node's state vector.</summary>
        /// <param name="node">Node index.</param>
        public VecN GetNodeState(int node)
        {
            if (node < 0 || node >= NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            VecN result = new VecN(Dimension);
            int baseIndex = node * Dimension;
            for (int c = 0; c < Dimension; c++) result[c] = nodeStates[baseIndex + c];
            return result;
        }

        /// <summary>Returns the signed saturation of a node.</summary>
        /// <param name="node">Node index.</param>
        public double GetSaturation(int node)
        {
            if (node < 0 || node >= NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            return saturations[node];
        }

        /// <summary>Returns the dominant component index of a node.</summary>
        /// <param name="node">Node index.</param>
        public int GetDominantComponent(int node)
        {
            if (node < 0 || node >= NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            return dominantComponents[node];
        }

        /// <summary>Returns an edge routing cost.</summary>
        /// <param name="edge">Edge index.</param>
        public double GetEdgeCost(int edge)
        {
            if (edge < 0 || edge >= EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            return edgeCosts[edge];
        }

        /// <summary>Returns the last flux on an edge and component.</summary>
        /// <param name="edge">Edge index.</param>
        /// <param name="component">Component index.</param>
        public double GetEdgeFlux(int edge, int component)
        {
            if (edge < 0 || edge >= EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            if (component < 0 || component >= Dimension) throw new ArgumentOutOfRangeException(nameof(component));
            return edgeFluxes[edge * Dimension + component];
        }
    }
}
