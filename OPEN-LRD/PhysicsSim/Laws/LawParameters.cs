using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using OPEN_LRD.PhysicsSim.Headless;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Describes one named numeric parameter of a wave or routing-cost law: its default, inclusive or
    /// exclusive bounds, and a short description used by generated JSON schemas.
    /// </summary>
    public sealed class LawParameter
    {
        /// <summary>Creates a parameter description.</summary>
        /// <param name="name">Parameter name.</param>
        /// <param name="defaultValue">Default value.</param>
        /// <param name="minimum">Lower bound.</param>
        /// <param name="maximum">Upper bound.</param>
        /// <param name="description">Human-readable description.</param>
        /// <param name="minimumExclusive">True when the lower bound itself is not allowed.</param>
        /// <param name="maximumExclusive">True when the upper bound itself is not allowed.</param>
        public LawParameter(string name, double defaultValue, double minimum, double maximum, string description,
            bool minimumExclusive = false, bool maximumExclusive = false)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Parameter name must be non-empty.", nameof(name));
            if (!double.IsFinite(defaultValue)) throw new ArgumentOutOfRangeException(nameof(defaultValue));
            if (!double.IsFinite(minimum) || !double.IsFinite(maximum)) throw new ArgumentOutOfRangeException(nameof(minimum));
            if (minimum > maximum) throw new ArgumentOutOfRangeException(nameof(minimum), "Minimum must not exceed maximum.");
            if (minimum == maximum && (minimumExclusive || maximumExclusive))
                throw new ArgumentOutOfRangeException(nameof(minimum), "An exclusive bound cannot be empty.");
            Name = name;
            DefaultValue = defaultValue;
            Minimum = minimum;
            Maximum = maximum;
            MinimumExclusive = minimumExclusive;
            MaximumExclusive = maximumExclusive;
            Description = description ?? string.Empty;
            if (!Contains(defaultValue))
                throw new ArgumentOutOfRangeException(nameof(defaultValue), "Default value must satisfy the parameter bounds.");
        }

        /// <summary>Parameter name.</summary>
        public string Name { get; }

        /// <summary>Default value.</summary>
        public double DefaultValue { get; }

        /// <summary>Lower bound.</summary>
        public double Minimum { get; }

        /// <summary>Upper bound.</summary>
        public double Maximum { get; }

        /// <summary>True when the lower bound itself is not allowed.</summary>
        public bool MinimumExclusive { get; }

        /// <summary>True when the upper bound itself is not allowed.</summary>
        public bool MaximumExclusive { get; }

        /// <summary>Human-readable description.</summary>
        public string Description { get; }

        /// <summary>Returns true when <paramref name="value"/> is finite and inside the bounds.</summary>
        /// <param name="value">Value to test.</param>
        public bool Contains(double value)
        {
            if (!double.IsFinite(value)) return false;
            bool aboveMin = MinimumExclusive ? value > Minimum : value >= Minimum;
            bool belowMax = MaximumExclusive ? value < Maximum : value <= Maximum;
            return aboveMin && belowMax;
        }
    }

    /// <summary>Shared validation and canonical formatting for named law parameters.</summary>
    internal static class LawParameterResolver
    {
        internal static IReadOnlyDictionary<string, double> Resolve(string lawName, IReadOnlyList<LawParameter> schema,
            IReadOnlyDictionary<string, double>? overrides)
        {
            Dictionary<string, LawParameter> byName = new Dictionary<string, LawParameter>(schema.Count, StringComparer.Ordinal);
            foreach (LawParameter parameter in schema) byName.Add(parameter.Name, parameter);

            if (overrides is not null)
            {
                foreach (string key in overrides.Keys)
                {
                    if (!byName.ContainsKey(key))
                        throw new SimConfigException($"Unknown parameter '{key}' for law '{lawName}'.");
                }
            }

            SortedDictionary<string, double> resolved = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (LawParameter parameter in schema)
            {
                double value = parameter.DefaultValue;
                if (overrides is not null && overrides.TryGetValue(parameter.Name, out double overrideValue))
                    value = overrideValue;
                if (!double.IsFinite(value))
                    throw new SimConfigException($"Parameter '{parameter.Name}' of law '{lawName}' must be finite.");
                if (!parameter.Contains(value))
                {
                    string lower = parameter.MinimumExclusive ? "(" : "[";
                    string upper = parameter.MaximumExclusive ? ")" : "]";
                    throw new SimConfigException(
                        $"Parameter '{parameter.Name}' of law '{lawName}' is outside {lower}" +
                        $"{parameter.Minimum.ToString("R", CultureInfo.InvariantCulture)}, " +
                        $"{parameter.Maximum.ToString("R", CultureInfo.InvariantCulture)}] (got {value.ToString("R", CultureInfo.InvariantCulture)}).");
                }
                resolved.Add(parameter.Name, value);
            }
            return new ReadOnlyDictionary<string, double>(resolved);
        }

        internal static IReadOnlyDictionary<string, double> Single(string name, double value)
        {
            SortedDictionary<string, double> values = new SortedDictionary<string, double>(StringComparer.Ordinal)
            {
                [name] = value,
            };
            return new ReadOnlyDictionary<string, double>(values);
        }

        internal static string CanonicalForm(IReadOnlyDictionary<string, double> parameters)
        {
            return string.Join(",", parameters
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key + "=" + pair.Value.ToString("R", CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>
    /// Validation hook for laws that require a specific lattice dimension (for example even dimension for
    /// real/imaginary component pairs).
    /// </summary>
    internal interface IDimensionValidatedLaw
    {
        void ValidateDimension(int dimension);
    }
}
