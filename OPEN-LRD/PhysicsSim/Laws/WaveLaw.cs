using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Input to a wave law for one synchronous tick. A law fills <c>edgeFlux</c> with signed transfers from
    /// <see cref="EdgeA"/> to <see cref="EdgeB"/> for every edge and component: a positive entry is subtracted
    /// from A and added to B. The solver applies each transfer antisymmetrically, so every built-in law conserves
    /// the sum of each component by construction.
    /// </summary>
    public sealed class WaveLawContext
    {
        internal WaveLawContext(int nodeCount, int dimension, int edgeCount, double[] state, int[] edgeA, int[] edgeB,
            double[] edgeWeights)
        {
            NodeCount = nodeCount;
            Dimension = dimension;
            EdgeCount = edgeCount;
            State = state;
            EdgeA = edgeA;
            EdgeB = edgeB;
            EdgeWeights = edgeWeights;
        }

        /// <summary>Number of nodes.</summary>
        public int NodeCount { get; }

        /// <summary>Components per node.</summary>
        public int Dimension { get; }

        /// <summary>Number of undirected edges.</summary>
        public int EdgeCount { get; }

        /// <summary>Current node components in row-major order, <c>node * Dimension + component</c>. Read only.</summary>
        public double[] State { get; internal set; }

        /// <summary>First endpoint (A) of every undirected edge. Read only.</summary>
        public int[] EdgeA { get; }

        /// <summary>Second endpoint (B) of every undirected edge. Read only.</summary>
        public int[] EdgeB { get; }

        /// <summary>Symmetric dispersion weights proportional to <c>baseWeight / C^2</c>, normalized. Read only.</summary>
        public double[] EdgeWeights { get; }

        /// <summary>Time step of this tick.</summary>
        public double Dt { get; internal set; }

        /// <summary>Simulation time before this tick.</summary>
        public double Time { get; internal set; }

        /// <summary>Number of completed ticks before this tick.</summary>
        public long Step { get; internal set; }
    }

    /// <summary>
    /// Pluggable wave law. Implementations write per-edge, per-component signed transfers into a buffer whose
    /// length is <c>EdgeCount * Dimension</c>. Conservation is the solver's law-independent contract: every entry
    /// is subtracted from one endpoint and added to the other.
    /// </summary>
    public interface IWaveLaw
    {
        /// <summary>Registry name of the law.</summary>
        string Name { get; }

        /// <summary>Resolved named parameter values.</summary>
        IReadOnlyDictionary<string, double> Parameters { get; }

        /// <summary>
        /// Optional shortcut-selection affinity declared by this acting law. The default is neutral
        /// (<see cref="ShortcutAffinity.Uniform"/>), which preserves uniform random shortcut selection.
        /// </summary>
        ShortcutAffinity ShortcutAffinity => new ShortcutAffinity(GraphLatticeShortcutMode.Uniform, 0.0);

        /// <summary>Fills <paramref name="edgeFlux"/> for one tick. The solver clears the buffer before the call and
        /// rejects non-finite values.</summary>
        /// <param name="context">Read-only tick context.</param>
        /// <param name="edgeFlux">Output buffer of length <c>EdgeCount * Dimension</c>.</param>
        void ComputeFlux(WaveLawContext context, double[] edgeFlux);
    }

    /// <summary>
    /// Optional energy diagnostic implemented by wave laws with a defined quadratic energy. The solver reports the
    /// full energy in diagnostics for these laws and per-node shares for force-correlated rewiring.
    /// </summary>
    public interface IWaveEnergyLaw
    {
        /// <summary>Computes the full discrete wave energy for the state in <paramref name="context"/>.</summary>
        /// <param name="context">Tick context holding the current state, edge weights, and endpoints.</param>
        /// <returns>Total wave energy.</returns>
        double ComputeEnergy(WaveLawContext context);

        /// <summary>
        /// Computes per-node energy shares that sum to the total energy. The destination array must have length
        /// <see cref="WaveLawContext.NodeCount"/>; every entry is overwritten.
        /// </summary>
        /// <param name="context">Tick context holding the current state, edge weights, and endpoints.</param>
        /// <param name="nodeEnergies">Destination buffer for per-node energy shares.</param>
        /// <returns>Total wave energy.</returns>
        double ComputeNodeEnergies(WaveLawContext context, double[] nodeEnergies);
    }

    /// <summary>
    /// Optional explicit stability/CFL rule implemented by explicit wave laws. The solver rejects a requested time
    /// step at or above the returned limit before advancing the state.
    /// </summary>
    public interface IWaveStabilityLaw
    {
        /// <summary>
        /// Returns the largest stable time step for the current state and a Laplacian spectral radius bound.
        /// Stability is strict: the requested step must be less than the returned value. Positive infinity means
        /// the state has no active stiffness at this spectral radius.
        /// </summary>
        /// <param name="context">Tick context with the state and dimension the step will act on.</param>
        /// <param name="lambdaMax">Laplacian spectral radius (largest eigenvalue) bound, non-negative.</param>
        /// <returns>Maximum stable time step, or positive infinity when no bound applies.</returns>
        double MaximumStableStep(WaveLawContext context, double lambdaMax);
    }

    /// <summary>
    /// Internal stability helpers: estimate the weighted graph-Laplacian spectral radius and enforce the active
    /// wave law's CFL limit using a cheap Gershgorin shortcut when a step is safely inside the bound.
    /// </summary>
    internal static class GraphLatticeStability
    {
        internal const double GershgorinBound = 2.0;

        internal static double MaximumStableStep(IWaveLaw law, WaveLawContext context, double lambdaMax)
        {
            return law is IWaveStabilityLaw stabilityLaw
                ? stabilityLaw.MaximumStableStep(context, lambdaMax)
                : double.PositiveInfinity;
        }

        internal static void ValidateStep(IWaveLaw law, WaveLawContext context, GraphLatticeTopology topology,
            double[] edgeWeights, double dt)
        {
            if (law is not IWaveStabilityLaw stabilityLaw) return;
            if (topology.EdgeCount == 0) return;
            // Normalized weights keep the maximum weighted degree at one, so lambdaMax <= 2 by Gershgorin.
            // Only compute the actual spectral radius when the request is near or beyond that cheap bound.
            double safeStep = stabilityLaw.MaximumStableStep(context, GershgorinBound);
            const double boundaryMargin = 1.0 - 1e-9;
            if (double.IsPositiveInfinity(safeStep) || dt < safeStep * boundaryMargin) return;
            double lambdaMax = EstimateLambdaMax(topology, edgeWeights);
            double maxStep = stabilityLaw.MaximumStableStep(context, lambdaMax);
            if (double.IsPositiveInfinity(maxStep) || dt < maxStep * boundaryMargin) return;
            throw new SimulationException(
                $"Time step {dt.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} violates the CFL stability bound of wave law '{law.Name}': " +
                $"the maximum stable step is {maxStep.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"(Laplacian spectral radius {lambdaMax.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}).");
        }

        /// <summary>
        /// Estimates the largest eigenvalue of the weighted graph Laplacian by deterministic power iteration.
        /// Returns an upper bound of 2 when the iteration does not converge in its iteration budget.
        /// </summary>
        internal static double EstimateLambdaMax(GraphLatticeTopology topology, double[] edgeWeights)
        {
            if (topology is null) throw new ArgumentNullException(nameof(topology));
            if (edgeWeights is null) throw new ArgumentNullException(nameof(edgeWeights));
            int nodeCount = topology.NodeCount;
            int edgeCount = topology.EdgeCount;
            if (nodeCount <= 1 || edgeCount == 0) return 0.0;
            if (edgeWeights.Length != edgeCount)
                throw new ArgumentException("Edge weight buffer length must match EdgeCount.", nameof(edgeWeights));

            int[] edgeA = topology.EdgeAArray;
            int[] edgeB = topology.EdgeBArray;
            double[] v = new double[nodeCount];
            double[] w = new double[nodeCount];
            bool anyPositive = false;
            double totalWeight = 0.0;
            for (int e = 0; e < edgeCount; e++)
            {
                if (edgeWeights[e] > 0.0) anyPositive = true;
                totalWeight += edgeWeights[e];
            }
            if (!anyPositive || !(totalWeight > 0.0)) return 0.0;

            // Deterministic pseudo-random signed start vector, non-orthogonal to the top eigenvector of any
            // component and not the constant zero mode.
            double normSquared = 0.0;
            for (int node = 0; node < nodeCount; node++)
            {
                uint x = unchecked((uint)(node + 1) * 747796405u + 2891336453u);
                x = unchecked(((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u);
                x = unchecked((x >> 22) ^ x);
                v[node] = (x & 0xFFFFFFu) / 8388608.0 - 1.0;
                normSquared += v[node] * v[node];
            }
            if (!(normSquared > 0.0)) v[0] = 1.0;
            else
            {
                double norm = Math.Sqrt(normSquared);
                for (int node = 0; node < nodeCount; node++) v[node] /= norm;
            }

            const int maxIterations = 256;
            double previous = 0.0;
            for (int iteration = 0; iteration < maxIterations; iteration++)
            {
                Array.Clear(w, 0, nodeCount);
                for (int e = 0; e < edgeCount; e++)
                {
                    double weight = edgeWeights[e];
                    if (weight == 0.0) continue;
                    int a = edgeA[e], b = edgeB[e];
                    double difference = v[a] - v[b];
                    double transfer = weight * difference;
                    w[a] += transfer;
                    w[b] -= transfer;
                }
                double wNormSquared = 0.0;
                double dot = 0.0;
                for (int node = 0; node < nodeCount; node++)
                {
                    wNormSquared += w[node] * w[node];
                    dot += v[node] * w[node];
                }
                if (!(wNormSquared > 0.0)) return 0.0;
                if (!double.IsFinite(wNormSquared) || !double.IsFinite(dot)) return GershgorinBound;
                double wNorm = Math.Sqrt(wNormSquared);
                for (int node = 0; node < nodeCount; node++) v[node] = w[node] / wNorm;
                double delta = Math.Abs(dot - previous);
                previous = dot;
                if (delta <= 1e-12 * Math.Max(1.0, Math.Abs(dot))) return Math.Clamp(dot, 0.0, GershgorinBound);
            }
            return GershgorinBound;
        }
    }

    /// <summary>
    /// Optional wave-law extension for schemes that combine the solver's antisymmetric edge transfers with a
    /// per-node update, such as a second-order wave that advances a velocity component and then a position
    /// component. The solver applies the edge flux first and then calls <see cref="ApplyLocalUpdate"/> on the
    /// post-flux state.
    /// </summary>
    public interface ILocalUpdateWaveLaw : IWaveLaw
    {
        /// <summary>
        /// Applies the law's per-node update to the post-flux state buffer. Implementations must be deterministic,
        /// write only the slots they own, and preserve the sum of every component over all nodes so the solver's
        /// conservation diagnostics stay meaningful.
        /// </summary>
        /// <param name="context">Read-only tick context; <see cref="WaveLawContext.State"/> is the pre-flux state.</param>
        /// <param name="nextState">Post-flux state in the same row-major layout, updated in place.</param>
        void ApplyLocalUpdate(WaveLawContext context, double[] nextState);
    }

    /// <summary>Description and factory for one named wave law.</summary>
    public sealed class WaveLawDescriptor
    {
        private readonly Func<IReadOnlyDictionary<string, double>, IWaveLaw> factory;

        internal WaveLawDescriptor(string name, string description, IReadOnlyList<LawParameter> parameters,
            Func<IReadOnlyDictionary<string, double>, IWaveLaw> factory)
        {
            Name = name;
            Description = description;
            Parameters = parameters;
            this.factory = factory;
        }

        /// <summary>Registry name.</summary>
        public string Name { get; }

        /// <summary>Human-readable description.</summary>
        public string Description { get; }

        /// <summary>Named parameter schema with defaults and bounds.</summary>
        public IReadOnlyList<LawParameter> Parameters { get; }

        /// <summary>Resolves overrides against the schema and creates a law instance.</summary>
        /// <param name="overrides">Parameter overrides, or null for defaults.</param>
        /// <returns>The configured law.</returns>
        public IWaveLaw Create(IReadOnlyDictionary<string, double>? overrides = null)
        {
            IReadOnlyDictionary<string, double> resolved = LawParameterResolver.Resolve(Name, Parameters, overrides);
            return factory(resolved);
        }
    }

    /// <summary>Registry of named wave-law factories and their parameter schemas.</summary>
    public sealed class WaveLawRegistry
    {
        private readonly Dictionary<string, WaveLawDescriptor> byName;

        /// <summary>Built-in wave-law registry.</summary>
        public static WaveLawRegistry Default { get; } = new WaveLawRegistry(new[]
        {
            new WaveLawDescriptor(LinearWaveLaw.LawName,
                "Conservative linear graph wave: flux_ab = dt * rate * w_ab * (x_a - x_b) per component (positive flux moves A to B).",
                LinearWaveLaw.ParameterSchema, parameters => new LinearWaveLaw(parameters)),
            new WaveLawDescriptor(NonlinearLocalPotentialWaveLaw.LawName,
                "Conservative nonlinear local-potential wave: flux_ab = dt * rate * w_ab * (phi(x_a) - phi(x_b)), phi(z) = z + beta z^3.",
                NonlinearLocalPotentialWaveLaw.ParameterSchema, parameters => new NonlinearLocalPotentialWaveLaw(parameters)),
            new WaveLawDescriptor(FirstOrderEdgeFluxWaveLaw.LawName,
                "First-order conservative edge flux: flux_ab = dt * speed * w_ab * 0.5 * (x_a + x_b) * (x_a - x_b).",
                FirstOrderEdgeFluxWaveLaw.ParameterSchema, parameters => new FirstOrderEdgeFluxWaveLaw(parameters)),
            new WaveLawDescriptor(ComplexNlsWaveLaw.LawName,
                "Symplectic real/imaginary rotation for i dpsi/dt = H psi with H the weighted graph Laplacian, plus optional nonlinear mobility.",
                ComplexNlsWaveLaw.ParameterSchema, parameters => new ComplexNlsWaveLaw(parameters)),
            new WaveLawDescriptor(SecondOrderWaveLaw.LawName,
                "Second-order wave with explicit velocity pairs (u, v): position-Verlet leapfrog, with the edge force evaluated at the half-step position and a local position update.",
                SecondOrderWaveLaw.ParameterSchema, parameters => new SecondOrderWaveLaw(parameters)),
        });

        private WaveLawRegistry(IEnumerable<WaveLawDescriptor> descriptors)
        {
            byName = new Dictionary<string, WaveLawDescriptor>(StringComparer.Ordinal);
            foreach (WaveLawDescriptor descriptor in descriptors) byName.Add(descriptor.Name, descriptor);
            Laws = byName.Values.OrderBy(d => d.Name, StringComparer.Ordinal).ToList().AsReadOnly();
            Names = Laws.Select(d => d.Name).ToList().AsReadOnly();
        }

        /// <summary>All registered descriptors, sorted by name.</summary>
        public IReadOnlyList<WaveLawDescriptor> Laws { get; }

        /// <summary>All registered law names, sorted.</summary>
        public IReadOnlyList<string> Names { get; }

        /// <summary>Finds a descriptor by name.</summary>
        /// <param name="name">Law name.</param>
        /// <param name="descriptor">The descriptor when found.</param>
        /// <returns>True when the name is registered.</returns>
        public bool TryGet(string name, out WaveLawDescriptor? descriptor)
        {
            if (name is not null && byName.TryGetValue(name, out WaveLawDescriptor? found))
            {
                descriptor = found;
                return true;
            }
            descriptor = null;
            return false;
        }

        /// <summary>Returns the descriptor for a name or throws a configuration exception.</summary>
        /// <param name="name">Law name.</param>
        /// <returns>The descriptor.</returns>
        /// <exception cref="SimConfigException">The name is unknown.</exception>
        public WaveLawDescriptor Get(string name)
        {
            if (TryGet(name, out WaveLawDescriptor? descriptor)) return descriptor!;
            throw new SimConfigException($"Unknown wave law '{name}'. Supported: {string.Join(", ", Names)}.");
        }

        /// <summary>Creates a wave law by name with optional parameter overrides.</summary>
        /// <param name="name">Law name.</param>
        /// <param name="overrides">Parameter overrides, or null for defaults.</param>
        /// <returns>The law.</returns>
        public IWaveLaw Create(string name, IReadOnlyDictionary<string, double>? overrides = null) =>
            Get(name).Create(overrides);

        /// <summary>Returns a JSON description of all law names and parameter schemas.</summary>
        public string GetSchemaJson()
        {
            SortedDictionary<string, object> root = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (WaveLawDescriptor descriptor in Laws)
            {
                SortedDictionary<string, object> entry = new SortedDictionary<string, object>(StringComparer.Ordinal)
                {
                    ["description"] = descriptor.Description,
                    ["parameters"] = descriptor.Parameters.Select(p => new SortedDictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["name"] = p.Name,
                        ["default"] = p.DefaultValue,
                        ["minimum"] = p.Minimum,
                        ["maximum"] = p.Maximum,
                        ["minimumExclusive"] = p.MinimumExclusive,
                        ["maximumExclusive"] = p.MaximumExclusive,
                        ["description"] = p.Description,
                    }).ToList(),
                };
                root[descriptor.Name] = entry;
            }
            return JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
        }
    }

    /// <summary>Baseline conservative linear graph wave on every component.</summary>
    public sealed class LinearWaveLaw : IWaveLaw, IWaveEnergyLaw, IWaveStabilityLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "linear";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("rate", 1.0, 0.0, 1e6, "Wave conductance multiplier.", minimumExclusive: true),
        };

        /// <summary>Creates the linear wave law.</summary>
        /// <param name="rate">Positive conductance multiplier.</param>
        public LinearWaveLaw(double rate = 1.0)
        {
            if (!double.IsFinite(rate) || rate <= 0.0 || rate > 1e6)
                throw new ArgumentOutOfRangeException(nameof(rate), "Rate must be finite and in (0, 1e6].");
            Rate = rate;
            Parameters = LawParameterResolver.Single("rate", rate);
        }

        internal LinearWaveLaw(IReadOnlyDictionary<string, double> parameters) : this(parameters["rate"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Wave conductance multiplier.</summary>
        public double Rate { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        /// <inheritdoc />
        public void ComputeFlux(WaveLawContext context, double[] edgeFlux)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (edgeFlux is null) throw new ArgumentNullException(nameof(edgeFlux));
            int d = context.Dimension;
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double factor = context.Dt * Rate;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = factor * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                int output = e * d;
                for (int c = 0; c < d; c++)
                {
                    edgeFlux[output + c] = coefficient * (state[aBase + c] - state[bBase + c]);
                }
            }
        }

        /// <inheritdoc />
        public double ComputeEnergy(WaveLawContext context)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            int d = context.Dimension;
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double total = 0.0;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = 0.5 * Rate * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                for (int c = 0; c < d; c++)
                {
                    double difference = state[aBase + c] - state[bBase + c];
                    total += coefficient * difference * difference;
                }
            }
            return total;
        }

        /// <inheritdoc />
        public double ComputeNodeEnergies(WaveLawContext context, double[] nodeEnergies)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (nodeEnergies is null) throw new ArgumentNullException(nameof(nodeEnergies));
            if (nodeEnergies.Length != context.NodeCount)
                throw new ArgumentException("Node energy buffer length must match NodeCount.", nameof(nodeEnergies));
            Array.Clear(nodeEnergies, 0, context.NodeCount);
            int d = context.Dimension;
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double total = 0.0;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double shareCoefficient = 0.25 * Rate * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                double edgeEnergy = 0.0;
                for (int c = 0; c < d; c++)
                {
                    double difference = state[aBase + c] - state[bBase + c];
                    edgeEnergy += shareCoefficient * difference * difference;
                }
                nodeEnergies[edgeA[e]] += edgeEnergy;
                nodeEnergies[edgeB[e]] += edgeEnergy;
                total += 2.0 * edgeEnergy;
            }
            return total;
        }

        /// <inheritdoc />
        public double MaximumStableStep(WaveLawContext context, double lambdaMax)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (!(lambdaMax > 0.0)) return double.PositiveInfinity;
            return 2.0 / (Rate * lambdaMax);
        }
    }

    /// <summary>Conservative nonlinear local-potential wave with cubic conductance.</summary>
    public sealed class NonlinearLocalPotentialWaveLaw : IWaveLaw, IWaveEnergyLaw, IWaveStabilityLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "nonlinear-local-potential";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("rate", 1.0, 0.0, 1e6, "Wave conductance multiplier.", minimumExclusive: true),
            new LawParameter("nonlinearity", 1.0, 0.0, 1e6, "Cubic potential coefficient beta in phi(z) = z + beta z^3."),
        };

        /// <summary>Creates the nonlinear local-potential wave law.</summary>
        /// <param name="rate">Positive conductance multiplier.</param>
        /// <param name="nonlinearity">Non-negative cubic coefficient.</param>
        public NonlinearLocalPotentialWaveLaw(double rate = 1.0, double nonlinearity = 1.0)
        {
            if (!double.IsFinite(rate) || rate <= 0.0 || rate > 1e6)
                throw new ArgumentOutOfRangeException(nameof(rate), "Rate must be finite and in (0, 1e6].");
            if (!double.IsFinite(nonlinearity) || nonlinearity < 0.0 || nonlinearity > 1e6)
                throw new ArgumentOutOfRangeException(nameof(nonlinearity), "Nonlinearity must be finite and in [0, 1e6].");
            Rate = rate;
            Nonlinearity = nonlinearity;
            SortedDictionary<string, double> values = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                ["nonlinearity"] = nonlinearity,
                ["rate"] = rate,
            };
            Parameters = new ReadOnlyDictionary<string, double>(values);
        }

        internal NonlinearLocalPotentialWaveLaw(IReadOnlyDictionary<string, double> parameters)
            : this(parameters["rate"], parameters["nonlinearity"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Wave conductance multiplier.</summary>
        public double Rate { get; }

        /// <summary>Cubic potential coefficient.</summary>
        public double Nonlinearity { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        /// <inheritdoc />
        public void ComputeFlux(WaveLawContext context, double[] edgeFlux)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (edgeFlux is null) throw new ArgumentNullException(nameof(edgeFlux));
            int d = context.Dimension;
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double factor = context.Dt * Rate;
            double beta = Nonlinearity;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = factor * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                int output = e * d;
                for (int c = 0; c < d; c++)
                {
                    double a = state[aBase + c];
                    double b = state[bBase + c];
                    double phiA = a + beta * a * a * a;
                    double phiB = b + beta * b * b * b;
                    edgeFlux[output + c] = coefficient * (phiA - phiB);
                }
            }
        }

        /// <inheritdoc />
        public double ComputeEnergy(WaveLawContext context)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            double[] nodeEnergies = new double[context.NodeCount];
            return ComputeNodeEnergies(context, nodeEnergies);
        }

        /// <inheritdoc />
        public double ComputeNodeEnergies(WaveLawContext context, double[] nodeEnergies)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (nodeEnergies is null) throw new ArgumentNullException(nameof(nodeEnergies));
            if (nodeEnergies.Length != context.NodeCount)
                throw new ArgumentException("Node energy buffer length must match NodeCount.", nameof(nodeEnergies));
            int d = context.Dimension;
            double[] state = context.State;
            double beta = Nonlinearity;
            double total = 0.0;
            for (int node = 0; node < context.NodeCount; node++)
            {
                int baseIndex = node * d;
                double energy = 0.0;
                for (int c = 0; c < d; c++)
                {
                    double value = state[baseIndex + c];
                    double square = value * value;
                    energy += 0.5 * square + 0.25 * beta * square * square;
                }
                nodeEnergies[node] = energy;
                total += energy;
            }
            return total;
        }

        /// <inheritdoc />
        public double MaximumStableStep(WaveLawContext context, double lambdaMax)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (!(lambdaMax > 0.0)) return double.PositiveInfinity;
            int d = context.Dimension;
            double[] state = context.State;
            double maxSquare = 0.0;
            int count = Math.Min(context.NodeCount * d, state.Length);
            for (int i = 0; i < count; i++)
            {
                double value = state[i];
                double square = value * value;
                if (square > maxSquare) maxSquare = square;
            }
            double mobility = 1.0 + 3.0 * Nonlinearity * maxSquare;
            return 2.0 / (Rate * mobility * lambdaMax);
        }
    }

    /// <summary>First-order conservative edge-flux law with quadratic Burgers-style flux.</summary>
    public sealed class FirstOrderEdgeFluxWaveLaw : IWaveLaw, IWaveStabilityLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "first-order-edge-flux";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("speed", 1.0, -1e6, 1e6, "Signed advection speed in the edge flux."),
        };

        /// <summary>Creates the first-order edge-flux law.</summary>
        /// <param name="speed">Signed advection speed.</param>
        public FirstOrderEdgeFluxWaveLaw(double speed = 1.0)
        {
            if (!double.IsFinite(speed) || Math.Abs(speed) > 1e6)
                throw new ArgumentOutOfRangeException(nameof(speed), "Speed must be finite and in [-1e6, 1e6].");
            Speed = speed;
            Parameters = LawParameterResolver.Single("speed", speed);
        }

        internal FirstOrderEdgeFluxWaveLaw(IReadOnlyDictionary<string, double> parameters) : this(parameters["speed"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Signed advection speed.</summary>
        public double Speed { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        /// <inheritdoc />
        public void ComputeFlux(WaveLawContext context, double[] edgeFlux)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (edgeFlux is null) throw new ArgumentNullException(nameof(edgeFlux));
            int d = context.Dimension;
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double factor = context.Dt * Speed;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = 0.5 * factor * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                int output = e * d;
                for (int c = 0; c < d; c++)
                {
                    double a = state[aBase + c];
                    double b = state[bBase + c];
                    edgeFlux[output + c] = coefficient * (a + b) * (a - b);
                }
            }
        }

        /// <inheritdoc />
        public double MaximumStableStep(WaveLawContext context, double lambdaMax)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (!(lambdaMax > 0.0)) return double.PositiveInfinity;
            double stateMax = 0.0;
            double[] state = context.State;
            int count = Math.Min(context.NodeCount * context.Dimension, state.Length);
            for (int i = 0; i < count; i++)
            {
                double magnitude = Math.Abs(state[i]);
                if (magnitude > stateMax) stateMax = magnitude;
            }
            double effectiveSpeed = Math.Abs(Speed) * stateMax;
            if (!(effectiveSpeed > 0.0)) return double.PositiveInfinity;
            return 2.0 / (effectiveSpeed * lambdaMax);
        }
    }

    /// <summary>
    /// Conservative complex nonlinear Schrodinger rotation on explicit component pairs (re, im): the flux realizes
    /// <c>d re/dt = +L im</c> and <c>d im/dt = -L re</c> for the weighted graph Laplacian <c>L</c>, the explicit
    /// first-order form of <c>i dpsi/dt = H psi</c>. A zero nonlinearity is the linear rotation; positive
    /// nonlinearity modulates mobility by the local pair norm.
    /// </summary>
    public sealed class ComplexNlsWaveLaw : IWaveLaw, IWaveEnergyLaw, IWaveStabilityLaw, IDimensionValidatedLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "complex-nls";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("rate", 1.0, 0.0, 1e6, "Hopping conductance multiplier.", minimumExclusive: true),
            new LawParameter("nonlinearity", 0.0, 0.0, 1e6, "Nonlinear mobility coefficient multiplying the local pair norm."),
        };

        /// <summary>Creates the complex hopping law.</summary>
        /// <param name="rate">Positive hopping multiplier.</param>
        /// <param name="nonlinearity">Non-negative nonlinear mobility coefficient.</param>
        public ComplexNlsWaveLaw(double rate = 1.0, double nonlinearity = 0.0)
        {
            if (!double.IsFinite(rate) || rate <= 0.0 || rate > 1e6)
                throw new ArgumentOutOfRangeException(nameof(rate), "Rate must be finite and in (0, 1e6].");
            if (!double.IsFinite(nonlinearity) || nonlinearity < 0.0 || nonlinearity > 1e6)
                throw new ArgumentOutOfRangeException(nameof(nonlinearity), "Nonlinearity must be finite and in [0, 1e6].");
            Rate = rate;
            Nonlinearity = nonlinearity;
            SortedDictionary<string, double> values = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                ["nonlinearity"] = nonlinearity,
                ["rate"] = rate,
            };
            Parameters = new ReadOnlyDictionary<string, double>(values);
        }

        internal ComplexNlsWaveLaw(IReadOnlyDictionary<string, double> parameters)
            : this(parameters["rate"], parameters["nonlinearity"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Hopping conductance multiplier.</summary>
        public double Rate { get; }

        /// <summary>Nonlinear mobility coefficient.</summary>
        public double Nonlinearity { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        void IDimensionValidatedLaw.ValidateDimension(int dimension)
        {
            if (dimension < 2 || dimension % 2 != 0)
                throw new ArgumentException($"Wave law '{LawName}' requires an even component dimension of at least 2 (got {dimension}).");
        }

        /// <inheritdoc />
        public void ComputeFlux(WaveLawContext context, double[] edgeFlux)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (edgeFlux is null) throw new ArgumentNullException(nameof(edgeFlux));
            if (context.Dimension < 2 || context.Dimension % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            int d = context.Dimension;
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double factor = context.Dt * Rate;
            double beta = Nonlinearity;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = factor * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                int output = e * d;
                for (int c = 0; c < d; c += 2)
                {
                    double reA = state[aBase + c], imA = state[aBase + c + 1];
                    double reB = state[bBase + c], imB = state[bBase + c + 1];
                    double normA = reA * reA + imA * imA;
                    double normB = reB * reB + imB * imB;
                    double mobilityA = 1.0 + beta * normA;
                    double mobilityB = 1.0 + beta * normB;
                    // The solver subtracts flux from endpoint A and adds it to B, so these signs give
                    // d re/dt = +L im and d im/dt = -L re: a symplectic rotation of the (re, im) pair.
                    edgeFlux[output + c] = -coefficient * (mobilityA * imA - mobilityB * imB);
                    edgeFlux[output + c + 1] = coefficient * (mobilityA * reA - mobilityB * reB);
                }
            }
        }

        /// <inheritdoc />
        public double ComputeEnergy(WaveLawContext context)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            int d = context.Dimension;
            if (d < 2 || d % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            double[] state = context.State;
            double total = 0.0;
            for (int node = 0; node < context.NodeCount; node++)
            {
                int baseIndex = node * d;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double re = state[baseIndex + c];
                    double im = state[baseIndex + c + 1];
                    total += re * re + im * im;
                }
            }
            return total;
        }

        /// <inheritdoc />
        public double ComputeNodeEnergies(WaveLawContext context, double[] nodeEnergies)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (nodeEnergies is null) throw new ArgumentNullException(nameof(nodeEnergies));
            if (nodeEnergies.Length != context.NodeCount)
                throw new ArgumentException("Node energy buffer length must match NodeCount.", nameof(nodeEnergies));
            int d = context.Dimension;
            if (d < 2 || d % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            double[] state = context.State;
            double total = 0.0;
            for (int node = 0; node < context.NodeCount; node++)
            {
                int baseIndex = node * d;
                double energy = 0.0;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double re = state[baseIndex + c];
                    double im = state[baseIndex + c + 1];
                    energy += re * re + im * im;
                }
                nodeEnergies[node] = energy;
                total += energy;
            }
            return total;
        }

        /// <inheritdoc />
        public double MaximumStableStep(WaveLawContext context, double lambdaMax)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (!(lambdaMax > 0.0)) return double.PositiveInfinity;
            int d = context.Dimension;
            if (d < 2 || d % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            double[] state = context.State;
            double maxNorm = 0.0;
            for (int node = 0; node < context.NodeCount; node++)
            {
                int baseIndex = node * d;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double re = state[baseIndex + c];
                    double im = state[baseIndex + c + 1];
                    double norm = re * re + im * im;
                    if (norm > maxNorm) maxNorm = norm;
                }
            }
            double mobility = 1.0 + Nonlinearity * maxNorm;
            return 2.0 / (Rate * mobility * lambdaMax);
        }
    }

    /// <summary>
    /// Second-order wave with an explicit velocity: each even component holds a position <c>u</c> and the following
    /// odd component holds its velocity <c>v</c>, with <c>du/dt = v</c> and <c>dv/dt = -rate * L u</c> for the
    /// weighted graph Laplacian <c>L</c>. The velocity update is the solver's antisymmetric edge transfer and the
    /// position update is a local step, giving the symmetric position-Verlet (leapfrog) scheme
    /// <c>v' = v - dt L (u + dt v / 2)</c>, <c>u' = u + dt (v + v') / 2</c>. It is second-order accurate, stable for
    /// <c>dt * sqrt(rate * lambdaMax) &lt; 2</c>, and oscillates with bounded energy instead of decaying like the
    /// first-order laws. The uniform velocity mode is gauged away, which keeps every component sum exactly
    /// conserved without changing the wave dynamics. Exposes the full discrete energy
    /// <c>0.5 sum v^2 + 0.5 rate sum_edges w_e (u_a - u_b)^2</c>.
    /// </summary>
    public sealed class SecondOrderWaveLaw : ILocalUpdateWaveLaw, IWaveEnergyLaw, IWaveStabilityLaw, IDimensionValidatedLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "second-order";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("rate", 1.0, 0.0, 1e6, "Wave-speed squared (Laplacian coupling) multiplier.", minimumExclusive: true),
        };

        /// <summary>Creates the second-order wave law.</summary>
        /// <param name="rate">Positive wave-speed squared multiplier.</param>
        public SecondOrderWaveLaw(double rate = 1.0)
        {
            if (!double.IsFinite(rate) || rate <= 0.0 || rate > 1e6)
                throw new ArgumentOutOfRangeException(nameof(rate), "Rate must be finite and in (0, 1e6].");
            Rate = rate;
            Parameters = LawParameterResolver.Single("rate", rate);
        }

        internal SecondOrderWaveLaw(IReadOnlyDictionary<string, double> parameters) : this(parameters["rate"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Wave-speed squared multiplier.</summary>
        public double Rate { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        void IDimensionValidatedLaw.ValidateDimension(int dimension)
        {
            if (dimension < 2 || dimension % 2 != 0)
                throw new ArgumentException($"Wave law '{LawName}' requires an even component dimension of at least 2 (got {dimension}).");
        }

        /// <inheritdoc />
        public void ComputeFlux(WaveLawContext context, double[] edgeFlux)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (edgeFlux is null) throw new ArgumentNullException(nameof(edgeFlux));
            int d = context.Dimension;
            if (d < 2 || d % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double factor = context.Dt * Rate;
            double half = 0.5 * context.Dt;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = factor * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                int output = e * d;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    // The force acts on the half-step position u + dt v / 2. Positive flux moves A to B,
                    // so the velocity components see dv = -dt * rate * L (u + dt v / 2).
                    double halfA = state[aBase + c] + half * state[aBase + c + 1];
                    double halfB = state[bBase + c] + half * state[bBase + c + 1];
                    edgeFlux[output + c + 1] = coefficient * (halfA - halfB);
                }
            }
        }

        /// <inheritdoc />
        public void ApplyLocalUpdate(WaveLawContext context, double[] nextState)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (nextState is null) throw new ArgumentNullException(nameof(nextState));
            int d = context.Dimension;
            int nodeCount = context.NodeCount;
            if (nextState.Length != nodeCount * d)
                throw new ArgumentException("Post-flux state length must be nodeCount * dimension.", nameof(nextState));
            if (nodeCount == 0) return;
            double dt = context.Dt;
            double[] state = context.State;
            for (int c = 0; c + 1 < d; c += 2)
            {
                double sum = 0.0;
                for (int node = 0; node < nodeCount; node++)
                {
                    int index = node * d + c + 1;
                    sum += state[index] + nextState[index];
                }
                // Removing the mean of (v + v') is a pure gauge shift of u and keeps sum u exactly conserved.
                double mean = sum / nodeCount;
                for (int node = 0; node < nodeCount; node++)
                {
                    int index = node * d + c;
                    nextState[index] += 0.5 * dt * (state[index + 1] + nextState[index + 1] - mean);
                }
            }
        }

        /// <inheritdoc />
        public double ComputeEnergy(WaveLawContext context)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            int d = context.Dimension;
            if (d < 2 || d % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double total = 0.0;
            for (int node = 0; node < context.NodeCount; node++)
            {
                int baseIndex = node * d;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double v = state[baseIndex + c + 1];
                    total += 0.5 * v * v;
                }
            }
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double coefficient = 0.5 * Rate * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double difference = state[aBase + c] - state[bBase + c];
                    total += coefficient * difference * difference;
                }
            }
            return total;
        }

        /// <inheritdoc />
        public double ComputeNodeEnergies(WaveLawContext context, double[] nodeEnergies)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (nodeEnergies is null) throw new ArgumentNullException(nameof(nodeEnergies));
            if (nodeEnergies.Length != context.NodeCount)
                throw new ArgumentException("Node energy buffer length must match NodeCount.", nameof(nodeEnergies));
            int d = context.Dimension;
            if (d < 2 || d % 2 != 0)
                throw new SimulationException($"Wave law '{LawName}' requires an even component dimension of at least 2.");
            double[] state = context.State;
            double[] weights = context.EdgeWeights;
            int[] edgeA = context.EdgeA;
            int[] edgeB = context.EdgeB;
            double total = 0.0;
            for (int node = 0; node < context.NodeCount; node++)
            {
                int baseIndex = node * d;
                double energy = 0.0;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double v = state[baseIndex + c + 1];
                    energy += 0.5 * v * v;
                }
                nodeEnergies[node] = energy;
                total += energy;
            }
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double shareCoefficient = 0.25 * Rate * weights[e];
                int aBase = edgeA[e] * d;
                int bBase = edgeB[e] * d;
                double edgeEnergy = 0.0;
                for (int c = 0; c + 1 < d; c += 2)
                {
                    double difference = state[aBase + c] - state[bBase + c];
                    edgeEnergy += shareCoefficient * difference * difference;
                }
                nodeEnergies[edgeA[e]] += edgeEnergy;
                nodeEnergies[edgeB[e]] += edgeEnergy;
                total += 2.0 * edgeEnergy;
            }
            return total;
        }

        /// <inheritdoc />
        public double MaximumStableStep(WaveLawContext context, double lambdaMax)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (!(lambdaMax > 0.0)) return double.PositiveInfinity;
            return 2.0 / Math.Sqrt(Rate * lambdaMax);
        }
    }
}
