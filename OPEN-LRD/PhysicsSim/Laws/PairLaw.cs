using System;
using System.Collections.Generic;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Central pair interaction between two bodies. Force is repulsive-positive: a positive value pushes the
    /// bodies apart. Potential satisfies Force = -dU/dr.
    /// </summary>
    public interface IPairLaw
    {
        /// <summary>Human-readable law name, recorded in run summaries.</summary>
        string Name { get; }

        /// <summary>Radial force magnitude at separation r (positive = repulsive).</summary>
        /// <param name="r">Separation, strictly positive.</param>
        /// <param name="m1">Property of the first body (mass or charge).</param>
        /// <param name="m2">Property of the second body (mass or charge).</param>
        double Force(double r, double m1, double m2);

        /// <summary>Pair potential energy at separation r.</summary>
        /// <param name="r">Separation, strictly positive.</param>
        /// <param name="m1">Property of the first body.</param>
        /// <param name="m2">Property of the second body.</param>
        double Potential(double r, double m1, double m2);
    }

    /// <summary>
    /// Checks that a pair law's <see cref="IPairLaw.Force"/> agrees with the negative derivative of its
    /// <see cref="IPairLaw.Potential"/> (F = -dU/dr), using a central finite difference. Intended for custom laws,
    /// which the energy diagnostics assume are consistent.
    /// </summary>
    public static class PairLawConsistency
    {
        /// <summary>
        /// Relative mismatch between F(r) and -dU/dr at one separation.
        /// Returns |F + dU/dr| / max(|F|, |dU/dr|), 0 when both are exactly zero, or NaN if a result is non-finite.
        /// </summary>
        /// <param name="law">Law to check. Must not be null.</param>
        /// <param name="r">Separation, strictly positive and finite.</param>
        /// <param name="m1">Property of the first body.</param>
        /// <param name="m2">Property of the second body.</param>
        /// <returns>Relative mismatch, non-negative and finite, or NaN for a non-finite law result.</returns>
        public static double RelativeMismatch(IPairLaw law, double r, double m1, double m2)
        {
            if (law is null) throw new ArgumentNullException(nameof(law));
            if (!double.IsFinite(r) || r <= 0.0) throw new ArgumentOutOfRangeException(nameof(r));

            double h = 1e-5 * r;
            double above = law.Potential(r + h, m1, m2);
            double below = law.Potential(r - h, m1, m2);
            double dUdr = (above - below) / (2.0 * h);
            double f = law.Force(r, m1, m2);
            if (!double.IsFinite(above) || !double.IsFinite(below) || !double.IsFinite(dUdr) || !double.IsFinite(f))
                return double.NaN;
            double scale = Math.Max(Math.Abs(f), Math.Abs(dUdr));
            if (scale == 0.0) return 0.0;
            return Math.Abs(f + dUdr) / scale;
        }

        /// <summary>
        /// Verifies F = -dU/dr at each separation and throws if any relative mismatch exceeds the tolerance.
        /// The default tolerance covers the O(h^2) error of the central difference at h = 1e-5 r.
        /// </summary>
        /// <param name="law">Law to check.</param>
        /// <param name="radii">Separations to test, each strictly positive and finite.</param>
        /// <param name="m1">Property of the first body.</param>
        /// <param name="m2">Property of the second body.</param>
        /// <param name="relTolerance">Maximum allowed relative mismatch, positive and finite.</param>
        /// <returns>The largest relative mismatch found.</returns>
        /// <exception cref="InvalidOperationException">Thrown when a separation exceeds the tolerance.</exception>
        public static double Verify(IPairLaw law, IEnumerable<double> radii, double m1, double m2, double relTolerance = 1e-6)
        {
            if (radii is null) throw new ArgumentNullException(nameof(radii));
            if (!double.IsFinite(relTolerance) || relTolerance <= 0.0) throw new ArgumentOutOfRangeException(nameof(relTolerance));

            double worst = 0.0;
            foreach (double r in radii)
            {
                double mismatch = RelativeMismatch(law, r, m1, m2);
                if (!double.IsFinite(mismatch))
                {
                    throw new InvalidOperationException(
                        $"Law '{law.Name}' produced a non-finite consistency result at r = {r:G6}.");
                }
                if (mismatch > relTolerance)
                {
                    throw new InvalidOperationException(
                        $"Law '{law.Name}' is inconsistent at r = {r:G6}: relative mismatch {mismatch:E2} exceeds {relTolerance:E2} (Force != -dPotential/dr).");
                }
                worst = Math.Max(worst, mismatch);
            }
            return worst;
        }
    }

    /// <summary>Newtonian gravity: F = -G m1 m2 / r^2 (attractive), U = -G m1 m2 / r.</summary>
    public sealed class NewtonianGravity : IPairLaw
    {
        /// <summary>Creates the law with gravitational constant G (finite, positive).</summary>
        /// <param name="g">Gravitational constant.</param>
        public NewtonianGravity(double g = 1.0)
        {
            if (!double.IsFinite(g) || g <= 0.0) throw new ArgumentOutOfRangeException(nameof(g));
            G = g;
        }

        /// <summary>Gravitational constant.</summary>
        public double G { get; }

        /// <inheritdoc />
        public string Name => "Newtonian gravity";

        /// <inheritdoc />
        public double Force(double r, double m1, double m2) => -G * m1 * m2 / (r * r);

        /// <inheritdoc />
        public double Potential(double r, double m1, double m2) => -G * m1 * m2 / r;
    }

    /// <summary>Coulomb interaction with the two "masses" read as charges: F = k q1 q2 / r^2, U = k q1 q2 / r.</summary>
    public sealed class Coulomb : IPairLaw
    {
        /// <summary>Creates the law with Coulomb constant k (finite, positive).</summary>
        /// <param name="k">Coulomb constant.</param>
        public Coulomb(double k = 1.0)
        {
            if (!double.IsFinite(k) || k <= 0.0) throw new ArgumentOutOfRangeException(nameof(k));
            K = k;
        }

        /// <summary>Coulomb constant.</summary>
        public double K { get; }

        /// <inheritdoc />
        public string Name => "Coulomb";

        /// <inheritdoc />
        public double Force(double r, double m1, double m2) => K * m1 * m2 / (r * r);

        /// <inheritdoc />
        public double Potential(double r, double m1, double m2) => K * m1 * m2 / r;
    }
}
