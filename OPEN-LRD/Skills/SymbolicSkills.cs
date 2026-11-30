using System;
using System.Collections.Generic;
using System.Globalization;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.Skills
{
    /// <summary>
    /// String-in, string-out symbolic operations for the function dispatcher. Every argument and result is a plain
    /// string or number, so each method is dispatchable with persistable types. Expressions are parsed by
    /// <see cref="ExpressionParser"/>, which enforces the length, nesting, node, and identifier limits.
    /// </summary>
    public static class SymbolicSkills
    {
        /// <summary>Maximum derivative order accepted by <see cref="Differentiate"/>.</summary>
        public const int MaximumDerivativeOrder = 8;

        /// <summary>Simplifies an expression.</summary>
        /// <param name="expression">Expression text.</param>
        /// <returns>The simplified expression.</returns>
        public static string Simplify(string expression)
        {
            return SymbolicCalculus.Simplify(Parse(expression)).ToString();
        }

        /// <summary>Expands products and powers of sums.</summary>
        /// <param name="expression">Expression text.</param>
        /// <returns>The expanded expression.</returns>
        public static string Expand(string expression)
        {
            return Algebra.ExpandToString(expression);
        }

        /// <summary>Factors a polynomial in one variable.</summary>
        /// <param name="expression">Expression text.</param>
        /// <param name="variable">Variable name.</param>
        /// <returns>The factored form.</returns>
        public static string Factor(string expression, string variable)
        {
            return Algebra.FactorToString(expression, variable);
        }

        /// <summary>Substitutes a numeric value for a variable and simplifies.</summary>
        /// <param name="expression">Expression text.</param>
        /// <param name="variable">Variable name.</param>
        /// <param name="value">Value to substitute.</param>
        /// <returns>The resulting expression.</returns>
        public static string Substitute(string expression, string variable, double value)
        {
            RequireVariable(variable);
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite.");
            return SymbolicCalculus.Simplify(Algebra.Substitute(Parse(expression), variable, value)).ToString();
        }

        /// <summary>Differentiates an expression with respect to one variable.</summary>
        /// <param name="expression">Expression text.</param>
        /// <param name="variable">Variable name.</param>
        /// <param name="order">Derivative order, 1 to <see cref="MaximumDerivativeOrder"/>.</param>
        /// <returns>The derivative, simplified.</returns>
        public static string Differentiate(string expression, string variable, int order)
        {
            RequireVariable(variable);
            if (order < 1 || order > MaximumDerivativeOrder)
                throw new ArgumentOutOfRangeException(nameof(order), $"Order must be between 1 and {MaximumDerivativeOrder}.");
            return SymbolicCalculus.Simplify(SymbolicCalculus.Differentiate(Parse(expression), variable, order)).ToString();
        }

        /// <summary>Computes an indefinite integral in closed form, when the integrator supports the expression.</summary>
        /// <param name="expression">Expression text.</param>
        /// <param name="variable">Variable name.</param>
        /// <returns>The antiderivative without a constant of integration.</returns>
        /// <exception cref="InvalidOperationException">No closed form is available for this expression.</exception>
        public static string Integrate(string expression, string variable)
        {
            RequireVariable(variable);
            if (!SymbolicCalculus.TryIntegrate(Parse(expression), variable, out Expression? result) || result is null)
                throw new InvalidOperationException("No closed-form antiderivative is available for this expression.");
            return SymbolicCalculus.Simplify(result).ToString();
        }

        /// <summary>Evaluates an expression for one variable value.</summary>
        /// <param name="expression">Expression text.</param>
        /// <param name="variable">Variable name.</param>
        /// <param name="value">Value of the variable.</param>
        /// <returns>The numeric result, formatted round-trip.</returns>
        public static string EvaluateAt(string expression, string variable, double value)
        {
            RequireVariable(variable);
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite.");
            double result = SymbolicCalculus.Evaluate(Parse(expression), variable, value);
            if (!double.IsFinite(result)) throw new ArithmeticException("The expression does not evaluate to a finite number at this value.");
            return result.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>Returns the degree-zero coefficients of a polynomial in one variable, lowest degree first.</summary>
        /// <param name="expression">Expression text.</param>
        /// <param name="variable">Variable name.</param>
        /// <returns>Comma-separated coefficients.</returns>
        public static string PolynomialCoefficients(string expression, string variable)
        {
            RequireVariable(variable);
            if (!SymbolicCalculus.TryGetPolynomial(Parse(expression), variable, out double[] coefficients))
                throw new InvalidOperationException("The expression is not a polynomial in the given variable.");
            var parts = new List<string>(coefficients.Length);
            foreach (double c in coefficients) parts.Add(c.ToString("R", CultureInfo.InvariantCulture));
            return string.Join(",", parts);
        }

        private static readonly System.Text.RegularExpressions.Regex VariableRule =
            new System.Text.RegularExpressions.Regex("^[A-Za-z][A-Za-z0-9_]{0,127}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        // A variable must start with a letter and use letters, digits, or underscores. Checked before parsing.
        private static void RequireVariable(string variable)
        {
            if (variable is null) throw new ArgumentNullException(nameof(variable));
            ExpressionParser.ValidateVariableIdentifier(variable);
            if (!VariableRule.IsMatch(variable)) throw new ArgumentException("Variable must start with a letter and contain only letters, digits, or underscores.", nameof(variable));
        }

        private static Expression Parse(string expression)
        {
            if (expression is null) throw new ArgumentNullException(nameof(expression));
            return ExpressionParser.Parse(expression);
        }
    }
}
