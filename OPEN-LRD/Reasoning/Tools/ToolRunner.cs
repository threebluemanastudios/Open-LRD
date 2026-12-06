using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using OPEN_LRD.Skills;

namespace OPEN_LRD.Reasoning.Tools
{
    /// <summary>Outcome of one tool call, ready to be formatted as a result block.</summary>
    public sealed class ToolOutcome
    {
        /// <summary>Creates an outcome.</summary>
        public ToolOutcome(bool ok, string payload, string function)
        {
            Ok = ok;
            Payload = payload;
            Function = function;
        }

        /// <summary>True when the call ran.</summary>
        public bool Ok { get; }

        /// <summary>Result value on success, or the refusal reason on failure.</summary>
        public string Payload { get; }

        /// <summary>Registry key requested.</summary>
        public string Function { get; }
    }

    /// <summary>
    /// Runs model tool calls. Every call is checked, in order, against: the loaded allowlist, the per-run call
    /// limit for that function, the function's registered signature, and the argument types. A refusal is returned as
    /// an error result, never thrown, so the model can see why a call failed. Results are capped in size.
    /// </summary>
    public sealed class ToolRunner
    {
        /// <summary>Largest result payload fed back to the model, in characters.</summary>
        public const int MaximumResultChars = 4_096;

        /// <summary>Largest number of calls in one model turn.</summary>
        public const int MaximumCallsPerTurn = 8;

        private readonly ToolAllowlist allowlist;
        private readonly DictionaryToolPolicy policy;
        private readonly Dictionary<string, int> callsByFunction = new Dictionary<string, int>(StringComparer.Ordinal);
        private int callCount;

        /// <summary>Creates a runner for one RC run with read-only effects. Counters start at zero.</summary>
        /// <param name="allowlist">The loaded allowlist. Required: there is no default.</param>
        public ToolRunner(ToolAllowlist allowlist)
            : this(allowlist, null)
        {
        }

        /// <summary>Creates a runner for one RC run with an explicit effect policy. Counters start at zero.</summary>
        /// <param name="allowlist">The loaded allowlist. Required: there is no default.</param>
        /// <param name="policy">Effect policy. A null policy permits read effects only (fail closed).</param>
        public ToolRunner(ToolAllowlist allowlist, DictionaryToolPolicy? policy)
        {
            this.allowlist = allowlist ?? throw new ArgumentNullException(nameof(allowlist));
            this.policy = policy ?? DictionaryToolPolicy.ReadOnly;
        }

        /// <summary>Total calls dispatched or refused in this run.</summary>
        public int CallCount => callCount;

        /// <summary>Runs one call.</summary>
        /// <param name="call">Parsed call.</param>
        public ToolOutcome Run(ToolCall call)
        {
            ArgumentNullException.ThrowIfNull(call);
            ToolAllowEntry? entry = allowlist.Find(call.Name);
            if (entry is null) return Refuse(call.Name, "function is not on the allowlist");
            if (!policy.Allows(entry.Effect)) return Refuse(call.Name, $"the '{entry.Effect}' tool tier is disabled");

            callsByFunction.TryGetValue(call.Name, out int used);
            if (used >= entry.MaxCallsPerRun) return Refuse(call.Name, "per-run call limit reached");
            callCount++;
            callsByFunction[call.Name] = used + 1;

            MethodInfo method;
            try
            {
                method = ResolveMethod(call.Name);
            }
            catch (InvalidOperationException e)
            {
                return Refuse(call.Name, e.Message);
            }

            ParameterInfo[] parameters = method.GetParameters();
            object?[] values = new object?[parameters.Length];
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < parameters.Length; i++)
            {
                ParameterInfo p = parameters[i];
                if (!call.Args.TryGetValue(p.Name ?? "", out JsonElement raw))
                    return Refuse(call.Name, $"missing argument '{p.Name}'");
                usedNames.Add(p.Name!);
                if (!TryConvert(raw, p.ParameterType, out object? value))
                    return Refuse(call.Name, $"argument '{p.Name}' must be {TypeName(p.ParameterType)}");
                values[i] = value;
            }
            foreach (string name in call.Args.Keys)
            {
                if (!usedNames.Contains(name)) return Refuse(call.Name, $"unknown argument '{name}'");
            }

