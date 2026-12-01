using System;
using System.Collections.Generic;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim.Headless;
using OPEN_LRD.Skills;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// A pair law defined by expression text from a graph law node. The text has two non-empty lines:
    /// line 1 is the force magnitude F(r, m1, m2) (positive = repulsive, as in <see cref="IPairLaw"/>),
    /// line 2 is the potential U(r, m1, m2). Allowed variables are r, m1 and m2. Constants are written inline.
    /// </summary>
    public sealed class ExpressionPairLaw : IPairLaw
    {
        private readonly Expression _force;
        private readonly Expression _potential;
        private readonly Dictionary<string, double> _variables = new Dictionary<string, double>(3);

        /// <summary>Name of the law, as given by its graph label.</summary>
        public string Name { get; }

        private ExpressionPairLaw(string name, Expression force, Expression potential)
        {
            Name = name;
            _force = force;
            _potential = potential;
        }

        /// <summary>
        /// Parses and checks law text. Each expression is evaluated at several radii and mass pairs, and the force
        /// must agree with the negative potential derivative, so singularities and unknown variables are rejected at load time.
        /// </summary>
        /// <param name="label">Graph label of the law node, used for error messages and as <see cref="Name"/>.</param>
        /// <param name="text">Law text, two lines: force, then potential.</param>
        /// <returns>The parsed law.</returns>
        /// <exception cref="SimConfigException">The text is not two non-empty lines, does not parse, uses other variables, or fails finite/consistency sampling.</exception>
        public static ExpressionPairLaw Parse(string label, string text)
        {
            if (text is null) throw new SimConfigException($"Law '{label}' has no text.");
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Length != 2 || string.IsNullOrWhiteSpace(lines[0]) || string.IsNullOrWhiteSpace(lines[1]))
                throw new SimConfigException($"Law '{label}' must have exactly two non-empty lines: force, then potential.");

            Expression force = ParseLine(label, "force", lines[0]);
            Expression potential = ParseLine(label, "potential", lines[1]);
            ExpressionPairLaw law = new ExpressionPairLaw(label, force, potential);

            double[] radii = { 0.25, 0.5, 1.0, 2.0, 4.0, 16.0, 64.0 };
            (double M1, double M2)[] massPairs = { (1.0, 1.0), (2.5, 0.7), (0.5, 3.0) };

            try
            {
                foreach (double r in radii)
                {
                    foreach ((double m1, double m2) in massPairs)
                    {
                        double f = law.Force(r, m1, m2);
                        double u = law.Potential(r, m1, m2);
                        if (!double.IsFinite(f) || !double.IsFinite(u))
                            throw new SimConfigException($"Law '{label}' is not finite at r = {r:G17}, m1 = {m1:G17}, m2 = {m2:G17}.");
                    }
                }
                foreach ((double m1, double m2) in massPairs)
                {
                    PairLawConsistency.Verify(law, radii, m1, m2);
                }
            }
            catch (SimConfigException) { throw; }
            catch (ArgumentException ex)
            {
                throw new SimConfigException($"Law '{label}' uses an unknown variable: {ex.Message}");
            }
            catch (Exception ex) when (ex is DivideByZeroException or OverflowException)
            {
                throw new SimConfigException($"Law '{label}' failed finite sampling: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                throw new SimConfigException($"Law '{label}' failed consistency sampling: {ex.Message}");
            }
            return law;
        }

        /// <summary>Force magnitude at distance r.</summary>
        /// <param name="r">Distance between the particles. Must be positive.</param>
        /// <param name="m1">Mass of the first particle.</param>
        /// <param name="m2">Mass of the second particle.</param>
        /// <returns>The force magnitude.</returns>
        public double Force(double r, double m1, double m2) => Evaluate(_force, r, m1, m2);

        /// <summary>Potential energy at distance r.</summary>
        /// <param name="r">Distance between the particles. Must be positive.</param>
        /// <param name="m1">Mass of the first particle.</param>
        /// <param name="m2">Mass of the second particle.</param>
        /// <returns>The potential energy.</returns>
        public double Potential(double r, double m1, double m2) => Evaluate(_potential, r, m1, m2);

        private double Evaluate(Expression expression, double r, double m1, double m2)
        {
            _variables["r"] = r;
            _variables["m1"] = m1;
            _variables["m2"] = m2;
            return Math_4.Evaluate(expression, _variables);
        }

        private static Expression ParseLine(string label, string role, string line)
        {
            try
            {
                return Math_3.Parse(line.Trim());
            }
            catch (FormatException ex)
            {
                throw new SimConfigException($"Law '{label}' {role} does not parse: {ex.Message}");
            }
        }
    }
}
