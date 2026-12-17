using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Input to a routing-cost law for one cost update. The law writes raw edge costs into
    /// <see cref="OutputCosts"/>; the lattice validates finiteness and clamps them to
    /// <see cref="CMin"/>..<see cref="CMax"/> before freezing them for the tick.
    /// </summary>
    public sealed class RoutingCostContext
    {
        internal RoutingCostContext(int nodeCount, int edgeCount, int dimension, int[] edgeA, int[] edgeB,
            double[] loads, double[] currentCosts, double[] outputCosts, double cMin, double cMax)
        {
            NodeCount = nodeCount;
            EdgeCount = edgeCount;
            Dimension = dimension;
            EdgeA = edgeA;
            EdgeB = edgeB;
            Loads = loads;
            CurrentCosts = currentCosts;
            OutputCosts = outputCosts;
            CMin = cMin;
            CMax = cMax;
        }

        /// <summary>Number of nodes.</summary>
        public int NodeCount { get; }

        /// <summary>Number of undirected edges.</summary>
        public int EdgeCount { get; }

        /// <summary>Components per node.</summary>
        public int Dimension { get; }

        /// <summary>First endpoint (A) of every edge. Read only.</summary>
        public int[] EdgeA { get; }

        /// <summary>Second endpoint (B) of every edge. Read only.</summary>
        public int[] EdgeB { get; }

        /// <summary>Signed node loads, clamped to [-1, 1]. Read only.</summary>
        public double[] Loads { get; }

        /// <summary>Node state vectors for the selected cost-update timing. Read only.</summary>
        public double[] State { get; internal set; } = Array.Empty<double>();

        /// <summary>Previous frozen edge costs. Read only.</summary>
        public double[] CurrentCosts { get; }

        /// <summary>Raw cost output buffer to fill. The lattice clamps and copies it into the frozen costs.</summary>
        public double[] OutputCosts { get; }

        /// <summary>Lower cost clamp, strictly positive.</summary>
        public double CMin { get; }

        /// <summary>Upper cost clamp.</summary>
        public double CMax { get; }

        /// <summary>Completed ticks before this update.</summary>
        public long Step { get; internal set; }

        /// <summary>Simulation time before this tick.</summary>
        public double Time { get; internal set; }

        /// <summary>Current time step; zero during constructor initialization.</summary>
        public double Dt { get; internal set; }

        internal void Prepare(double[] state, long step, double time, double dt)
        {
            State = state;
            Step = step;
            Time = time;
            Dt = dt;
        }
    }

    /// <summary>
    /// Pluggable dynamic routing-cost law. Costs live on edges, are deterministically updated once per tick,
    /// clamped to [CMin, CMax] with CMin &gt; 0, and held frozen during that tick's overflow cascade.
    /// </summary>
    public interface IRoutingCostLaw
    {
        /// <summary>Registry name of the law.</summary>
        string Name { get; }

        /// <summary>Resolved named parameter values.</summary>
        IReadOnlyDictionary<string, double> Parameters { get; }

        /// <summary>
        /// Optional shortcut-selection affinity declared by this acting cost law. The default is neutral
        /// (<see cref="ShortcutAffinity.Uniform"/>), which preserves uniform random shortcut selection.
        /// </summary>
        ShortcutAffinity ShortcutAffinity => new ShortcutAffinity(GraphLatticeShortcutMode.Uniform, 0.0);

        /// <summary>Updates every entry of <see cref="RoutingCostContext.OutputCosts"/> for the current tick.</summary>
        /// <param name="context">Tick context with node loads, state, and current costs.</param>
        /// <param name="dt">Current time step, or zero during initialization.</param>
        void UpdateCosts(RoutingCostContext context, double dt);
    }

    /// <summary>Description and factory for one named routing-cost law.</summary>
    public sealed class RoutingCostLawDescriptor
    {
        private readonly Func<IReadOnlyDictionary<string, double>, IRoutingCostLaw> factory;

        internal RoutingCostLawDescriptor(string name, string description, IReadOnlyList<LawParameter> parameters,
            Func<IReadOnlyDictionary<string, double>, IRoutingCostLaw> factory)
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
        public IRoutingCostLaw Create(IReadOnlyDictionary<string, double>? overrides = null)
        {
            IReadOnlyDictionary<string, double> resolved = LawParameterResolver.Resolve(Name, Parameters, overrides);
            return factory(resolved);
        }
    }

    /// <summary>Registry of named routing-cost factories and their parameter schemas.</summary>
    public sealed class RoutingCostLawRegistry
    {
        private readonly Dictionary<string, RoutingCostLawDescriptor> byName;

        /// <summary>Built-in routing-cost law registry.</summary>
        public static RoutingCostLawRegistry Default { get; } = new RoutingCostLawRegistry(new[]
        {
            new RoutingCostLawDescriptor(StaticCostLaw.LawName,
                "Constant edge cost independent of loads and waves.",
                StaticCostLaw.ParameterSchema, parameters => new StaticCostLaw(parameters)),
            new RoutingCostLawDescriptor(LoadCompressedCostLaw.LawName,
                "Edge cost rises with the mean powered load magnitude of its endpoints; supports instantaneous or relaxed update.",
                LoadCompressedCostLaw.ParameterSchema, parameters => new LoadCompressedCostLaw(parameters)),
            new RoutingCostLawDescriptor(WaveModulatedCostLaw.LawName,
                "Load-compressed edge cost with an additional term driven by wave amplitude on a chosen component.",
                WaveModulatedCostLaw.ParameterSchema, parameters => new WaveModulatedCostLaw(parameters)),
            new RoutingCostLawDescriptor(StatefulRelaxedCostLaw.LawName,
                "Load-compressed target cost approached exponentially with its own relaxation time constant.",
                StatefulRelaxedCostLaw.ParameterSchema, parameters => new StatefulRelaxedCostLaw(parameters)),
        });

        private RoutingCostLawRegistry(IEnumerable<RoutingCostLawDescriptor> descriptors)
        {
            byName = new Dictionary<string, RoutingCostLawDescriptor>(StringComparer.Ordinal);
            foreach (RoutingCostLawDescriptor descriptor in descriptors) byName.Add(descriptor.Name, descriptor);
            Laws = byName.Values.OrderBy(d => d.Name, StringComparer.Ordinal).ToList().AsReadOnly();
            Names = Laws.Select(d => d.Name).ToList().AsReadOnly();
        }

        /// <summary>All registered descriptors, sorted by name.</summary>
        public IReadOnlyList<RoutingCostLawDescriptor> Laws { get; }

        /// <summary>All registered law names, sorted.</summary>
        public IReadOnlyList<string> Names { get; }

        /// <summary>Finds a descriptor by name.</summary>
        /// <param name="name">Law name.</param>
        /// <param name="descriptor">The descriptor when found.</param>
        /// <returns>True when the name is registered.</returns>
        public bool TryGet(string name, out RoutingCostLawDescriptor? descriptor)
        {
            if (name is not null && byName.TryGetValue(name, out RoutingCostLawDescriptor? found))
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
        public RoutingCostLawDescriptor Get(string name)
        {
            if (TryGet(name, out RoutingCostLawDescriptor? descriptor)) return descriptor!;
            throw new SimConfigException($"Unknown routing-cost law '{name}'. Supported: {string.Join(", ", Names)}.");
        }

        /// <summary>Creates a routing-cost law by name with optional parameter overrides.</summary>
        /// <param name="name">Law name.</param>
        /// <param name="overrides">Parameter overrides, or null for defaults.</param>
        /// <returns>The law.</returns>
        public IRoutingCostLaw Create(string name, IReadOnlyDictionary<string, double>? overrides = null) =>
            Get(name).Create(overrides);

        /// <summary>Returns a JSON description of all law names and parameter schemas.</summary>
        public string GetSchemaJson()
        {
            SortedDictionary<string, object> root = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (RoutingCostLawDescriptor descriptor in Laws)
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

    internal static class RoutingCostMath
    {
        internal static double Clamp(double value, double min, double max)
        {
            if (!double.IsFinite(value)) return double.IsNaN(value) ? max : value;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        internal static double Blend(double current, double target, double dt, double relaxationTime)
        {
            if (relaxationTime <= 0.0 || dt <= 0.0) return target;
            double blend = 1.0 - Math.Exp(-dt / relaxationTime);
            return current + blend * (target - current);
        }

        internal static double MeanLoadTerm(RoutingCostContext context, int edge, double power)
        {
            double a = Math.Abs(context.Loads[context.EdgeA[edge]]);
            double b = Math.Abs(context.Loads[context.EdgeB[edge]]);
            return 0.5 * (Math.Pow(a, power) + Math.Pow(b, power));
        }
    }

    /// <summary>Constant edge cost.</summary>
    public sealed class StaticCostLaw : IRoutingCostLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "static";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("baseCost", 1.0, 0.0, 1e12, "Constant positive edge cost.", minimumExclusive: true),
        };

        /// <summary>Creates the static cost law.</summary>
        /// <param name="baseCost">Constant positive edge cost.</param>
        public StaticCostLaw(double baseCost = 1.0)
        {
            if (!double.IsFinite(baseCost) || baseCost <= 0.0 || baseCost > 1e12)
                throw new ArgumentOutOfRangeException(nameof(baseCost), "Base cost must be finite and positive.");
            BaseCost = baseCost;
            Parameters = LawParameterResolver.Single("baseCost", baseCost);
        }

        internal StaticCostLaw(IReadOnlyDictionary<string, double> parameters) : this(parameters["baseCost"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Constant edge cost.</summary>
        public double BaseCost { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        /// <inheritdoc />
        public void UpdateCosts(RoutingCostContext context, double dt)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            double cost = RoutingCostMath.Clamp(BaseCost, context.CMin, context.CMax);
            double[] output = context.OutputCosts;
            for (int e = 0; e < context.EdgeCount; e++) output[e] = cost;
        }
    }

    /// <summary>Load-compressed cost rising as either endpoint approaches saturation.</summary>
    public sealed class LoadCompressedCostLaw : IRoutingCostLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "load-compressed";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("baseCost", 1.0, 0.0, 1e12, "Base positive edge cost.", minimumExclusive: true),
            new LawParameter("loadGain", 4.0, 0.0, 1e6, "Multiplier for the powered mean endpoint load magnitude."),
            new LawParameter("power", 2.0, 0.0, 16.0, "Exponent applied to endpoint load magnitudes.", minimumExclusive: true),
            new LawParameter("relaxationTime", 0.0, 0.0, 1e9, "Relaxation time; zero selects instantaneous cost updates."),
        };

        /// <summary>Creates the load-compressed cost law.</summary>
        /// <param name="baseCost">Base positive cost.</param>
        /// <param name="loadGain">Non-negative load multiplier.</param>
        /// <param name="power">Positive load exponent.</param>
        /// <param name="relaxationTime">Non-negative relaxation time (zero = instantaneous).</param>
        public LoadCompressedCostLaw(double baseCost = 1.0, double loadGain = 4.0, double power = 2.0, double relaxationTime = 0.0)
        {
            Validate(baseCost, loadGain, power, relaxationTime, false);
            BaseCost = baseCost;
            LoadGain = loadGain;
            Power = power;
            RelaxationTime = relaxationTime;
            SortedDictionary<string, double> values = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                ["baseCost"] = baseCost,
                ["loadGain"] = loadGain,
                ["power"] = power,
                ["relaxationTime"] = relaxationTime,
            };
            Parameters = new ReadOnlyDictionary<string, double>(values);
        }

        internal LoadCompressedCostLaw(IReadOnlyDictionary<string, double> parameters)
            : this(parameters["baseCost"], parameters["loadGain"], parameters["power"], parameters["relaxationTime"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Base positive cost.</summary>
        public double BaseCost { get; }

        /// <summary>Non-negative load multiplier.</summary>
        public double LoadGain { get; }

        /// <summary>Positive load exponent.</summary>
        public double Power { get; }

        /// <summary>Non-negative relaxation time (zero = instantaneous).</summary>
        public double RelaxationTime { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        internal static void Validate(double baseCost, double loadGain, double power, double relaxationTime, bool requirePositiveRelaxation)
        {
            if (!double.IsFinite(baseCost) || baseCost <= 0.0 || baseCost > 1e12)
                throw new ArgumentOutOfRangeException(nameof(baseCost), "Base cost must be finite and in (0, 1e12].");
            if (!double.IsFinite(loadGain) || loadGain < 0.0 || loadGain > 1e6)
                throw new ArgumentOutOfRangeException(nameof(loadGain), "Load gain must be finite and in [0, 1e6].");
            if (!double.IsFinite(power) || power <= 0.0 || power > 16.0)
                throw new ArgumentOutOfRangeException(nameof(power), "Power must be finite and in (0, 16].");
            bool badRelaxation = requirePositiveRelaxation
                ? !double.IsFinite(relaxationTime) || relaxationTime <= 0.0 || relaxationTime > 1e9
                : !double.IsFinite(relaxationTime) || relaxationTime < 0.0 || relaxationTime > 1e9;
            if (badRelaxation)
            {
                throw new ArgumentOutOfRangeException(nameof(relaxationTime),
                    requirePositiveRelaxation ? "Relaxation time must be finite and in (0, 1e9]." : "Relaxation time must be finite and in [0, 1e9].");
            }
        }

        /// <inheritdoc />
        public void UpdateCosts(RoutingCostContext context, double dt)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            double[] output = context.OutputCosts;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double rawTarget = BaseCost * (1.0 + LoadGain * RoutingCostMath.MeanLoadTerm(context, e, Power));
                double target = RoutingCostMath.Clamp(rawTarget, context.CMin, context.CMax);
                double cost = RoutingCostMath.Blend(context.CurrentCosts[e], target, dt, RelaxationTime);
                output[e] = RoutingCostMath.Clamp(cost, context.CMin, context.CMax);
            }
        }
    }

    /// <summary>Load-compressed cost modulated by wave amplitude on one component.</summary>
    public sealed class WaveModulatedCostLaw : IRoutingCostLaw, IDimensionValidatedLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "wave-modulated";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("baseCost", 1.0, 0.0, 1e12, "Base positive edge cost.", minimumExclusive: true),
            new LawParameter("loadGain", 3.0, 0.0, 1e6, "Multiplier for the powered mean endpoint load magnitude."),
            new LawParameter("waveGain", 1.0, 0.0, 1e6, "Multiplier for the mean absolute wave amplitude at the endpoints."),
            new LawParameter("power", 2.0, 0.0, 16.0, "Exponent applied to endpoint load magnitudes.", minimumExclusive: true),
            new LawParameter("waveChannel", 0.0, 0.0, 15.0, "Component index read as the wave amplitude."),
            new LawParameter("relaxationTime", 0.0, 0.0, 1e9, "Relaxation time; zero selects instantaneous cost updates."),
        };

        /// <summary>Creates the wave-modulated cost law.</summary>
        /// <param name="baseCost">Base positive cost.</param>
        /// <param name="loadGain">Non-negative load multiplier.</param>
        /// <param name="waveGain">Non-negative wave multiplier.</param>
        /// <param name="power">Positive load exponent.</param>
        /// <param name="waveChannel">Component index read as wave amplitude.</param>
        /// <param name="relaxationTime">Non-negative relaxation time (zero = instantaneous).</param>
        public WaveModulatedCostLaw(double baseCost = 1.0, double loadGain = 3.0, double waveGain = 1.0, double power = 2.0,
            int waveChannel = 0, double relaxationTime = 0.0)
        {
            LoadCompressedCostLaw.Validate(baseCost, loadGain, power, relaxationTime, false);
            if (!double.IsFinite(waveGain) || waveGain < 0.0 || waveGain > 1e6)
                throw new ArgumentOutOfRangeException(nameof(waveGain), "Wave gain must be finite and in [0, 1e6].");
            if (waveChannel < 0 || waveChannel > 15)
                throw new ArgumentOutOfRangeException(nameof(waveChannel), "Wave channel must be in [0, 15].");
            BaseCost = baseCost;
            LoadGain = loadGain;
            WaveGain = waveGain;
            Power = power;
            WaveChannel = waveChannel;
            RelaxationTime = relaxationTime;
            SortedDictionary<string, double> values = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                ["baseCost"] = baseCost,
                ["loadGain"] = loadGain,
                ["power"] = power,
                ["relaxationTime"] = relaxationTime,
                ["waveChannel"] = waveChannel,
                ["waveGain"] = waveGain,
            };
            Parameters = new ReadOnlyDictionary<string, double>(values);
        }

        internal WaveModulatedCostLaw(IReadOnlyDictionary<string, double> parameters)
            : this(parameters["baseCost"], parameters["loadGain"], parameters["waveGain"], parameters["power"],
                CheckedChannel(parameters["waveChannel"]), parameters["relaxationTime"]) { }

        private static int CheckedChannel(double value)
        {
            if (value != Math.Truncate(value) || value < 0.0 || value > 15.0)
                throw new SimConfigException("Parameter 'waveChannel' of law 'wave-modulated' must be an integer in [0, 15].");
            return (int)value;
        }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Base positive cost.</summary>
        public double BaseCost { get; }

        /// <summary>Non-negative load multiplier.</summary>
        public double LoadGain { get; }

        /// <summary>Non-negative wave multiplier.</summary>
        public double WaveGain { get; }

        /// <summary>Positive load exponent.</summary>
        public double Power { get; }

        /// <summary>Component index read as wave amplitude.</summary>
        public int WaveChannel { get; }

        /// <summary>Non-negative relaxation time (zero = instantaneous).</summary>
        public double RelaxationTime { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        void IDimensionValidatedLaw.ValidateDimension(int dimension)
        {
            if (WaveChannel >= dimension)
                throw new ArgumentException($"Routing-cost law '{LawName}' waveChannel {WaveChannel} is outside dimension {dimension}.");
        }

        /// <inheritdoc />
        public void UpdateCosts(RoutingCostContext context, double dt)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            if (WaveChannel >= context.Dimension)
                throw new SimulationException($"Wave channel {WaveChannel} is outside dimension {context.Dimension}.");
            double[] output = context.OutputCosts;
            double[] state = context.State;
            int d = context.Dimension;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                int a = context.EdgeA[e];
                int b = context.EdgeB[e];
                double loadTerm = RoutingCostMath.MeanLoadTerm(context, e, Power);
                double amplitude = 0.5 * (Math.Abs(state[a * d + WaveChannel]) + Math.Abs(state[b * d + WaveChannel]));
                double rawTarget = BaseCost * (1.0 + LoadGain * loadTerm + WaveGain * amplitude);
                double target = RoutingCostMath.Clamp(rawTarget, context.CMin, context.CMax);
                double cost = RoutingCostMath.Blend(context.CurrentCosts[e], target, dt, RelaxationTime);
                output[e] = RoutingCostMath.Clamp(cost, context.CMin, context.CMax);
            }
        }
    }

    /// <summary>Stateful relaxed load-compressed cost with its own positive time constant.</summary>
    public sealed class StatefulRelaxedCostLaw : IRoutingCostLaw
    {
        /// <summary>Registry name.</summary>
        public const string LawName = "stateful-relaxed";

        internal static readonly IReadOnlyList<LawParameter> ParameterSchema = new[]
        {
            new LawParameter("baseCost", 1.0, 0.0, 1e12, "Base positive edge cost.", minimumExclusive: true),
            new LawParameter("loadGain", 4.0, 0.0, 1e6, "Multiplier for the powered mean endpoint load magnitude."),
            new LawParameter("power", 2.0, 0.0, 16.0, "Exponent applied to endpoint load magnitudes.", minimumExclusive: true),
            new LawParameter("relaxationTime", 1.0, 0.0, 1e9, "Relaxation time constant (strictly positive).", minimumExclusive: true),
        };

        /// <summary>Creates the stateful relaxed cost law.</summary>
        /// <param name="baseCost">Base positive cost.</param>
        /// <param name="loadGain">Non-negative load multiplier.</param>
        /// <param name="power">Positive load exponent.</param>
        /// <param name="relaxationTime">Strictly positive relaxation time constant.</param>
        public StatefulRelaxedCostLaw(double baseCost = 1.0, double loadGain = 4.0, double power = 2.0, double relaxationTime = 1.0)
        {
            LoadCompressedCostLaw.Validate(baseCost, loadGain, power, relaxationTime, true);
            BaseCost = baseCost;
            LoadGain = loadGain;
            Power = power;
            RelaxationTime = relaxationTime;
            SortedDictionary<string, double> values = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                ["baseCost"] = baseCost,
                ["loadGain"] = loadGain,
                ["power"] = power,
                ["relaxationTime"] = relaxationTime,
            };
            Parameters = new ReadOnlyDictionary<string, double>(values);
        }

        internal StatefulRelaxedCostLaw(IReadOnlyDictionary<string, double> parameters)
            : this(parameters["baseCost"], parameters["loadGain"], parameters["power"], parameters["relaxationTime"]) { }

        /// <inheritdoc />
        public string Name => LawName;

        /// <summary>Base positive cost.</summary>
        public double BaseCost { get; }

        /// <summary>Non-negative load multiplier.</summary>
        public double LoadGain { get; }

        /// <summary>Positive load exponent.</summary>
        public double Power { get; }

        /// <summary>Strictly positive relaxation time constant.</summary>
        public double RelaxationTime { get; }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, double> Parameters { get; }

        /// <inheritdoc />
        public void UpdateCosts(RoutingCostContext context, double dt)
        {
            if (context is null) throw new ArgumentNullException(nameof(context));
            double[] output = context.OutputCosts;
            for (int e = 0; e < context.EdgeCount; e++)
            {
                double rawTarget = BaseCost * (1.0 + LoadGain * RoutingCostMath.MeanLoadTerm(context, e, Power));
                double target = RoutingCostMath.Clamp(rawTarget, context.CMin, context.CMax);
                double cost = RoutingCostMath.Blend(context.CurrentCosts[e], target, dt, RelaxationTime);
                output[e] = RoutingCostMath.Clamp(cost, context.CMin, context.CMax);
            }
        }
    }
}
