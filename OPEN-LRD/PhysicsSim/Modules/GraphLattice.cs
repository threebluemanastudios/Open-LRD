using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>When dynamic routing costs are evaluated within a tick. Costs are always frozen during overflow.</summary>
    public enum GraphLatticeCostTiming
    {
        /// <summary>Update costs from the current accepted state before the wave law runs.</summary>
        PreWave = 0,

        /// <summary>Run the wave with the previous frozen costs, then update costs from the wave-proposed state before overflow.</summary>
        PostWave = 1,
    }

    /// <summary>Configuration options for a graph-lattice system.</summary>
    public sealed class GraphLatticeOptions
    {
        /// <summary>Canonical scalar load component index. Defaults to the last component.</summary>
        public int? CanonicalLoadChannel { get; init; }

        /// <summary>Lower routing-cost clamp, strictly positive. Defaults to 0.1.</summary>
        public double CMin { get; init; } = 0.1;

        /// <summary>Upper routing-cost clamp, at least <see cref="CMin"/>. Defaults to 10.0.</summary>
        public double CMax { get; init; } = 10.0;

        /// <summary>Maximum overflow cascade hops. Defaults to 8.</summary>
        public int MaxCascadeHops { get; init; } = 8;

        /// <summary>When dynamic routing costs are evaluated. Defaults to <see cref="GraphLatticeCostTiming.PreWave"/>.</summary>
        public GraphLatticeCostTiming CostTiming { get; init; } = GraphLatticeCostTiming.PreWave;

        /// <summary>
        /// True (default, confirmed splash behavior): the canonical load component participates in wave flux like
        /// any other component, so redirected overflow re-radiates. False explicitly selects inert ballast.
        /// </summary>
        public bool SplashPropagation { get; init; } = true;

        /// <summary>Signed-load magnitude above which a node counts as active in diagnostics. Defaults to 1e-12.</summary>
        public double ActiveThreshold { get; init; } = 1e-12;

        /// <summary>Optional deterministic noise injection configuration. Defaults to null (no noise).</summary>
        public GraphLatticeNoiseOptions? Noise { get; init; }

        /// <summary>
        /// Optional per-component magnitude bound applied to every non-canonical component before the directional
        /// signed-load clamp. Clamped excess is moved into the canonical load channel, so the signed total load is
        /// conserved exactly. Null (default) keeps the signed-sum-only contract.
        /// </summary>
        public double? ComponentBound { get; init; }

        /// <summary>
        /// Node count at or above which the wave application pass runs on <see cref="System.Threading.Tasks.Parallel"/>.
        /// The per-node update is partition-independent, so results are bit-identical to the serial path. Defaults to 8192.
        /// </summary>
        public int ParallelWaveThreshold { get; init; } = 8192;

        /// <summary>Optional dynamic shortcut-edge injection. Defaults to null (fixed topology).</summary>
        public GraphLatticeRewiringOptions? Rewiring { get; init; }
    }

    /// <summary>Per-step graph-lattice diagnostics.</summary>
    /// <param name="Step">Completed ticks.</param>
    /// <param name="Time">Simulation time.</param>
    /// <param name="TotalLoad">Signed total load sum_i S_i.</param>
    /// <param name="TotalAbsoluteLoad">Absolute load sum_i |S_i|.</param>
    /// <param name="ConservationError">Change in signed total load over the last tick.</param>
    /// <param name="PeakSaturation">Largest |S_i|.</param>
    /// <param name="ActiveCount">Nodes with |S_i| above the active threshold.</param>
    /// <param name="OverflowVolume">Total clamped overflow volume generated in the last tick.</param>
    /// <param name="OverflowRedistributed">Overflow volume accepted by neighbors in the last tick.</param>
    /// <param name="OverflowResidual">Signed unabsorbable residual from the last tick.</param>
    public readonly record struct GraphLatticeDiagnostics(long Step, double Time, double TotalLoad, double TotalAbsoluteLoad,
        double ConservationError, double PeakSaturation, int ActiveCount, double OverflowVolume, double OverflowRedistributed,
        double OverflowResidual);

    /// <summary>
    /// Sparse graph-lattice simulation with per-node component vectors, dynamic edge routing costs, pluggable wave
    /// and routing-cost laws, synchronous double-buffered ticks, and law-independent directional saturation with
    /// capacity-aware overflow redistribution on the canonical load channel.
    /// </summary>
    public sealed class GraphLatticeSystem
    {
        private GraphLatticeTopology topology;
        private readonly HashSet<long> shortcutKeys = new HashSet<long>();
        private readonly int dimension;
        private readonly int canonicalLoadChannel;
        private readonly IWaveLaw waveLaw;
        private readonly IRoutingCostLaw routingCostLaw;
        private readonly GraphLatticeOptions options;
        private OverflowRedistributor redistributor;

        private double[] current;
        private double[] next;
        private double[] edgeCosts;
        private double[] costScratch;
        private double[] edgeWeights;
        private double[] flux;
        private readonly double[] loadsScratch;
        private readonly double[] nodeWeightSums;
        private WaveLawContext waveContext;
        private RoutingCostContext costContext;
        private readonly SeededRandom? nodeNoiseRandom;
        private readonly SeededRandom? edgeNoiseRandom;
        private readonly SeededRandom? rewiringRandom;
        private readonly int[]? noiseComponents;
        private readonly double[]? noiseScratch;
        private readonly double[]? noiseScratch2;
        private bool initialNoiseApplied;

        private long stepCount;
        private double time;
        private double lastConservationError;
        private OverflowStats lastOverflow;

        /// <summary>Creates a graph-lattice system. All node states start at zero.</summary>
        /// <param name="topology">Fixed sparse topology.</param>
        /// <param name="dimension">Components per node, at least 1.</param>
        /// <param name="waveLaw">Wave law.</param>
        /// <param name="routingCostLaw">Routing-cost law.</param>
        /// <param name="options">Optional lattice options.</param>
        public GraphLatticeSystem(GraphLatticeTopology topology, int dimension, IWaveLaw waveLaw, IRoutingCostLaw routingCostLaw,
            GraphLatticeOptions? options = null)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            if (dimension < 1) throw new ArgumentOutOfRangeException(nameof(dimension), "Dimension must be at least 1.");
            this.dimension = dimension;
            this.waveLaw = waveLaw ?? throw new ArgumentNullException(nameof(waveLaw));
            this.routingCostLaw = routingCostLaw ?? throw new ArgumentNullException(nameof(routingCostLaw));
            this.options = options ?? new GraphLatticeOptions();

            if (!double.IsFinite(this.options.CMin) || this.options.CMin <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(options), "CMin must be finite and positive.");
            if (!double.IsFinite(this.options.CMax) || this.options.CMax < this.options.CMin)
                throw new ArgumentOutOfRangeException(nameof(options), "CMax must be finite and at least CMin.");
            if (this.options.MaxCascadeHops < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxCascadeHops must be at least 1.");
            if (!Enum.IsDefined(typeof(GraphLatticeCostTiming), this.options.CostTiming))
                throw new ArgumentOutOfRangeException(nameof(options), "Undefined cost timing.");
            if (!double.IsFinite(this.options.ActiveThreshold) || this.options.ActiveThreshold < 0.0)
                throw new ArgumentOutOfRangeException(nameof(options), "ActiveThreshold must be finite and non-negative.");
            if (this.options.ComponentBound is double componentBound &&
                (!double.IsFinite(componentBound) || componentBound <= 0.0))
                throw new ArgumentOutOfRangeException(nameof(options), "ComponentBound must be finite and positive when set.");
            if (this.options.ParallelWaveThreshold < 0)
                throw new ArgumentOutOfRangeException(nameof(options), "ParallelWaveThreshold must be non-negative.");
            if (this.options.Rewiring is not null)
            {
                this.options.Rewiring.Validate(topology.EdgeCount);
                rewiringRandom = new SeededRandom(this.options.Rewiring.Seed ^ 0xA5A5A5A5D1B54A32UL);
            }

            canonicalLoadChannel = this.options.CanonicalLoadChannel ?? (dimension - 1);
            if (canonicalLoadChannel < 0 || canonicalLoadChannel >= dimension)
                throw new ArgumentOutOfRangeException(nameof(options), "CanonicalLoadChannel must be within [0, dimension-1].");

            if (waveLaw is IDimensionValidatedLaw waveValidation) waveValidation.ValidateDimension(dimension);
            if (routingCostLaw is IDimensionValidatedLaw costValidation) costValidation.ValidateDimension(dimension);
            if (this.options.Noise is not null)
            {
                this.options.Noise.Validate(dimension);
                nodeNoiseRandom = new SeededRandom(this.options.Noise.Seed ^ 0x9E3779B97F4A7C15UL);
                edgeNoiseRandom = new SeededRandom(this.options.Noise.Seed ^ 0xD1B54A32D192ED03UL);
                noiseComponents = this.options.Noise.NodeState.Components is { Count: > 0 }
                    ? this.options.Noise.NodeState.Components.Distinct().OrderBy(value => value).ToArray()
                    : null;
                noiseScratch = new double[topology.NodeCount];
                noiseScratch2 = new double[topology.NodeCount];
            }

            int nodeCount = topology.NodeCount;
            int edgeCount = topology.EdgeCount;
            current = new double[nodeCount * dimension];
            next = new double[nodeCount * dimension];
            edgeCosts = new double[edgeCount];
            costScratch = new double[edgeCount];
            edgeWeights = new double[edgeCount];
            flux = new double[edgeCount * dimension];
            loadsScratch = new double[nodeCount];
            nodeWeightSums = new double[nodeCount];

            redistributor = new OverflowRedistributor(topology, dimension, canonicalLoadChannel, this.options.MaxCascadeHops,
                this.options.ComponentBound);
            waveContext = new WaveLawContext(nodeCount, dimension, edgeCount, current, topology.EdgeAArray,
                topology.EdgeBArray, edgeWeights);
            costContext = new RoutingCostContext(nodeCount, edgeCount, dimension, topology.EdgeAArray,
                topology.EdgeBArray, loadsScratch, edgeCosts, costScratch, this.options.CMin, this.options.CMax);

            double initialCost = Math.Clamp(1.0, this.options.CMin, this.options.CMax);
            Array.Fill(edgeCosts, initialCost);
            UpdateCosts(current, 0.0, 0, 0.0, applyEdgeNoise: false);
            RecomputeEdgeWeights();
        }

        /// <summary>Components per node.</summary>
        public int Dimension => dimension;

        /// <summary>Canonical scalar load component index.</summary>
        public int CanonicalLoadChannel => canonicalLoadChannel;

        /// <summary>Wave law.</summary>
        public IWaveLaw WaveLaw => waveLaw;

        /// <summary>Routing-cost law.</summary>
        public IRoutingCostLaw RoutingCostLaw => routingCostLaw;

        /// <summary>Resolved options.</summary>
        public GraphLatticeOptions Options => options;

        /// <summary>
        /// The active topology. This equals the base topology unless <see cref="GraphLatticeOptions.Rewiring"/>
        /// added shortcut edges.
        /// </summary>
        public GraphLatticeTopology Topology => topology;

        /// <summary>Number of dynamic shortcut edges currently present (zero when rewiring is disabled).</summary>
        public int ShortcutEdgeCount => shortcutKeys.Count;

        /// <summary>True when the edge index is a dynamically added shortcut edge.</summary>
        /// <param name="edge">Edge index.</param>
        public bool IsShortcutEdge(int edge)
        {
            if (edge < 0 || edge >= topology.EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            long key = ((long)topology.EdgeA[edge] << 32) | (uint)topology.EdgeB[edge];
            return shortcutKeys.Contains(key);
        }

        /// <summary>Completed ticks.</summary>
        public long StepCount => stepCount;

        /// <summary>Current simulation time.</summary>
        public double Time => time;

        /// <summary>Returns a copy of one node's state vector.</summary>
        /// <param name="node">Node index.</param>
        public VecN GetNodeState(int node)
        {
            if (node < 0 || node >= topology.NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            VecN result = new VecN(dimension);
            int baseIndex = node * dimension;
            for (int c = 0; c < dimension; c++) result[c] = current[baseIndex + c];
            return result;
        }

        /// <summary>Sets one node's state vector. The signed load must stay inside [-1, 1].</summary>
        /// <param name="node">Node index.</param>
        /// <param name="state">State vector matching the lattice dimension.</param>
        public void SetNodeState(int node, VecN state)
        {
            if (node < 0 || node >= topology.NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            if (state is null) throw new ArgumentNullException(nameof(state));
            if (state.Dimension != dimension)
                throw new ArgumentException($"State vector must have dimension {dimension}.", nameof(state));
            double load = 0.0;
            for (int c = 0; c < dimension; c++)
            {
                double value = state[c];
                if (!double.IsFinite(value))
                    throw new ArgumentException("State vector must be finite.", nameof(state));
                load += value;
            }
            if (!double.IsFinite(load) || load < -1.0 || load > 1.0)
                throw new ArgumentOutOfRangeException(nameof(state), "Signed node load must stay inside [-1, 1].");
            int baseIndex = node * dimension;
            for (int c = 0; c < dimension; c++) current[baseIndex + c] = state[c];
        }

        /// <summary>Returns the signed load sum_i sum_d x_i,d of one node.</summary>
        /// <param name="node">Node index.</param>
        public double GetSignedLoad(int node)
        {
            if (node < 0 || node >= topology.NodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            double load = 0.0;
            int baseIndex = node * dimension;
            for (int c = 0; c < dimension; c++) load += current[baseIndex + c];
            return load;
        }

        /// <summary>Returns the current frozen cost of an edge.</summary>
        /// <param name="edge">Edge index.</param>
        public double GetEdgeCost(int edge)
        {
            if (edge < 0 || edge >= topology.EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            return edgeCosts[edge];
        }

        /// <summary>Returns the dispersion weight of an edge from the most recent weight computation.</summary>
        /// <param name="edge">Edge index.</param>
        public double GetEdgeWeight(int edge)
        {
            if (edge < 0 || edge >= topology.EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            return edgeWeights[edge];
        }

        /// <summary>Returns the most recently computed wave flux on an edge component.</summary>
        /// <param name="edge">Edge index.</param>
        /// <param name="component">Component index.</param>
        public double GetLastEdgeFlux(int edge, int component)
        {
            if (edge < 0 || edge >= topology.EdgeCount) throw new ArgumentOutOfRangeException(nameof(edge));
            if (component < 0 || component >= dimension) throw new ArgumentOutOfRangeException(nameof(component));
            return flux[edge * dimension + component];
        }

        /// <summary>Returns diagnostics at the current state.</summary>
        public GraphLatticeDiagnostics Diagnostics()
        {
            double totalLoad = 0.0;
            double totalAbs = 0.0;
            double peak = 0.0;
            int active = 0;
            int nodeCount = topology.NodeCount;
            for (int node = 0; node < nodeCount; node++)
            {
                int baseIndex = node * dimension;
                double load = 0.0;
                for (int c = 0; c < dimension; c++) load += current[baseIndex + c];
                double absLoad = Math.Abs(load);
                totalLoad += load;
                totalAbs += absLoad;
                if (absLoad > peak) peak = absLoad;
                if (absLoad > options.ActiveThreshold) active++;
            }
            return new GraphLatticeDiagnostics(stepCount, time, totalLoad, totalAbs, lastConservationError, peak, active,
                lastOverflow.OverflowVolume, lastOverflow.RedistributedVolume, lastOverflow.ResidualLoad);
        }

        /// <summary>Advances the lattice by one synchronous double-buffered tick.</summary>
        /// <param name="dt">Time step, finite and positive.</param>
        public void Step(double dt)
        {
            if (!double.IsFinite(dt) || dt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(dt), "Time step must be finite and positive.");
            Advance(dt, time + dt);
        }

        /// <summary>
        /// Runs <paramref name="steps"/> ticks and records diagnostics at tick 0, every
        /// <paramref name="diagnosticsEvery"/> ticks, and at the end.
        /// </summary>
        /// <param name="dt">Time step, finite and positive.</param>
        /// <param name="steps">Number of steps, non-negative.</param>
        /// <param name="diagnosticsEvery">Recording interval, positive.</param>
        /// <returns>Diagnostics in step order.</returns>
        public List<GraphLatticeDiagnostics> Simulate(double dt, int steps, int diagnosticsEvery)
        {
            return Simulate(dt, steps, diagnosticsEvery, null);
        }

        /// <summary>
        /// Runs <paramref name="steps"/> ticks with an optional per-tick observer called after each completed step.
        /// Useful for streaming snapshots without changing solver state through the observer contract.
        /// </summary>
        /// <param name="dt">Time step, finite and positive.</param>
        /// <param name="steps">Number of steps, non-negative.</param>
        /// <param name="diagnosticsEvery">Recording interval, positive.</param>
        /// <param name="onStepCompleted">Optional callback receiving the system and completed step count.</param>
        /// <returns>Diagnostics in step order.</returns>
        public List<GraphLatticeDiagnostics> Simulate(double dt, int steps, int diagnosticsEvery,
            Action<GraphLatticeSystem, long>? onStepCompleted)
        {
            if (!double.IsFinite(dt) || dt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(dt), "Time step must be finite and positive.");
            if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
            if (diagnosticsEvery <= 0) throw new ArgumentOutOfRangeException(nameof(diagnosticsEvery));
            List<GraphLatticeDiagnostics> record = new List<GraphLatticeDiagnostics> { Diagnostics() };
            FixedStepLoop.Run(dt, steps, (index, startTime) =>
            {
                Advance(dt, startTime + dt);
                int completed = index + 1;
                onStepCompleted?.Invoke(this, completed);
                if (completed % diagnosticsEvery == 0 || completed == steps) record.Add(Diagnostics());
            });
            return record;
        }

        /// <summary>Creates an immutable snapshot of the current state, costs, fluxes, and diagnostics.</summary>
        /// <param name="seed">Run seed recorded in the snapshot header.</param>
        /// <returns>The snapshot contract.</returns>
        public GraphLatticeSnapshot CreateSnapshot(ulong seed)
        {
            int nodeCount = topology.NodeCount;
            int edgeCount = topology.EdgeCount;
            double[] nodeStates = (double[])current.Clone();
            double[] saturations = new double[nodeCount];
            int[] dominant = new int[nodeCount];
            for (int node = 0; node < nodeCount; node++)
            {
                int baseIndex = node * dimension;
                double sum = 0.0;
                double bestMagnitude = -1.0;
                int bestComponent = 0;
                for (int c = 0; c < dimension; c++)
                {
                    double value = current[baseIndex + c];
                    sum += value;
                    double magnitude = Math.Abs(value);
                    if (magnitude > bestMagnitude)
                    {
                        bestMagnitude = magnitude;
                        bestComponent = c;
                    }
                }
                saturations[node] = sum;
                dominant[node] = bestComponent;
            }
            int[] edgeA = new int[edgeCount];
            int[] edgeB = new int[edgeCount];
            Array.Copy(topology.EdgeAArray, edgeA, edgeCount);
            Array.Copy(topology.EdgeBArray, edgeB, edgeCount);
            int layoutDimension = topology.LayoutDimension;
            double[] layoutPositions = layoutDimension > 0
                ? (double[])topology.LayoutPositionArray.Clone()
                : Array.Empty<double>();
            return new GraphLatticeSnapshot(stepCount, time, seed, dimension, edgeCount, nodeStates, saturations, dominant,
                edgeA, edgeB, (double[])edgeCosts.Clone(), (double[])flux.Clone(), layoutDimension, layoutPositions,
                Diagnostics());
        }

        private void Advance(double dt, double endTime)
        {
            ApplyNodeNoiseBeforeTick();
            double previousTotal = RawTotalLoad(current);
            if (options.CostTiming == GraphLatticeCostTiming.PreWave)
            {
                UpdateCosts(current, dt, stepCount, time);
                RecomputeEdgeWeights();
                ProposeWave(dt);
                lastOverflow = redistributor.Redistribute(next, edgeCosts);
            }
            else
            {
                RecomputeEdgeWeights();
                ProposeWave(dt);
                UpdateCosts(next, dt, stepCount, time);
                lastOverflow = redistributor.Redistribute(next, edgeCosts);
            }

            (current, next) = (next, current);
            stepCount++;
            time = endTime;
            lastConservationError = RawTotalLoad(current) - previousTotal;
            MaybeRewire();
        }

        private void ProposeWave(double dt)
        {
            waveContext.State = current;
            waveContext.Dt = dt;
            waveContext.Time = time;
            waveContext.Step = stepCount;
            Array.Clear(flux, 0, flux.Length);
            waveLaw.ComputeFlux(waveContext, flux);
            for (int i = 0; i < flux.Length; i++)
            {
                if (!double.IsFinite(flux[i]))
                    throw new SimulationException($"Wave law '{waveLaw.Name}' produced a non-finite edge flux at index {i}.");
            }

            // Per-node delta application: each node sums its incident edge fluxes in CSR order and writes only its
            // own slots, so the pass is partition-independent and bit-identical whether run serially or in parallel.
            int nodeCount = topology.NodeCount;
            int[] edgeA = topology.EdgeAArray;
            int[] offsets = topology.OffsetsArray;
            int[] neighbors = topology.NeighborsArray;
            int[] adjacencyEdges = topology.AdjacencyEdgesArray;
            bool splash = options.SplashPropagation;
            void ApplyNodeDelta(int node)
            {
                int baseIndex = node * dimension;
                int start = offsets[node], end = offsets[node + 1];
                for (int c = 0; c < dimension; c++)
                {
                    if (!splash && c == canonicalLoadChannel)
                    {
                        next[baseIndex + c] = current[baseIndex + c];
                        continue;
                    }
                    double sum = current[baseIndex + c];
                    for (int p = start; p < end; p++)
                    {
                        int edge = adjacencyEdges[p];
                        double transfer = flux[edge * dimension + c];
                        sum += edgeA[edge] == node ? -transfer : transfer;
                    }
                    next[baseIndex + c] = sum;
                }
            }
            if (nodeCount >= options.ParallelWaveThreshold && nodeCount > 1)
                Parallel.For(0, nodeCount, ApplyNodeDelta);
            else
                for (int node = 0; node < nodeCount; node++) ApplyNodeDelta(node);
        }

        private void MaybeRewire()
        {
            if (options.Rewiring is not GraphLatticeRewiringOptions rewiring || rewiringRandom is null) return;
            if (stepCount % rewiring.Every != 0) return;
            int remaining = rewiring.MaxAddedEdges - shortcutKeys.Count;
            if (remaining <= 0) return;
            int toAdd = Math.Min(rewiring.AddPerPass, remaining);
            int nodeCount = topology.NodeCount;
            HashSet<long> existing = new HashSet<long>(topology.EdgeCount);
            for (int e = 0; e < topology.EdgeCount; e++)
                existing.Add(((long)topology.EdgeA[e] << 32) | (uint)topology.EdgeB[e]);
            List<GraphLatticeEdge> added = new List<GraphLatticeEdge>(toAdd);
            for (int i = 0; i < toAdd; i++)
            {
                int a = (int)(rewiringRandom.NextUInt64() % (ulong)nodeCount);
                int b = (int)(rewiringRandom.NextUInt64() % (ulong)nodeCount);
                if (a == b) continue;
                if (a > b) (a, b) = (b, a);
                if (!existing.Add(((long)a << 32) | (uint)b)) continue;
                added.Add(new GraphLatticeEdge(a, b, rewiring.ShortcutWeight));
            }
            if (added.Count > 0) ApplyRewiring(added);
        }

        private void ApplyRewiring(List<GraphLatticeEdge> added)
        {
            int nodeCount = topology.NodeCount;
            List<GraphLatticeEdge> all = new List<GraphLatticeEdge>(topology.EdgeCount + added.Count);
            Dictionary<long, double> costByKey = new Dictionary<long, double>(topology.EdgeCount);
            for (int e = 0; e < topology.EdgeCount; e++)
            {
                int a = topology.EdgeA[e], b = topology.EdgeB[e];
                all.Add(new GraphLatticeEdge(a, b, topology.BaseWeights[e]));
                costByKey[((long)a << 32) | (uint)b] = edgeCosts[e];
            }
            foreach (GraphLatticeEdge edge in added)
            {
                all.Add(edge);
                int lo = Math.Min(edge.A, edge.B), hi = Math.Max(edge.A, edge.B);
                shortcutKeys.Add(((long)lo << 32) | (uint)hi);
            }
            GraphLatticeTopology nextTopology = new GraphLatticeTopology(nodeCount, all);
            int newEdgeCount = nextTopology.EdgeCount;

            double[] newCosts = new double[newEdgeCount];
            double[] newScratch = new double[newEdgeCount];
            double[] newWeights = new double[newEdgeCount];
            double[] newFlux = new double[newEdgeCount * dimension];
            double initialCost = Math.Clamp(1.0, options.CMin, options.CMax);
            for (int e = 0; e < newEdgeCount; e++)
            {
                long key = ((long)nextTopology.EdgeA[e] << 32) | (uint)nextTopology.EdgeB[e];
                newCosts[e] = costByKey.TryGetValue(key, out double oldCost) ? oldCost : initialCost;
            }

            topology = nextTopology;
            edgeCosts = newCosts;
            costScratch = newScratch;
            edgeWeights = newWeights;
            flux = newFlux;
            redistributor = new OverflowRedistributor(nextTopology, dimension, canonicalLoadChannel, options.MaxCascadeHops,
                options.ComponentBound);
            waveContext = new WaveLawContext(nodeCount, dimension, newEdgeCount, current, nextTopology.EdgeAArray,
                nextTopology.EdgeBArray, edgeWeights);
            costContext = new RoutingCostContext(nodeCount, newEdgeCount, dimension, nextTopology.EdgeAArray,
                nextTopology.EdgeBArray, loadsScratch, edgeCosts, costScratch, options.CMin, options.CMax);
        }

        private void UpdateCosts(double[] state, double dt, long step, double timeNow, bool applyEdgeNoise = true)
        {
            int nodeCount = topology.NodeCount;
            for (int node = 0; node < nodeCount; node++)
            {
                int baseIndex = node * dimension;
                double load = 0.0;
                for (int c = 0; c < dimension; c++) load += state[baseIndex + c];
                if (!double.IsFinite(load))
                    throw new SimulationException($"Node {node} has a non-finite load during routing-cost update.");
                loadsScratch[node] = Math.Clamp(load, -1.0, 1.0);
            }
            costContext.Prepare(state, step, timeNow, dt);
            Array.Clear(costScratch, 0, costScratch.Length);
            routingCostLaw.UpdateCosts(costContext, dt);
            for (int e = 0; e < costScratch.Length; e++)
            {
                double cost = costScratch[e];
                if (!double.IsFinite(cost))
                    throw new SimulationException($"Routing-cost law '{routingCostLaw.Name}' produced a non-finite cost at edge {e}.");
                if (cost < options.CMin) cost = options.CMin;
                else if (cost > options.CMax) cost = options.CMax;
                edgeCosts[e] = cost;
            }
            if (applyEdgeNoise) ApplyEdgeNoise(step);
        }

        private void ApplyNodeNoiseBeforeTick()
        {
            if (options.Noise is null || noiseScratch is null) return;
            GraphLatticeNoiseOptions noise = options.Noise;
            GraphLatticeNodeStateNoiseOptions nodeNoise = noise.NodeState;
            bool includesInitial = nodeNoise.Mode is GraphLatticeNodeNoiseMode.Initial or GraphLatticeNodeNoiseMode.InitialAndPerStep;
            if (includesInitial && !initialNoiseApplied)
            {
                initialNoiseApplied = true;
                double scale = NoiseScheduleScale(0);
                if (scale > 0.0 && nodeNoise.Amplitude > 0.0) ApplyNodeNoiseStep(noise, scale);
            }
            bool includesPerStep = nodeNoise.Mode is GraphLatticeNodeNoiseMode.PerStep or GraphLatticeNodeNoiseMode.InitialAndPerStep;
            if (includesPerStep && stepCount % nodeNoise.Every == 0)
            {
                double scale = NoiseScheduleScale(stepCount);
                if (scale > 0.0 && nodeNoise.Amplitude > 0.0) ApplyNodeNoiseStep(noise, scale);
            }
        }

        private double NoiseScheduleScale(long tickIndex)
        {
            if (options.Noise is null) return 0.0;
            if (tickIndex < options.Noise.WarmupSteps) return 0.0;
            if (options.Noise.RampSteps <= 0) return 1.0;
            double progress = (tickIndex - options.Noise.WarmupSteps + 1) / (double)options.Noise.RampSteps;
            return Math.Clamp(progress, 0.0, 1.0);
        }

        private void ApplyNodeNoiseStep(GraphLatticeNoiseOptions noise, double scheduleScale)
        {
            GraphLatticeNodeStateNoiseOptions nodeNoise = noise.NodeState;
            double amplitude = nodeNoise.Amplitude * scheduleScale;
            if (noiseComponents is null)
            {
                for (int component = 0; component < dimension; component++)
                    ApplyNodeComponentNoise(noise, nodeNoise, component, amplitude);
            }
            else
            {
                foreach (int component in noiseComponents)
                    ApplyNodeComponentNoise(noise, nodeNoise, component, amplitude);
            }
            if (nodeNoise.ClampLoad)
            {
                for (int node = 0; node < topology.NodeCount; node++)
                {
                    int baseIndex = node * dimension;
                    double load = 0.0;
                    for (int c = 0; c < dimension; c++) load += current[baseIndex + c];
                    if (load > 1.0) current[baseIndex + canonicalLoadChannel] -= load - 1.0;
                    else if (load < -1.0) current[baseIndex + canonicalLoadChannel] -= load + 1.0;
                }
            }
        }

        private void ApplyNodeComponentNoise(GraphLatticeNoiseOptions noise, GraphLatticeNodeStateNoiseOptions nodeNoise,
            int component, double amplitude)
        {
            int count = topology.NodeCount;
            double[] field = noiseScratch!;
            for (int node = 0; node < count; node++)
                field[node] = SampleNoise(nodeNoise.Distribution, nodeNoiseRandom!);
            if (noise.SpatialCorrelation.Enabled)
                SmoothSpatialField(field, noise.SpatialCorrelation.CorrelationLength, nodeNoise.Distribution);
            for (int node = 0; node < count; node++)
                current[node * dimension + component] += amplitude * field[node];
        }

        private void ApplyEdgeNoise(long tickIndex)
        {
            if (options.Noise is null || edgeNoiseRandom is null || noiseScratch is null) return;
            GraphLatticeEdgeCostNoiseOptions edgeNoise = options.Noise.EdgeCost;
            if (!edgeNoise.Enabled || edgeNoise.Amplitude <= 0.0) return;
            if (tickIndex % edgeNoise.Every != 0) return;
            double scheduleScale = NoiseScheduleScale(tickIndex);
            if (scheduleScale <= 0.0) return;
            double amplitude = edgeNoise.Amplitude * scheduleScale;
            int edgeCount = topology.EdgeCount;
            int[] edgeA = topology.EdgeAArray;
            int[] edgeB = topology.EdgeBArray;
            if (options.Noise.SpatialCorrelation.Enabled)
            {
                int nodeCount = topology.NodeCount;
                for (int node = 0; node < nodeCount; node++)
                    noiseScratch[node] = SampleNoise(edgeNoise.Distribution, edgeNoiseRandom);
                SmoothSpatialField(noiseScratch, options.Noise.SpatialCorrelation.CorrelationLength, edgeNoise.Distribution);
                for (int edge = 0; edge < edgeCount; edge++)
                {
                    double value = 0.5 * (noiseScratch[edgeA[edge]] + noiseScratch[edgeB[edge]]);
                    ApplyEdgePerturbation(edge, value, amplitude, edgeNoise.Multiplicative);
                }
            }
            else
            {
                for (int edge = 0; edge < edgeCount; edge++)
                {
                    double value = SampleNoise(edgeNoise.Distribution, edgeNoiseRandom);
                    ApplyEdgePerturbation(edge, value, amplitude, edgeNoise.Multiplicative);
                }
            }
        }

        private void ApplyEdgePerturbation(int edge, double sample, double amplitude, bool multiplicative)
        {
            double cost = edgeCosts[edge];
            double perturbed = multiplicative ? cost * (1.0 + amplitude * sample) : cost + amplitude * sample;
            if (!double.IsFinite(perturbed))
                throw new SimulationException($"Noise injection produced a non-finite cost at edge {edge}.");
            if (perturbed < options.CMin) perturbed = options.CMin;
            else if (perturbed > options.CMax) perturbed = options.CMax;
            edgeCosts[edge] = perturbed;
        }

        private void SmoothSpatialField(double[] field, double correlationLength, GraphLatticeNoiseDistribution distribution)
        {
            int count = field.Length;
            int passes = (int)Math.Round(correlationLength * correlationLength);
            if (passes < 1) passes = 1;
            if (passes > 500) passes = 500;
            double[] next = noiseScratch2!;
            int[] offsets = topology.OffsetsArray;
            int[] neighbors = topology.NeighborsArray;
            int[] adjacencyEdges = topology.AdjacencyEdgesArray;
            double[] baseWeights = topology.BaseWeightArray;
            for (int pass = 0; pass < passes; pass++)
            {
                for (int node = 0; node < count; node++)
                {
                    int start = offsets[node], end = offsets[node + 1];
                    if (start == end)
                    {
                        next[node] = field[node];
                        continue;
                    }
                    double weightedSum = 0.0, weightSum = 0.0;
                    for (int position = start; position < end; position++)
                    {
                        double weight = baseWeights[adjacencyEdges[position]];
                        weightedSum += weight * field[neighbors[position]];
                        weightSum += weight;
                    }
                    double average = weightSum > 0.0 ? weightedSum / weightSum : field[node];
                    next[node] = field[node] + 0.25 * (average - field[node]);
                }
                Array.Copy(next, field, count);
            }
            double mean = 0.0;
            for (int i = 0; i < count; i++) mean += field[i];
            mean /= count;
            for (int i = 0; i < count; i++) field[i] -= mean;
            double scale;
            if (distribution == GraphLatticeNoiseDistribution.Gaussian)
            {
                double sumSquares = 0.0;
                for (int i = 0; i < count; i++) sumSquares += field[i] * field[i];
                double std = Math.Sqrt(sumSquares / count);
                scale = std > 1e-15 ? 1.0 / std : 0.0;
            }
            else
            {
                double maxAbs = 0.0;
                for (int i = 0; i < count; i++) maxAbs = Math.Max(maxAbs, Math.Abs(field[i]));
                scale = maxAbs > 1e-15 ? 1.0 / maxAbs : 0.0;
            }
            for (int i = 0; i < count; i++) field[i] *= scale;
        }

        private static double SampleNoise(GraphLatticeNoiseDistribution distribution, SeededRandom random)
        {
            if (distribution == GraphLatticeNoiseDistribution.Gaussian)
            {
                double u1 = 1.0 - random.NextDouble();
                double u2 = random.NextDouble();
                return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            }
            return 2.0 * random.NextDouble() - 1.0;
        }

        private void RecomputeEdgeWeights()
        {
            int nodeCount = topology.NodeCount;
            int edgeCount = topology.EdgeCount;
            Array.Clear(nodeWeightSums, 0, nodeCount);
            int[] edgeA = topology.EdgeAArray;
            int[] edgeB = topology.EdgeBArray;
            double[] baseWeights = topology.BaseWeightArray;
            for (int e = 0; e < edgeCount; e++)
            {
                double cost = edgeCosts[e];
                double weight = baseWeights[e] / (cost * cost);
                edgeWeights[e] = weight;
                nodeWeightSums[edgeA[e]] += weight;
                nodeWeightSums[edgeB[e]] += weight;
            }
            double maximum = 0.0;
            for (int i = 0; i < nodeCount; i++) maximum = Math.Max(maximum, nodeWeightSums[i]);
            if (maximum > 0.0)
            {
                for (int e = 0; e < edgeCount; e++) edgeWeights[e] /= maximum;
            }
            else
            {
                Array.Clear(edgeWeights, 0, edgeCount);
            }
        }

        private double RawTotalLoad(double[] state)
        {
            double total = 0.0;
            for (int i = 0; i < state.Length; i++) total += state[i];
            return total;
        }
    }
}
