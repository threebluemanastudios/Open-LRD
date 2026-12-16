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

        /// <summary>Fills <paramref name="edgeFlux"/> for one tick. The solver clears the buffer before the call and
        /// rejects non-finite values.</summary>
        /// <param name="context">Read-only tick context.</param>
        /// <param name="edgeFlux">Output buffer of length <c>EdgeCount * Dimension</c>.</param>
        void ComputeFlux(WaveLawContext context, double[] edgeFlux);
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
    public sealed class LinearWaveLaw : IWaveLaw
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
    }

    /// <summary>Conservative nonlinear local-potential wave with cubic conductance.</summary>
    public sealed class NonlinearLocalPotentialWaveLaw : IWaveLaw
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
    }

    /// <summary>First-order conservative edge-flux law with quadratic Burgers-style flux.</summary>
    public sealed class FirstOrderEdgeFluxWaveLaw : IWaveLaw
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
    }

    /// <summary>
    /// Conservative complex nonlinear Schrodinger rotation on explicit component pairs (re, im): the flux realizes
    /// <c>d re/dt = +L im</c> and <c>d im/dt = -L re</c> for the weighted graph Laplacian <c>L</c>, the explicit
    /// first-order form of <c>i dpsi/dt = H psi</c>. A zero nonlinearity is the linear rotation; positive
    /// nonlinearity modulates mobility by the local pair norm.
    /// </summary>
    public sealed class ComplexNlsWaveLaw : IWaveLaw, IDimensionValidatedLaw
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
    }
}
