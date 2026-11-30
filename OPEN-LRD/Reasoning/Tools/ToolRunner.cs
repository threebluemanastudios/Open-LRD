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
        private readonly Dictionary<string, int> callsByFunction = new Dictionary<string, int>(StringComparer.Ordinal);
        private int callCount;

        /// <summary>Creates a runner for one RC run. Counters start at zero.</summary>
        /// <param name="allowlist">The loaded allowlist. Required: there is no default.</param>
        public ToolRunner(ToolAllowlist allowlist)
        {
            this.allowlist = allowlist ?? throw new ArgumentNullException(nameof(allowlist));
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

        private static bool TryConvert(JsonElement e, Type target, out object? value)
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
                return false;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static string TypeName(Type t) =>
            t == typeof(string) ? "a string" : t == typeof(int) ? "an integer" : t == typeof(double) ? "a number" : t == typeof(bool) ? "true or false" : t.Name;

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
