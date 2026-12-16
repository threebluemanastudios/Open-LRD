using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>Configuration for the graph-lattice emergence analyzer and conservative classification.</summary>
    public sealed class GraphLatticeEmergenceOptions
    {
        /// <summary>Named experiment profile. Defaults to "noise-mesh-emergence".</summary>
        public string Profile { get; set; } = "noise-mesh-emergence";

        /// <summary>Absolute saturation threshold for active cluster membership. Defaults to 0.25.</summary>
        public double ClusterThreshold { get; set; } = 0.25;

        /// <summary>Minimum node count of a qualifying cluster. Defaults to 3.</summary>
        public int ClusterMinSize { get; set; } = 3;

        /// <summary>Consecutive steps a qualifying cluster must persist. Defaults to 5.</summary>
        public int ClusterPersistenceSteps { get; set; } = 5;

        /// <summary>Minimum centroid speed for a traveling front, layout units per time. Defaults to 0.02.</summary>
        public double FrontSpeedThreshold { get; set; } = 0.02;

        /// <summary>Minimum directional coherence of centroid motion, in [0, 1]. Defaults to 0.5.</summary>
        public double FrontDirectionalityThreshold { get; set; } = 0.5;

        /// <summary>Consecutive steps above speed threshold required for a persistent front. Defaults to 4.</summary>
        public int FrontPersistenceSteps { get; set; } = 4;

        /// <summary>Minimum fraction of non-DC spectral power in the dominant period pair. Defaults to 0.5.</summary>
        public double CycleMinSpectralFraction { get; set; } = 0.5;

        /// <summary>Minimum normalized autocorrelation at the dominant period, in [0, 1]. Defaults to 0.4.</summary>
        public double CycleMinAutocorrelation { get; set; } = 0.4;

        /// <summary>Minimum dominant period in steps. Defaults to 4.</summary>
        public int CycleMinPeriodSteps { get; set; } = 4;

        /// <summary>Minimum observed cycles in the run window. Defaults to 2.</summary>
        public double CycleMinCycles { get; set; } = 2.0;

        /// <summary>Number of initial steps used to estimate the noise baseline. Defaults to 10.</summary>
        public int BaselineSteps { get; set; } = 10;

        /// <summary>Early precursor threshold in baseline standard deviations. Defaults to 2.</summary>
        public double PrecursorSigma { get; set; } = 2.0;

        /// <summary>Early precursor threshold as a fraction of the maximum order-parameter rise. Defaults to 0.2.</summary>
        public double PrecursorFraction { get; set; } = 0.2;

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Profile))
                throw new ArgumentException("Emergence profile must be non-empty.", nameof(Profile));
            if (Profile is not ("noise-mesh-emergence" or "wavefront-runner" or "cycle-formation" or "stable-structure-formation"))
                throw new ArgumentException("Unknown emergence profile '" + Profile + "'.", nameof(Profile));
            if (!double.IsFinite(ClusterThreshold) || ClusterThreshold < 0.0)
                throw new ArgumentOutOfRangeException(nameof(ClusterThreshold));
            if (ClusterMinSize < 1) throw new ArgumentOutOfRangeException(nameof(ClusterMinSize));
            if (ClusterPersistenceSteps < 1) throw new ArgumentOutOfRangeException(nameof(ClusterPersistenceSteps));
            if (!double.IsFinite(FrontSpeedThreshold) || FrontSpeedThreshold < 0.0)
                throw new ArgumentOutOfRangeException(nameof(FrontSpeedThreshold));
            if (!double.IsFinite(FrontDirectionalityThreshold) || FrontDirectionalityThreshold < 0.0 || FrontDirectionalityThreshold > 1.0)
                throw new ArgumentOutOfRangeException(nameof(FrontDirectionalityThreshold));
            if (FrontPersistenceSteps < 1) throw new ArgumentOutOfRangeException(nameof(FrontPersistenceSteps));
            if (!double.IsFinite(CycleMinSpectralFraction) || CycleMinSpectralFraction < 0.0 || CycleMinSpectralFraction > 1.0)
                throw new ArgumentOutOfRangeException(nameof(CycleMinSpectralFraction));
            if (!double.IsFinite(CycleMinAutocorrelation) || CycleMinAutocorrelation < 0.0 || CycleMinAutocorrelation > 1.0)
                throw new ArgumentOutOfRangeException(nameof(CycleMinAutocorrelation));
            if (CycleMinPeriodSteps < 2) throw new ArgumentOutOfRangeException(nameof(CycleMinPeriodSteps));
            if (!double.IsFinite(CycleMinCycles) || CycleMinCycles < 1.0)
                throw new ArgumentOutOfRangeException(nameof(CycleMinCycles));
            if (BaselineSteps < 2) throw new ArgumentOutOfRangeException(nameof(BaselineSteps));
            if (!double.IsFinite(PrecursorSigma) || PrecursorSigma < 0.0)
                throw new ArgumentOutOfRangeException(nameof(PrecursorSigma));
            if (!double.IsFinite(PrecursorFraction) || PrecursorFraction < 0.0 || PrecursorFraction >= 1.0)
                throw new ArgumentOutOfRangeException(nameof(PrecursorFraction));
        }

        internal string CanonicalDescription()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder builder = new StringBuilder();
            builder.Append("profile=").Append(Profile);
            builder.Append(";clusterThreshold=").Append(ClusterThreshold.ToString("R", inv));
            builder.Append(";clusterMinSize=").Append(ClusterMinSize.ToString(inv));
            builder.Append(";clusterPersistenceSteps=").Append(ClusterPersistenceSteps.ToString(inv));
            builder.Append(";frontSpeedThreshold=").Append(FrontSpeedThreshold.ToString("R", inv));
            builder.Append(";frontDirectionalityThreshold=").Append(FrontDirectionalityThreshold.ToString("R", inv));
            builder.Append(";frontPersistenceSteps=").Append(FrontPersistenceSteps.ToString(inv));
            builder.Append(";cycleMinSpectralFraction=").Append(CycleMinSpectralFraction.ToString("R", inv));
            builder.Append(";cycleMinAutocorrelation=").Append(CycleMinAutocorrelation.ToString("R", inv));
            builder.Append(";cycleMinPeriodSteps=").Append(CycleMinPeriodSteps.ToString(inv));
            builder.Append(";cycleMinCycles=").Append(CycleMinCycles.ToString("R", inv));
            builder.Append(";baselineSteps=").Append(BaselineSteps.ToString(inv));
            builder.Append(";precursorSigma=").Append(PrecursorSigma.ToString("R", inv));
            builder.Append(";precursorFraction=").Append(PrecursorFraction.ToString("R", inv));
            return builder.ToString();
        }
    }

    /// <summary>Temporal cycle analysis result for one observable series.</summary>
    public sealed class GraphLatticeCycleMetrics
    {
        internal GraphLatticeCycleMetrics(double dominantFrequency, double dominantPeriodSteps, double dominantPeriodTime,
            double spectralPeakFraction, double autocorrelation, double lifetime, int formationStep, double observedCycles, bool qualifies)
        {
            DominantFrequency = dominantFrequency;
            DominantPeriodSteps = dominantPeriodSteps;
            DominantPeriodTime = dominantPeriodTime;
            SpectralPeakFraction = spectralPeakFraction;
            Autocorrelation = autocorrelation;
            Lifetime = lifetime;
            FormationStep = formationStep;
            ObservedCycles = observedCycles;
            Qualifies = qualifies;
        }

        /// <summary>Dominant frequency in cycles per unit time.</summary>
        public double DominantFrequency { get; }

        /// <summary>Dominant period in sample steps.</summary>
        public double DominantPeriodSteps { get; }

        /// <summary>Dominant period in simulation time.</summary>
        public double DominantPeriodTime { get; }

        /// <summary>Fraction of non-DC spectral power in the dominant harmonic pair, in [0, 1].</summary>
        public double SpectralPeakFraction { get; }

        /// <summary>Normalized autocorrelation at the dominant period, in [0, 1].</summary>
        public double Autocorrelation { get; }

        /// <summary>Observed cyclic lifetime after formation, in simulation time.</summary>
        public double Lifetime { get; }

        /// <summary>First step of established cycling, or 0 for a stationary cyclic signal.</summary>
        public int FormationStep { get; }

        /// <summary>Number of complete cycles observed after formation.</summary>
        public double ObservedCycles { get; }

        /// <summary>True when all conservative cycle criteria pass.</summary>
        public bool Qualifies { get; }
    }

    /// <summary>One per-step emergence trace row.</summary>
    public sealed class GraphLatticeEmergenceTraceRow
    {
        internal GraphLatticeEmergenceTraceRow(long step, double time, double orderParameter, double totalAbsoluteLoad,
            double activeFraction, int clusterCount, double largestClusterFraction, double centroidX, double centroidY,
            double centroidZ, double frontSpeed, double frontWidth)
        {
            Step = step;
            Time = time;
            OrderParameter = orderParameter;
            TotalAbsoluteLoad = totalAbsoluteLoad;
            ActiveFraction = activeFraction;
            ClusterCount = clusterCount;
            LargestClusterFraction = largestClusterFraction;
            CentroidX = centroidX;
            CentroidY = centroidY;
            CentroidZ = centroidZ;
            FrontSpeed = frontSpeed;
            FrontWidth = frontWidth;
        }

        /// <summary>Step index.</summary>
        public long Step { get; }
        /// <summary>Simulation time.</summary>
        public double Time { get; }
        /// <summary>Spatial order parameter at this step.</summary>
        public double OrderParameter { get; }
        /// <summary>Total absolute node load at this step.</summary>
        public double TotalAbsoluteLoad { get; }
        /// <summary>Fraction of nodes active above the cluster threshold.</summary>
        public double ActiveFraction { get; }
        /// <summary>Number of connected active clusters.</summary>
        public int ClusterCount { get; }
        /// <summary>Largest active cluster size divided by node count.</summary>
        public double LargestClusterFraction { get; }
        /// <summary>Active-load-weighted centroid X coordinate.</summary>
        public double CentroidX { get; }
        /// <summary>Active-load-weighted centroid Y coordinate.</summary>
        public double CentroidY { get; }
        /// <summary>Active-load-weighted centroid Z coordinate.</summary>
        public double CentroidZ { get; }
        /// <summary>Centroid displacement speed from the previous active step.</summary>
        public double FrontSpeed { get; }
        /// <summary>RMS active-front width around the centroid.</summary>
        public double FrontWidth { get; }
    }

    /// <summary>Result of emergence analysis: classification, metrics, and per-step trace rows.</summary>
    public sealed class GraphLatticeEmergenceReport
    {
        internal GraphLatticeEmergenceReport(string classification, IReadOnlyList<string> categories,
            GraphLatticeRunMetrics metrics, IReadOnlyList<GraphLatticeEmergenceTraceRow> trace)
        {
            Classification = classification;
            Categories = categories;
            Metrics = metrics;
            Trace = trace;
        }

        /// <summary>Conservative classification label.</summary>
        public string Classification { get; }
        /// <summary>All robust categories that qualified before folding into mixed.</summary>
        public IReadOnlyList<string> Categories { get; }
        /// <summary>Run metrics populated with common and emergence fields.</summary>
        public GraphLatticeRunMetrics Metrics { get; }
        /// <summary>Per-step emergence trace rows.</summary>
        public IReadOnlyList<GraphLatticeEmergenceTraceRow> Trace { get; }
    }

    /// <summary>
    /// Per-step emergence analyzer for clusters, cycles, traveling fronts, and precursor timing. The classifier is
    /// intentionally conservative: a category must clear multiple persistence/coherence criteria, otherwise the
    /// final label is "none".
    /// </summary>
    public sealed class GraphLatticeEmergenceAnalyzer
    {
        private readonly GraphLatticeTopology topology;
        private readonly GraphLatticeEmergenceOptions options;
        private readonly double dt;
        private readonly double[] posX;
        private readonly double[] posY;
        private readonly double[] posZ;
        private readonly double[] absoluteLoads;
        private readonly bool[] active;
        private readonly bool[] visited;
        private readonly int[] queue;
        private readonly List<GraphLatticeEmergenceTraceRow> trace = new List<GraphLatticeEmergenceTraceRow>();

        private int clusterRunSteps;
        private int maxClusterRunSteps;
        private int clusterRunStartStep = -1;
        private int clusterFormationStep = -1;
        private int maxLargestClusterSize;
        private double maxClusterFraction;
        private int frontRunSteps;
        private int maxFrontRunSteps;
        private int frontRunStartStep = -1;
        private int frontFormationStep = -1;
        private double maxFrontSpeed;
        private double frontWidthSum;
        private int activeStepCount;
        private double firstCentroidX, firstCentroidY, firstCentroidZ;
        private double lastCentroidX, lastCentroidY, lastCentroidZ;
        private bool hasPreviousCentroid;
        private bool hasFirstCentroid;
        private double pathLength;
        private double lastCentroidTime;

        /// <summary>Creates an analyzer for one topology/run configuration.</summary>
        /// <param name="topology">Topology used for clustering and layout coordinates.</param>
        /// <param name="dt">Time step used for speeds and lifetimes.</param>
        /// <param name="options">Optional analyzer options.</param>
        public GraphLatticeEmergenceAnalyzer(GraphLatticeTopology topology, double dt, GraphLatticeEmergenceOptions? options = null)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            if (!double.IsFinite(dt) || dt <= 0.0) throw new ArgumentOutOfRangeException(nameof(dt));
            this.options = options ?? new GraphLatticeEmergenceOptions();
            this.options.Validate();
            this.dt = dt;
            int count = topology.NodeCount;
            posX = new double[count];
            posY = new double[count];
            posZ = new double[count];
            if (topology.HasLayoutPositions)
            {
                for (int node = 0; node < count; node++)
                {
                    VecN position = topology.GetLayoutPosition(node);
                    posX[node] = position[0];
                    posY[node] = position.Dimension > 1 ? position[1] : 0.0;
                    posZ[node] = position.Dimension > 2 ? position[2] : 0.0;
                }
            }
            else
            {
                int side = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count)));
                for (int node = 0; node < count; node++)
                {
                    posX[node] = node % side;
                    posY[node] = node / side;
                    posZ[node] = 0.0;
                }
            }
            absoluteLoads = new double[count];
            active = new bool[count];
            visited = new bool[count];
            queue = new int[count];
        }

        /// <summary>Analyzed options.</summary>
        public GraphLatticeEmergenceOptions Options => options;

        /// <summary>Records one per-step observation of the system state.</summary>
        /// <param name="system">Current graph-lattice system.</param>
        /// <param name="step">Completed step index.</param>
        /// <param name="time">Simulation time.</param>
        public void Observe(GraphLatticeSystem system, long step, double time)
        {
            if (system is null) throw new ArgumentNullException(nameof(system));
            if (system.Topology.NodeCount != topology.NodeCount)
                throw new ArgumentException("System topology does not match analyzer topology.", nameof(system));
            int count = topology.NodeCount;
            double sumAbs = 0.0;
            int activeCount = 0;
            double weightSum = 0.0, cx = 0.0, cy = 0.0, cz = 0.0;
            for (int node = 0; node < count; node++)
            {
                double load = Math.Abs(system.GetSignedLoad(node));
                absoluteLoads[node] = load;
                sumAbs += load;
                bool isActive = load >= options.ClusterThreshold;
                active[node] = isActive;
                if (isActive)
                {
                    activeCount++;
                    weightSum += load;
                    cx += load * posX[node];
                    cy += load * posY[node];
                    cz += load * posZ[node];
                }
            }
            double meanAbs = count > 0 ? sumAbs / count : 0.0;
            double deviationSquares = 0.0;
            for (int node = 0; node < count; node++)
            {
                double delta = absoluteLoads[node] - meanAbs;
                deviationSquares += delta * delta;
            }
            double orderParameter = count > 0 ? Math.Sqrt(deviationSquares / count) : 0.0;

            // Cluster over the system's active adjacency so dynamically added shortcut edges participate.
            GraphLatticeTopology activeTopology = system.Topology;
            int[] activeOffsets = activeTopology.OffsetsArray;
            int[] activeNeighbors = activeTopology.NeighborsArray;
            Array.Clear(visited, 0, count);
            int clusterCount = 0;
            int largestClusterSize = 0;
            for (int start = 0; start < count; start++)
            {
                if (!active[start] || visited[start]) continue;
                clusterCount++;
                int head = 0, tail = 0;
                visited[start] = true;
                queue[tail++] = start;
                int size = 0;
                while (head < tail)
                {
                    int node = queue[head++];
                    size++;
                    int offsetStart = activeOffsets[node];
                    int offsetEnd = activeOffsets[node + 1];
                    for (int p = offsetStart; p < offsetEnd; p++)
                    {
                        int neighbor = activeNeighbors[p];
                        if (!active[neighbor] || visited[neighbor]) continue;
                        visited[neighbor] = true;
                        queue[tail++] = neighbor;
                    }
                }
                if (size > largestClusterSize) largestClusterSize = size;
            }
            if (largestClusterSize > maxLargestClusterSize) maxLargestClusterSize = largestClusterSize;
            double largestFraction = count > 0 ? largestClusterSize / (double)count : 0.0;
            if (largestFraction > maxClusterFraction) maxClusterFraction = largestFraction;
            if (largestClusterSize >= options.ClusterMinSize)
            {
                if (clusterRunSteps == 0) clusterRunStartStep = (int)step;
                clusterRunSteps++;
                if (clusterRunSteps > maxClusterRunSteps) maxClusterRunSteps = clusterRunSteps;
                if (clusterRunSteps >= options.ClusterPersistenceSteps && clusterFormationStep < 0)
                    clusterFormationStep = clusterRunStartStep;
            }
            else
            {
                clusterRunSteps = 0;
                clusterRunStartStep = -1;
            }

            double centroidX = 0.0, centroidY = 0.0, centroidZ = 0.0, frontWidth = 0.0, frontSpeed = 0.0;
            if (weightSum > 0.0)
            {
                centroidX = cx / weightSum;
                centroidY = cy / weightSum;
                centroidZ = cz / weightSum;
                double widthSquares = 0.0;
                for (int node = 0; node < count; node++)
                {
                    if (!active[node]) continue;
                    double load = absoluteLoads[node];
                    double dx = posX[node] - centroidX, dy = posY[node] - centroidY, dz = posZ[node] - centroidZ;
                    widthSquares += load * (dx * dx + dy * dy + dz * dz);
                }
                frontWidth = Math.Sqrt(Math.Max(0.0, widthSquares / weightSum));
                if (!hasPreviousCentroid)
                {
                    if (!hasFirstCentroid)
                    {
                        hasFirstCentroid = true;
                        firstCentroidX = centroidX; firstCentroidY = centroidY; firstCentroidZ = centroidZ;
                    }
                    hasPreviousCentroid = true;
                    lastCentroidTime = time;
                }
                else
                {
                    double dx = centroidX - lastCentroidX, dy = centroidY - lastCentroidY, dz = centroidZ - lastCentroidZ;
                    double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    double elapsed = time - lastCentroidTime;
                    if (elapsed <= 0.0) elapsed = dt;
                    frontSpeed = distance / elapsed;
                    pathLength += distance;
                    if (frontSpeed > maxFrontSpeed) maxFrontSpeed = frontSpeed;
                    if (!hasFirstCentroid)
                    {
                        hasFirstCentroid = true;
                        firstCentroidX = centroidX; firstCentroidY = centroidY; firstCentroidZ = centroidZ;
                    }
                    if (frontSpeed >= options.FrontSpeedThreshold)
                    {
                        if (frontRunSteps == 0) frontRunStartStep = (int)step;
                        frontRunSteps++;
                        if (frontRunSteps > maxFrontRunSteps) maxFrontRunSteps = frontRunSteps;
                        if (frontRunSteps >= options.FrontPersistenceSteps && frontFormationStep < 0)
                            frontFormationStep = frontRunStartStep;
                    }
                    else
                    {
                        frontRunSteps = 0;
                        frontRunStartStep = -1;
                    }
                }
                lastCentroidX = centroidX; lastCentroidY = centroidY; lastCentroidZ = centroidZ;
                lastCentroidTime = time;
                frontWidthSum += frontWidth;
                activeStepCount++;
            }
            else
            {
                hasPreviousCentroid = false;
                frontRunSteps = 0;
                frontRunStartStep = -1;
            }

            trace.Add(new GraphLatticeEmergenceTraceRow(step, time, orderParameter, sumAbs,
                count > 0 ? activeCount / (double)count : 0.0, clusterCount, largestFraction,
                centroidX, centroidY, centroidZ, frontSpeed, frontWidth));
        }

        /// <summary>
        /// Finalizes common diagnostics metrics and conservative emergence classification from the accumulated trace.
        /// </summary>
        /// <param name="diagnostics">Recorded run diagnostics.</param>
        /// <param name="diagnosticsSampleDt">Time spacing between diagnostics samples for common temporal spectrum.</param>
        /// <param name="initialAbsLoads">Initial absolute node loads.</param>
        /// <param name="finalSystem">Final system state.</param>
        public GraphLatticeEmergenceReport Finalize(IReadOnlyList<GraphLatticeDiagnostics> diagnostics, double diagnosticsSampleDt,
            IReadOnlyList<double> initialAbsLoads, GraphLatticeSystem finalSystem)
        {
            GraphLatticeRunMetrics metrics = GraphLatticeAnalysis.FromDiagnostics(diagnostics, diagnosticsSampleDt);
            double[] finalAbsLoads = new double[finalSystem.Topology.NodeCount];
            double[] finalField = new double[finalSystem.Topology.NodeCount];
            for (int node = 0; node < finalSystem.Topology.NodeCount; node++)
            {
                finalAbsLoads[node] = Math.Abs(finalSystem.GetSignedLoad(node));
                finalField[node] = finalSystem.GetNodeState(node)[0];
            }
            metrics.StabilityScore = GraphLatticeAnalysis.ComputeStabilityOverlap(initialAbsLoads, finalAbsLoads);
            metrics.EigenmodeFit = GraphLatticeAnalysis.ComputeEigenmodeFit(finalField);

            double[] orderSeries = new double[trace.Count];
            double[] loadSeries = new double[trace.Count];
            for (int i = 0; i < trace.Count; i++)
            {
                orderSeries[i] = trace[i].OrderParameter;
                loadSeries[i] = trace[i].TotalAbsoluteLoad;
            }
            ComputePrecursorMetrics(metrics, orderSeries);
            GraphLatticeCycleMetrics cycle = AnalyzeCycleSeries(loadSeries, dt, options);
            metrics.DominantPeriod = cycle.DominantPeriodTime;
            metrics.SpectralPeakFraction = cycle.SpectralPeakFraction;
            metrics.CycleCoherence = cycle.Autocorrelation;
            metrics.CycleLifetime = cycle.Lifetime;
            metrics.CycleFormationStep = cycle.Qualifies ? cycle.FormationStep : -1;
            metrics.CycleFormationLeadSteps = LeadSteps(metrics.PrecursorStep, metrics.CycleFormationStep);

            metrics.ActiveClusterCount = trace.Count > 0 ? trace[trace.Count - 1].ClusterCount : 0;
            metrics.LargestClusterFraction = maxClusterFraction;
            metrics.ClusterPersistence = maxClusterRunSteps;
            metrics.LargestClusterLifetime = maxClusterRunSteps * dt;
            metrics.ClusterFormationStep = clusterFormationStep;
            metrics.ClusterFormationLeadSteps = LeadSteps(metrics.PrecursorStep, clusterFormationStep);

            metrics.FrontCentroidSpeed = maxFrontSpeed;
            metrics.FrontPersistence = maxFrontRunSteps;
            metrics.FrontWidth = activeStepCount > 0 ? frontWidthSum / activeStepCount : 0.0;
            metrics.FrontFormationStep = frontFormationStep;
            metrics.FrontFormationLeadSteps = LeadSteps(metrics.PrecursorStep, frontFormationStep);
            double netX = lastCentroidX - firstCentroidX;
            double netY = lastCentroidY - firstCentroidY;
            double netZ = lastCentroidZ - firstCentroidZ;
            double net = Math.Sqrt(netX * netX + netY * netY + netZ * netZ);
            metrics.FrontDirectionality = pathLength > 1e-12 ? Math.Clamp(net / pathLength, 0.0, 1.0) : 0.0;

            List<string> categories = new List<string>();
            bool stable = maxLargestClusterSize >= options.ClusterMinSize && maxClusterRunSteps >= options.ClusterPersistenceSteps;
            bool front = maxFrontRunSteps >= options.FrontPersistenceSteps &&
                maxFrontSpeed >= options.FrontSpeedThreshold &&
                metrics.FrontDirectionality >= options.FrontDirectionalityThreshold;
            bool cyclic = cycle.Qualifies;
            if (stable) categories.Add("stable-structure");
            if (front) categories.Add("traveling-front");
            if (cyclic) categories.Add("cyclic");
            string classification;
            if (categories.Count == 0) classification = "none";
            else if (categories.Count == 1) classification = categories[0];
            else classification = "mixed";
            metrics.EmergenceClassification = classification;
            metrics.Outcome = classification;
            return new GraphLatticeEmergenceReport(classification, categories.AsReadOnly(), metrics, trace.AsReadOnly());
        }

        /// <summary>
        /// Analyzes a real-valued temporal series for conservative cycle behavior using FFT power concentration
        /// and normalized autocorrelation at the dominant period.
        /// </summary>
        /// <param name="series">Sample series.</param>
        /// <param name="dt">Sample time spacing.</param>
        /// <param name="options">Optional analyzer options.</param>
        public static GraphLatticeCycleMetrics AnalyzeCycleSeries(IReadOnlyList<double> series, double dt,
            GraphLatticeEmergenceOptions? options = null)
        {
            if (series is null) throw new ArgumentNullException(nameof(series));
            if (!double.IsFinite(dt) || dt <= 0.0) throw new ArgumentOutOfRangeException(nameof(dt));
            options ??= new GraphLatticeEmergenceOptions();
            options.Validate();
            int n = series.Count;
            if (n < 4) return new GraphLatticeCycleMetrics(0, 0, 0, 0, 0, 0, 0, 0, false);
            double mean = 0.0;
            for (int i = 0; i < n; i++)
            {
                if (!double.IsFinite(series[i])) throw new ArgumentException("Series values must be finite.", nameof(series));
                mean += series[i];
            }
            mean /= n;
            double[] x = new double[n];
            double energy = 0.0;
            double minValue = double.PositiveInfinity, maxValue = double.NegativeInfinity;
            Complex[] input = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                x[i] = series[i] - mean;
                energy += x[i] * x[i];
                if (series[i] < minValue) minValue = series[i];
                if (series[i] > maxValue) maxValue = series[i];
                input[i] = new Complex(x[i], 0.0);
            }
            if (energy <= 1e-24) return new GraphLatticeCycleMetrics(0, 0, 0, 0, 0, 0, 0, 0, false);
            Complex[] spectrum = Fft.Transform(input, false);
            double[] power = new double[n];
            double totalPower = 0.0;
            for (int k = 1; k < n; k++)
            {
                double magnitude = spectrum[k].Magnitude;
                power[k] = magnitude * magnitude;
                totalPower += power[k];
            }
            if (totalPower <= 1e-24) return new GraphLatticeCycleMetrics(0, 0, 0, 0, 0, 0, 0, 0, false);
            double bestPairPower = 0.0;
            int bestK = 0;
            for (int k = 1; k <= n / 2; k++)
            {
                int partner = n - k;
                double pairPower = power[k] + (partner == k ? 0.0 : power[partner]);
                if (pairPower > bestPairPower)
                {
                    bestPairPower = pairPower;
                    bestK = k;
                }
            }
            if (bestK == 0) return new GraphLatticeCycleMetrics(0, 0, 0, 0, 0, 0, 0, 0, false);
            double frequency = bestK / (n * dt);
            double periodSteps = n / (double)bestK;
            double periodTime = periodSteps * dt;
            double peakFraction = bestPairPower / totalPower;
            int lag = Math.Clamp((int)Math.Round(periodSteps), 1, n - 1);
            double correlation = 0.0;
            for (int i = 0; i < n - lag; i++) correlation += x[i] * x[i + lag];
            correlation /= energy;
            correlation = Math.Clamp(correlation, 0.0, 1.0);

            int baselineCount = Math.Min(options.BaselineSteps, Math.Max(2, n / 2));
            double baselineMean = 0.0;
            for (int i = 0; i < baselineCount; i++) baselineMean += x[i];
            baselineMean /= baselineCount;
            double baselineSquares = 0.0;
            for (int i = 0; i < baselineCount; i++)
            {
                double delta = x[i] - baselineMean;
                baselineSquares += delta * delta;
            }
            double baselineStd = Math.Sqrt(baselineSquares / baselineCount);
            double overallStd = Math.Sqrt(energy / n);
            double maxAbs = Math.Max(Math.Abs(maxValue - mean), Math.Abs(minValue - mean));
            int formationStep = 0;
            if (baselineStd < 0.2 * overallStd)
            {
                double threshold = Math.Max(3.0 * baselineStd, 0.05 * maxAbs);
                for (int i = baselineCount; i < n; i++)
                {
                    if (Math.Abs(x[i]) >= threshold)
                    {
                        formationStep = i;
                        break;
                    }
                }
            }
            double lifetime = (n - formationStep) * dt;
            double observedCycles = (n - formationStep) * dt / periodTime;
            bool qualifies = peakFraction >= options.CycleMinSpectralFraction &&
                correlation >= options.CycleMinAutocorrelation &&
                periodSteps >= options.CycleMinPeriodSteps &&
                observedCycles >= options.CycleMinCycles &&
                maxValue - minValue > 1e-12;
            return new GraphLatticeCycleMetrics(frequency, periodSteps, periodTime, peakFraction, correlation,
                lifetime, formationStep, observedCycles, qualifies);
        }

        private void ComputePrecursorMetrics(GraphLatticeRunMetrics metrics, double[] orderSeries)
        {
            int n = orderSeries.Length;
            if (n == 0) return;
            double maxOrder = 0.0;
            for (int i = 0; i < n; i++) if (orderSeries[i] > maxOrder) maxOrder = orderSeries[i];
            metrics.OrderParameterMax = maxOrder;
            int baselineCount = Math.Min(options.BaselineSteps, Math.Max(2, n / 2));
            double baselineMean = 0.0;
            for (int i = 0; i < baselineCount; i++) baselineMean += orderSeries[i];
            baselineMean /= baselineCount;
            double baselineSquares = 0.0;
            for (int i = 0; i < baselineCount; i++)
            {
                double delta = orderSeries[i] - baselineMean;
                baselineSquares += delta * delta;
            }
            double baselineStd = Math.Sqrt(Math.Max(0.0, baselineSquares / baselineCount));
            metrics.BaselineOrderMean = baselineMean;
            metrics.BaselineOrderStd = baselineStd;
            double rise = maxOrder - baselineMean;
            if (rise <= 1e-12) return;
            double earlyThreshold = baselineMean + Math.Max(options.PrecursorSigma * baselineStd, options.PrecursorFraction * rise);
            double emergenceThreshold = baselineMean + 0.5 * rise;
            int precursorStep = -1, emergenceStep = -1;
            for (int i = 0; i < n; i++)
            {
                if (precursorStep < 0 && orderSeries[i] >= earlyThreshold && i >= baselineCount)
                {
                    precursorStep = i;
                }
                if (emergenceStep < 0 && orderSeries[i] >= emergenceThreshold && i >= baselineCount)
                {
                    emergenceStep = i;
                }
            }
            if (precursorStep < 0)
            {
                for (int i = 0; i < n; i++)
                {
                    if (orderSeries[i] >= earlyThreshold) { precursorStep = i; break; }
                }
            }
            metrics.PrecursorStep = precursorStep;
            metrics.EmergenceStep = emergenceStep;
            if (precursorStep >= 0 && emergenceStep >= precursorStep)
            {
                metrics.PrecursorLeadSteps = emergenceStep - precursorStep;
                int span = Math.Max(1, emergenceStep - precursorStep);
                metrics.PrecursorGrowthSlope = (orderSeries[emergenceStep] - orderSeries[precursorStep]) / (span * dt);
            }
        }

        private static int LeadSteps(int precursorStep, int formationStep)
        {
            if (precursorStep < 0 || formationStep < 0) return 0;
            return Math.Max(0, formationStep - precursorStep);
        }
    }
}
