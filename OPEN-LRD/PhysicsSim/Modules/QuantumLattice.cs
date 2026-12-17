using System;
using System.Collections.Generic;
using System.Numerics;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Unitary discrete quantum-lattice system on a graph topology. The Hamiltonian is
    /// <c>H = coupling * L + diag(onsite)</c> where <c>L</c> is the weighted graph Laplacian
    /// <c>(L psi)_i = sum_j w_ij (psi_i - psi_j)</c>. Time evolution uses a second-order Strang split:
    /// exact onsite phase rotation for half a step, unitary Crank-Nicolson for the kinetic hopping term,
    /// then exact onsite phase rotation for the other half. Crank-Nicolson solves the real 2N block system
    /// directly with <see cref="BiConjugateGradientStabilized"/> instead of the squared normal equations.
    /// </summary>
    public sealed class QuantumLatticeSystem
    {
        private readonly GraphLatticeTopology topology;
        private readonly int nodeCount;
        private readonly int edgeCount;
        private readonly int[] edgeA;
        private readonly int[] edgeB;
        private readonly double[] edgeBaseWeights;
        private readonly Complex[] amplitudes;
        private readonly double[] onsitePotentials;

        /// <summary>Creates a quantum lattice with zero state and zero onsite potentials.</summary>
        /// <param name="topology">Graph topology; edge base weights scale hopping couplings.</param>
        /// <param name="coupling">Non-negative kinetic coupling constant. Defaults to 1.</param>
        /// <param name="hbar">Positive reduced Planck constant. Defaults to 1.</param>
        /// <param name="saturationCap">
        /// Optional positive local saturation cap on the onsite probability <c>|psi_i|^2</c>. After every step,
        /// excess above the cap is redistributed to capacity-available sites, conserving the total norm modulo the
        /// reported <see cref="LastSaturationResidual"/>. Null (default) keeps the purely unitary evolution.
        /// </param>
        public QuantumLatticeSystem(GraphLatticeTopology topology, double coupling = 1.0, double hbar = 1.0,
            double? saturationCap = null)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            if (!double.IsFinite(coupling) || coupling < 0.0)
                throw new ArgumentOutOfRangeException(nameof(coupling), "Coupling must be finite and non-negative.");
            if (!double.IsFinite(hbar) || hbar <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(hbar), "Hbar must be finite and positive.");
            if (saturationCap is double cap && (!double.IsFinite(cap) || cap <= 0.0))
                throw new ArgumentOutOfRangeException(nameof(saturationCap), "Saturation cap must be finite and positive.");
            Coupling = coupling;
            Hbar = hbar;
            SaturationCap = saturationCap;
            nodeCount = topology.NodeCount;
            edgeCount = topology.EdgeCount;
            edgeA = topology.EdgeAArray;
            edgeB = topology.EdgeBArray;
            edgeBaseWeights = topology.BaseWeightArray;
            amplitudes = new Complex[nodeCount];
            onsitePotentials = new double[nodeCount];
        }

        /// <summary>Underlying graph topology.</summary>
        public GraphLatticeTopology Topology => topology;

        /// <summary>Number of lattice sites.</summary>
        public int NodeCount => nodeCount;

        /// <summary>Kinetic hopping coupling constant.</summary>
        public double Coupling { get; }

        /// <summary>Reduced Planck constant used by <see cref="Step"/>.</summary>
        public double Hbar { get; }

        /// <summary>Optional local saturation cap on <c>|psi_i|^2</c>; null for purely unitary evolution.</summary>
        public double? SaturationCap { get; }

        /// <summary>
        /// Unabsorbable probability residual from the last saturation pass: the amount of norm removed because no
        /// site had remaining capacity under <see cref="SaturationCap"/>. Zero when saturation is disabled or fully absorbed.
        /// </summary>
        public double LastSaturationResidual { get; private set; }

        /// <summary>Returns a copy of the complex wavefunction amplitudes.</summary>
        public Complex[] CopyAmplitudes() => (Complex[])amplitudes.Clone();

        /// <summary>Returns one site amplitude.</summary>
        /// <param name="node">Node index.</param>
        public Complex GetAmplitude(int node)
        {
            if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            return amplitudes[node];
        }

        /// <summary>Sets one site amplitude.</summary>
        /// <param name="node">Node index.</param>
        /// <param name="amplitude">Finite complex amplitude.</param>
        public void SetAmplitude(int node, Complex amplitude)
        {
            if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            if (!double.IsFinite(amplitude.Real) || !double.IsFinite(amplitude.Imaginary))
                throw new ArgumentOutOfRangeException(nameof(amplitude), "Amplitude must be finite.");
            amplitudes[node] = amplitude;
        }

        /// <summary>Replaces the full wavefunction state.</summary>
        /// <param name="state">Complex amplitudes, one per node.</param>
        public void SetState(IReadOnlyList<Complex> state)
        {
            if (state is null) throw new ArgumentNullException(nameof(state));
            if (state.Count != nodeCount)
                throw new ArgumentException($"State must contain {nodeCount} amplitudes.", nameof(state));
            for (int i = 0; i < nodeCount; i++)
            {
                Complex value = state[i];
                if (!double.IsFinite(value.Real) || !double.IsFinite(value.Imaginary))
                    throw new ArgumentException("State amplitudes must be finite.", nameof(state));
            }
            for (int i = 0; i < nodeCount; i++) amplitudes[i] = state[i];
        }

        /// <summary>Sets one site's real onsite potential energy.</summary>
        /// <param name="node">Node index.</param>
        /// <param name="energy">Finite potential energy.</param>
        public void SetOnsitePotential(int node, double energy)
        {
            if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            if (!double.IsFinite(energy)) throw new ArgumentOutOfRangeException(nameof(energy));
            onsitePotentials[node] = energy;
        }

        /// <summary>Sets the same real onsite potential on every site.</summary>
        /// <param name="energy">Finite potential energy.</param>
        public void SetUniformOnsitePotential(double energy)
        {
            if (!double.IsFinite(energy)) throw new ArgumentOutOfRangeException(nameof(energy));
            Array.Fill(onsitePotentials, energy);
        }

        /// <summary>Returns one site's real onsite potential energy.</summary>
        /// <param name="node">Node index.</param>
        public double GetOnsitePotential(int node)
        {
            if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            return onsitePotentials[node];
        }

        /// <summary>Returns the squared Hilbert-space norm <c>sum_i |psi_i|^2</c>.</summary>
        public double NormSquared()
        {
            double sum = 0.0;
            for (int i = 0; i < nodeCount; i++)
            {
                Complex value = amplitudes[i];
                sum += value.Real * value.Real + value.Imaginary * value.Imaginary;
            }
            return sum;
        }

        /// <summary>Scales the wavefunction to unit norm.</summary>
        /// <exception cref="InvalidOperationException">The current wavefunction has zero norm.</exception>
        public void Normalize()
        {
            double norm = NormSquared();
            if (!(norm > 0.0) || !double.IsFinite(norm))
                throw new InvalidOperationException("Cannot normalize a zero or non-finite quantum state.");
            double scale = 1.0 / Math.Sqrt(norm);
            for (int i = 0; i < nodeCount; i++) amplitudes[i] *= scale;
        }

        /// <summary>Born-rule probability <c>|psi_node|^2 / sum_i |psi_i|^2</c> for one node.</summary>
        /// <param name="node">Node index.</param>
        public double GetProbability(int node)
        {
            if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(node));
            double norm = NormSquared();
            if (!(norm > 0.0)) return 0.0;
            Complex value = amplitudes[node];
            return (value.Real * value.Real + value.Imaginary * value.Imaginary) / norm;
        }

        /// <summary>Normalized Born-rule probabilities for every node.</summary>
        public double[] Probabilities()
        {
            double[] result = new double[nodeCount];
            double norm = NormSquared();
            if (!(norm > 0.0)) return result;
            for (int i = 0; i < nodeCount; i++)
            {
                Complex value = amplitudes[i];
                result[i] = (value.Real * value.Real + value.Imaginary * value.Imaginary) / norm;
            }
            return result;
        }

        /// <summary>Born-rule probability of detecting the particle in any unique node of a region.</summary>
        /// <param name="nodes">Detector node indices.</param>
        public double GetRegionProbability(IReadOnlyList<int> nodes)
        {
            if (nodes is null) throw new ArgumentNullException(nameof(nodes));
            double norm = NormSquared();
            if (!(norm > 0.0)) return 0.0;
            HashSet<int> unique = new HashSet<int>();
            double sum = 0.0;
            foreach (int node in nodes)
            {
                if (node < 0 || node >= nodeCount) throw new ArgumentOutOfRangeException(nameof(nodes));
                if (!unique.Add(node)) continue;
                Complex value = amplitudes[node];
                sum += value.Real * value.Real + value.Imaginary * value.Imaginary;
            }
            return sum / norm;
        }

        /// <summary>
        /// Samples one Born-rule measurement outcome index from the normalized probabilities without modifying the
        /// wavefunction. Uses the supplied deterministic random generator.
        /// </summary>
        /// <param name="random">Deterministic random generator.</param>
        /// <returns>Sampled node index.</returns>
        public int SampleBornIndex(SeededRandom random)
        {
            if (random is null) throw new ArgumentNullException(nameof(random));
            double norm = NormSquared();
            if (!(norm > 0.0))
                throw new InvalidOperationException("Cannot sample a zero-norm quantum state.");
            double target = random.NextDouble() * norm;
            double cumulative = 0.0;
            for (int i = 0; i < nodeCount; i++)
            {
                Complex value = amplitudes[i];
                cumulative += value.Real * value.Real + value.Imaginary * value.Imaginary;
                if (target < cumulative) return i;
            }
            return nodeCount - 1;
        }

        /// <summary>Applies the full Hamiltonian <c>H = coupling * L + diag(onsite)</c> to the current state.</summary>
        /// <returns>New array containing <c>H psi</c>.</returns>
        public Complex[] ApplyHamiltonian()
        {
            double[] real = new double[nodeCount];
            double[] imag = new double[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                real[i] = amplitudes[i].Real;
                imag[i] = amplitudes[i].Imaginary;
            }
            double[] kineticReal = ApplyKineticHamiltonian(real);
            double[] kineticImag = ApplyKineticHamiltonian(imag);
            Complex[] result = new Complex[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                double potential = onsitePotentials[i];
                result[i] = new Complex(kineticReal[i] + potential * real[i],
                    kineticImag[i] + potential * imag[i]);
            }
            return result;
        }

        /// <summary>Returns the real energy expectation value <c>&lt;psi|H|psi&gt;/&lt;psi|psi&gt;</c>.</summary>
        public double ExpectationEnergy()
        {
            double norm = NormSquared();
            if (!(norm > 0.0))
                throw new InvalidOperationException("Cannot evaluate energy of a zero-norm quantum state.");
            Complex[] applied = ApplyHamiltonian();
            double real = 0.0;
            for (int i = 0; i < nodeCount; i++)
            {
                Complex bra = Complex.Conjugate(amplitudes[i]);
                real += (bra * applied[i]).Real;
            }
            return real / norm;
        }

        /// <summary>Advances the wavefunction by one Strang-split unitary step.</summary>
        /// <param name="dt">Time step; any finite value is accepted and negative values reverse time.</param>
        public void Step(double dt)
        {
            if (!double.IsFinite(dt)) throw new ArgumentOutOfRangeException(nameof(dt));
            if (dt == 0.0) return;
            ApplyOnsitePhase(0.5 * dt);
            ApplyKineticCrankNicolson(dt);
            ApplyOnsitePhase(0.5 * dt);
            if (SaturationCap is double cap) ApplySaturation(cap);
        }

        /// <summary>Advances the wavefunction by a fixed number of steps.</summary>
        /// <param name="dt">Time step passed to <see cref="Step"/>.</param>
        /// <param name="steps">Number of steps, non-negative.</param>
        public void Advance(double dt, int steps)
        {
            if (!double.IsFinite(dt)) throw new ArgumentOutOfRangeException(nameof(dt));
            if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
            for (int i = 0; i < steps; i++) Step(dt);
        }

        private void ApplyOnsitePhase(double dt)
        {
            for (int i = 0; i < nodeCount; i++)
            {
                double energy = onsitePotentials[i];
                if (energy == 0.0) continue;
                double angle = -energy * dt / Hbar;
                amplitudes[i] *= new Complex(Math.Cos(angle), Math.Sin(angle));
            }
        }

        private void ApplyKineticCrankNicolson(double dt)
        {
            if (Coupling == 0.0 || edgeCount == 0) return;
            double a = dt / (2.0 * Hbar);
            if (a == 0.0) return;

            double[] real = new double[nodeCount];
            double[] imag = new double[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                real[i] = amplitudes[i].Real;
                imag[i] = amplitudes[i].Imaginary;
            }
            double[] hReal = ApplyKineticHamiltonian(real);
            double[] hImag = ApplyKineticHamiltonian(imag);
            double[] bReal = new double[nodeCount];
            double[] bImag = new double[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                bReal[i] = real[i] + a * hImag[i];
                bImag[i] = imag[i] - a * hReal[i];
            }
            double[] solvedReal = new double[nodeCount];
            double[] solvedImag = new double[nodeCount];
            SolveCrankNicolson(bReal, bImag, a, solvedReal, solvedImag);
            for (int i = 0; i < nodeCount; i++)
            {
                double re = solvedReal[i], im = solvedImag[i];
                if (!double.IsFinite(re) || !double.IsFinite(im))
                    throw new SimulationException("Quantum Crank-Nicolson step produced a non-finite amplitude.");
                amplitudes[i] = new Complex(re, im);
            }
        }

        private void SolveCrankNicolson(double[] rhsReal, double[] rhsImag, double a, double[] solutionReal, double[] solutionImag)
        {
            int n = nodeCount;
            double[] Apply(double[] vector)
            {
                double[] x = new double[n];
                double[] y = new double[n];
                Array.Copy(vector, 0, x, 0, n);
                Array.Copy(vector, n, y, 0, n);
                double[] hx = ApplyKineticHamiltonian(x);
                double[] hy = ApplyKineticHamiltonian(y);
                double[] result = new double[2 * n];
                // Direct real 2N block form of (I + i a H)(x' + i y') = b:
                // x' - a H y' = bReal, y' + a H x' = bImag.
                for (int i = 0; i < n; i++)
                {
                    result[i] = x[i] - a * hy[i];
                    result[n + i] = y[i] + a * hx[i];
                }
                return result;
            }

            double[] rhs = new double[2 * n];
            Array.Copy(rhsReal, 0, rhs, 0, n);
            Array.Copy(rhsImag, 0, rhs, n, n);
            CgResult result = BiConjugateGradientStabilized.Solve(Apply, rhs, 1e-13, Math.Max(64, nodeCount * 16));
            if (!result.Converged)
                throw new SimulationException("Quantum Crank-Nicolson linear solve did not converge.");
            Array.Copy(result.Solution, 0, solutionReal, 0, n);
            Array.Copy(result.Solution, n, solutionImag, 0, n);
        }

        private double[] ApplyKineticHamiltonian(double[] values)
        {
            double[] result = new double[nodeCount];
            for (int edge = 0; edge < edgeCount; edge++)
            {
                int a = edgeA[edge], b = edgeB[edge];
                double weight = Coupling * edgeBaseWeights[edge];
                double difference = values[a] - values[b];
                result[a] += weight * difference;
                result[b] -= weight * difference;
            }
            return result;
        }

        /// <summary>
        /// Clamps onsite probabilities at <paramref name="cap"/> and redistributes the removed norm to
        /// capacity-available sites in ascending node order, weighted by remaining capacity. The redistribution is
        /// deterministic and conserves the total norm except for <see cref="LastSaturationResidual"/>, which is
        /// reported rather than silently dropped.
        /// </summary>
        private void ApplySaturation(double cap)
        {
            double[] probabilities = new double[nodeCount];
            double total = 0.0;
            for (int i = 0; i < nodeCount; i++)
            {
                Complex value = amplitudes[i];
                double p = value.Real * value.Real + value.Imaginary * value.Imaginary;
                probabilities[i] = p;
                total += p;
            }
            if (!double.IsFinite(total) || total <= 0.0)
            {
                LastSaturationResidual = 0.0;
                return;
            }

            double excessTotal = 0.0;
            for (int i = 0; i < nodeCount; i++)
            {
                if (probabilities[i] > cap)
                {
                    excessTotal += probabilities[i] - cap;
                    amplitudes[i] *= Math.Sqrt(cap / probabilities[i]);
                    probabilities[i] = cap;
                }
            }
            if (excessTotal <= 0.0)
            {
                LastSaturationResidual = 0.0;
                return;
            }

            // Exact capacity-proportional fill: distribute the excess as the same fraction of every site's
            // remaining capacity; if that fraction exceeds one, fill all sites to the cap and report the leftover.
            double remaining = excessTotal;
            double capacitySum = 0.0;
            for (int i = 0; i < nodeCount; i++)
            {
                double capacity = cap - probabilities[i];
                if (capacity > 0.0) capacitySum += capacity;
            }
            if (capacitySum <= 0.0)
            {
                LastSaturationResidual = remaining;
                return;
            }
            double fraction = remaining / capacitySum;
            if (fraction > 1.0) fraction = 1.0;
            for (int i = 0; i < nodeCount; i++)
            {
                double capacity = cap - probabilities[i];
                if (capacity <= 0.0) continue;
                double share = capacity * fraction;
                if (share <= 0.0) continue;
                double oldP = probabilities[i];
                double newP = oldP + share;
                if (oldP > 0.0)
                    amplitudes[i] *= Math.Sqrt(newP / oldP);
                else
                    amplitudes[i] = new Complex(Math.Sqrt(share), 0.0);
                probabilities[i] = newP;
                remaining -= share;
            }
            if (remaining < 0.0) remaining = 0.0;
            LastSaturationResidual = remaining;
        }
    }
}