            try
            {
                object? result = method.Invoke(null, values);
                string text = FormatValue(result);
                return new ToolOutcome(true, text, call.Name);
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                return Refuse(call.Name, e.InnerException.Message);
            }
        }

        /// <summary>Formats an outcome as a result block with the size cap applied.</summary>
        public static string Format(int id, ToolOutcome outcome) =>
            ToolCallProtocol.FormatResult(id, outcome.Ok, outcome.Payload, MaximumResultChars);

        private ToolOutcome Refuse(string function, string reason) => new ToolOutcome(false, reason, function);

        // Resolves a registry key to its public static method on the skills class. Only registered keys resolve.
        private static MethodInfo ResolveMethod(string key)
        {
            var match = MathFunctionDispatcher.GetFunctionCapabilities()
                .Where(c => string.Equals(c.FunctionKey, key, StringComparison.Ordinal))
                .ToList();
            if (match.Count != 1) throw new InvalidOperationException("function is not registered");
            string[] parts = key.Split('.');
            if (parts.Length != 2) throw new InvalidOperationException("function key is malformed");
            Type? type = typeof(SymbolicSkills).Assembly.GetType("OPEN_LRD.Skills." + parts[0]);
            if (type is null) throw new InvalidOperationException("skills class not found");
            IEnumerable<MethodInfo> methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == parts[1]);
            MethodInfo[] candidates = methods.Where(m => m.GetParameters().Length == match[0].ParameterTypes.Count).ToArray();
            if (candidates.Length != 1) throw new InvalidOperationException("function overload is ambiguous");
            return candidates[0];
        }

        internal static bool TryConvert(JsonElement e, Type target, out object? value)
        {
            value = null;
            try
            {
                if (target == typeof(string))
                {
                    if (e.ValueKind != JsonValueKind.String) return false;
                    value = e.GetString();
                    return true;
                }
                if (target == typeof(int))
                {
                    if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out int i)) return false;
                    value = i;
                    return true;
                }
                if (target == typeof(double))
                {
                    if (e.ValueKind != JsonValueKind.Number) return false;
                    value = e.GetDouble();
                    return true;
                }
                if (target == typeof(bool))
                {
                    if (e.ValueKind != JsonValueKind.True && e.ValueKind != JsonValueKind.False) return false;
                    value = e.GetBoolean();
                    return true;
                }
                if (target == typeof(Guid))
                {
                    if (e.ValueKind != JsonValueKind.String) return false;
                    if (!Guid.TryParse(e.GetString(), out Guid id) || id == Guid.Empty) return false;
                    value = id;
                    return true;
                }
                if (target == typeof(char))
                {
                    if (e.ValueKind != JsonValueKind.String) return false;
                    string? text = e.GetString();
                    if (text is null || text.Length != 1) return false;
                    value = text[0];
                    return true;
                }
                if (target.IsEnum)
                {
                    if (e.ValueKind != JsonValueKind.String) return false;
                    string? name = e.GetString();
                    if (string.IsNullOrWhiteSpace(name)) return false;
                    if (long.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return false;
                    if (!Enum.TryParse(target, name, ignoreCase: true, out object? parsed) || parsed is null) return false;
                    if (!Enum.IsDefined(target, parsed)) return false;
                    value = parsed;
                    return true;
                }
                if (target == typeof(string[]))
                {
                    if (e.ValueKind != JsonValueKind.Array) return false;
                    var items = new List<string>();
                    foreach (JsonElement item in e.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String) return false;
                        items.Add(item.GetString()!);
                    }
                    value = items.ToArray();
                    return true;
                }
                return false;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static string TypeName(Type t) =>
            t == typeof(string) ? "a string"
            : t == typeof(int) ? "an integer"
            : t == typeof(double) ? "a number"
            : t == typeof(bool) ? "true or false"
            : t == typeof(Guid) ? "a GUID"
            : t == typeof(char) ? "a single character"
            : t == typeof(string[]) ? "an array of strings"
            : t.IsEnum ? "a valid " + t.Name + " name"
            : t.Name;

        private static string FormatValue(object? value) => value switch
        {
            null => "",
            string s => s,
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
    }
}
