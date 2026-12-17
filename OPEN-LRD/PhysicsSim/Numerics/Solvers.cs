using System;
using System.Numerics;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>Result of an iterative linear solve.</summary>
    /// <param name="Solution">Approximate solution x of A x = b.</param>
    /// <param name="Iterations">Number of CG iterations performed.</param>
    /// <param name="ResidualNorm">Final Euclidean norm of b - A x.</param>
    /// <param name="Converged">True when the residual met the tolerance.</param>
    public readonly record struct CgResult(double[] Solution, int Iterations, double ResidualNorm, bool Converged);

    /// <summary>Conjugate gradient solver for symmetric positive-definite operators.</summary>
    public static class ConjugateGradient
    {
        /// <summary>
        /// Solves A x = b with unpreconditioned conjugate gradients. The operator must be symmetric positive definite.
        /// </summary>
        /// <param name="apply">Computes A v for a vector v. Must not modify its argument.</param>
        /// <param name="b">Right-hand side.</param>
        /// <param name="tolerance">Stop when the residual norm is at most tolerance * ||b||, positive and finite.</param>
        /// <param name="maxIterations">Iteration cap, positive.</param>
        /// <returns>The solve result. <see cref="CgResult.Converged"/> is false if the cap was reached or a non-finite value appeared.</returns>
        public static CgResult Solve(Func<double[], double[]> apply, double[] b, double tolerance, int maxIterations)
        {
            if (apply is null) throw new ArgumentNullException(nameof(apply));
            if (b is null) throw new ArgumentNullException(nameof(b));
            if (!double.IsFinite(tolerance) || tolerance <= 0.0) throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (maxIterations <= 0) throw new ArgumentOutOfRangeException(nameof(maxIterations));
            foreach (double value in b)
            {
                if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(b), "Right-hand side must be finite.");
            }

            int n = b.Length;
            double[] x = new double[n];
            double[] r = (double[])b.Clone();
            double[] p = (double[])r.Clone();
            double rr = Dot(r, r);
            double bNorm = Math.Sqrt(rr);
            if (bNorm == 0.0)
            {
                return new CgResult(x, 0, 0.0, true);
            }
            if (!double.IsFinite(bNorm)) return new CgResult(x, 0, bNorm, false);
            double target = tolerance * bNorm;
            if (!double.IsFinite(target)) return new CgResult(x, 0, target, false);

            for (int it = 0; it < maxIterations; it++)
            {
                double residual = Math.Sqrt(rr);
                if (!double.IsFinite(residual)) return new CgResult(x, it, residual, false);
                if (residual <= target)
                {
                    return new CgResult(x, it, residual, true);
                }
                double[] ap = apply(p);
                if (ap is null || ap.Length != n) throw new InvalidOperationException("Operator returned a vector of the wrong length.");
                double pap = Dot(p, ap);
                if (!(pap > 0.0) || !double.IsFinite(pap))
                {
                    // Not positive definite along p, or numerical breakdown.
                    return new CgResult(x, it, residual, false);
                }
                double alpha = rr / pap;
                if (!double.IsFinite(alpha)) return new CgResult(x, it, residual, false);
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * p[i];
                    r[i] -= alpha * ap[i];
                }
                double rrNew = Dot(r, r);
                double beta = rrNew / rr;
                if (!double.IsFinite(rrNew) || !double.IsFinite(beta))
                    return new CgResult(x, it + 1, Math.Sqrt(rrNew), false);
                for (int i = 0; i < n; i++)
                {
                    p[i] = r[i] + beta * p[i];
                }
                rr = rrNew;
            }
            double finalNorm = Math.Sqrt(rr);
            return new CgResult(x, maxIterations, finalNorm, double.IsFinite(finalNorm) && finalNorm <= target);
        }

        private static double Dot(double[] a, double[] b)
        {
            double s = 0.0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }
    }

    /// <summary>
    /// BiCGSTAB solver for general non-symmetric linear systems, used to solve the complex Crank-Nicolson step
    /// directly on the real 2N block system without squaring the condition number through the normal equations.
    /// </summary>
    public static class BiConjugateGradientStabilized
    {
        /// <summary>
        /// Solves A x = b with BiCGSTAB. The operator does not need to be symmetric, only invertible and stable.
        /// </summary>
        /// <param name="apply">Computes A v for a vector v. Must not modify its argument.</param>
        /// <param name="b">Right-hand side.</param>
        /// <param name="tolerance">Stop when the residual norm is at most tolerance * ||b||, positive and finite.</param>
        /// <param name="maxIterations">Iteration cap, positive.</param>
        /// <returns>The solve result. <see cref="CgResult.Converged"/> is false on breakdown, non-finite values, or the cap.</returns>
        public static CgResult Solve(Func<double[], double[]> apply, double[] b, double tolerance, int maxIterations)
        {
            if (apply is null) throw new ArgumentNullException(nameof(apply));
            if (b is null) throw new ArgumentNullException(nameof(b));
            if (!double.IsFinite(tolerance) || tolerance <= 0.0) throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (maxIterations <= 0) throw new ArgumentOutOfRangeException(nameof(maxIterations));
            foreach (double value in b)
            {
                if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(b), "Right-hand side must be finite.");
            }

            int n = b.Length;
            double[] x = new double[n];
            double[] r = (double[])b.Clone();
            double[] rHat = (double[])b.Clone();
            double[] p = new double[n];
            double[] v = new double[n];
            double[] s = new double[n];
            double[] t = new double[n];
            double bNorm = Math.Sqrt(Dot(b, b));
            if (bNorm == 0.0) return new CgResult(x, 0, 0.0, true);
            if (!double.IsFinite(bNorm)) return new CgResult(x, 0, bNorm, false);
            double target = tolerance * bNorm;
            if (!double.IsFinite(target)) return new CgResult(x, 0, target, false);

            double rhoOld = 1.0, alpha = 1.0, omega = 1.0;
            double rr = Dot(r, r);
            for (int it = 0; it < maxIterations; it++)
            {
                double residual = Math.Sqrt(rr);
                if (!double.IsFinite(residual)) return new CgResult(x, it, residual, false);
                if (residual <= target) return new CgResult(x, it, residual, true);
                double rho = Dot(rHat, r);
                if (Math.Abs(rho) <= 1e-300 || !double.IsFinite(rho))
                    return new CgResult(x, it, residual, false);
                if (it == 0)
                {
                    Array.Copy(r, p, n);
                }
                else
                {
                    double beta = (rho / rhoOld) * (alpha / omega);
                    for (int i = 0; i < n; i++) p[i] = r[i] + beta * (p[i] - omega * v[i]);
                }
                double[] ap = apply(p);
                if (ap is null || ap.Length != n) throw new InvalidOperationException("Operator returned a vector of the wrong length.");
                Array.Copy(ap, v, n);
                double rHatV = Dot(rHat, v);
                if (Math.Abs(rHatV) <= 1e-300 || !double.IsFinite(rHatV))
                    return new CgResult(x, it, residual, false);
                alpha = rho / rHatV;
                if (!double.IsFinite(alpha)) return new CgResult(x, it, residual, false);
                for (int i = 0; i < n; i++) s[i] = r[i] - alpha * v[i];
                double sNorm = Math.Sqrt(Dot(s, s));
                if (sNorm <= target)
                {
                    for (int i = 0; i < n; i++) x[i] += alpha * p[i];
                    return new CgResult(x, it + 1, sNorm, double.IsFinite(sNorm));
                }
                double[] at = apply(s);
                if (at is null || at.Length != n) throw new InvalidOperationException("Operator returned a vector of the wrong length.");
                Array.Copy(at, t, n);
                double tt = Dot(t, t);
                if (tt == 0.0 || !double.IsFinite(tt)) return new CgResult(x, it, sNorm, false);
                omega = Dot(t, s) / tt;
                if (!double.IsFinite(omega)) return new CgResult(x, it, sNorm, false);
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * p[i] + omega * s[i];
                    r[i] = s[i] - omega * t[i];
                }
                rr = Dot(r, r);
                if (!double.IsFinite(rr)) return new CgResult(x, it + 1, Math.Sqrt(rr), false);
                if (Math.Abs(omega) <= 1e-300)
                    return new CgResult(x, it + 1, Math.Sqrt(rr), false);
                rhoOld = rho;
            }
            double finalNorm = Math.Sqrt(rr);
            return new CgResult(x, maxIterations, finalNorm, double.IsFinite(finalNorm) && finalNorm <= target);
        }

        private static double Dot(double[] a, double[] b)
        {
            double s = 0.0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }
    }

    /// <summary>Discrete Fourier transform: radix-2 Cooley-Tukey, Bluestein for other lengths.</summary>
    public static class Fft
    {
        /// <summary>
        /// Forward DFT X_k = sum_j x_j exp(-2 pi i j k / n). Inverse applies the conjugate kernel and divides by n.
        /// Power-of-two lengths use radix-2. Other lengths use Bluestein's chirp-z algorithm.
        /// </summary>
        /// <param name="input">Input samples. Not modified.</param>
        /// <param name="inverse">True for the inverse transform.</param>
        /// <returns>The transformed array.</returns>
        public static Complex[] Transform(Complex[] input, bool inverse)
        {
            if (input is null) throw new ArgumentNullException(nameof(input));
            int n = input.Length;
            if (n == 0) return Array.Empty<Complex>();
            foreach (Complex c in input)
            {
                if (!double.IsFinite(c.Real) || !double.IsFinite(c.Imaginary))
                {
                    throw new ArgumentOutOfRangeException(nameof(input), "FFT input must be finite.");
                }
            }

            Complex[] result = (n & (n - 1)) == 0
                ? Radix2((Complex[])input.Clone(), inverse)
                : Bluestein(input, inverse);

            if (inverse)
            {
                for (int i = 0; i < n; i++) result[i] /= n;
            }
            return result;
        }

        private static Complex[] Radix2(Complex[] a, bool inverse)
        {
            int n = a.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) (a[i], a[j]) = (a[j], a[i]);
            }

            double sign = inverse ? 1.0 : -1.0;
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = sign * 2.0 * Math.PI / len;
                int half = len >> 1;
                for (int start = 0; start < n; start += len)
                {
                    for (int k = 0; k < half; k++)
                    {
                        Complex w = new Complex(Math.Cos(ang * k), Math.Sin(ang * k));
                        Complex u = a[start + k];
                        Complex v = a[start + k + half] * w;
                        a[start + k] = u + v;
                        a[start + k + half] = u - v;
                    }
                }
            }
            return a;
        }

        private static Complex[] Bluestein(Complex[] x, bool inverse)
        {
            int n = x.Length;
            double sign = inverse ? 1.0 : -1.0;

            // Chirp c_m = exp(sign * i * pi * m^2 / n). m^2 is reduced mod 2n to keep the angle small.
            Complex[] chirp = new Complex[n];
            long twoN = 2L * n;
            for (int m = 0; m < n; m++)
            {
                long sq = ((long)m * m) % twoN;
                double ang = sign * Math.PI * sq / n;
                chirp[m] = new Complex(Math.Cos(ang), Math.Sin(ang));
            }

            int size = 1;
            while (size < 2 * n - 1) size <<= 1;

            Complex[] a = new Complex[size];
            for (int j = 0; j < n; j++) a[j] = x[j] * chirp[j];

            Complex[] b = new Complex[size];
            b[0] = Complex.Conjugate(chirp[0]);
            for (int m = 1; m < n; m++)
            {
                Complex cm = Complex.Conjugate(chirp[m]);
                b[m] = cm;
                b[size - m] = cm;
            }

            Complex[] fa = Radix2(a, false);
            Complex[] fb = Radix2(b, false);
            for (int i = 0; i < size; i++) fa[i] *= fb[i];
            Complex[] conv = Radix2(fa, true);
            for (int i = 0; i < size; i++) conv[i] /= size;

            Complex[] result = new Complex[n];
            for (int k = 0; k < n; k++) result[k] = chirp[k] * conv[k];
            return result;
        }
    }
}
