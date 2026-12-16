using System;
using System.Numerics;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimQuantumTests
    {
        public static void RunAll()
        {
            Run("Quantum lattice onsite evolution matches analytic phase rotation exp(-iEt/hbar)", TestAnalyticPhaseRotation);
            Run("Quantum lattice evolution conserves norm unitarily and reverses in time", TestUnitaryNormAndReversal);
            Run("Quantum lattice free-ring dispersion matches 2*coupling*(1-cos k) and CN phase converges", TestDispersionRelation);
            Run("Quantum lattice Born probabilities match squared amplitudes and seeded sampling frequencies", TestBornRuleProbabilities);
            Run("Quantum two-path interferometer follows the quantitative cos^2(phi/2) fringe", TestInterferenceFringe);
        }

        private static void AssertComplexClose(Complex actual, Complex expected, string label, double tolerance)
        {
            Assert(double.IsFinite(actual.Real) && double.IsFinite(actual.Imaginary), $"{label}: non-finite actual {actual}.");
            double difference = (actual - expected).Magnitude;
            double scale = 1.0 + expected.Magnitude;
            Assert(difference <= tolerance * scale, $"{label}: expected {expected}, got {actual}, difference {difference:E3}.");
        }

        private static void TestAnalyticPhaseRotation()
        {
            // Isolated sites with different onsite energies rotate independently by exp(-i E t / hbar).
            GraphLatticeTopology isolated = new GraphLatticeTopology(3, Array.Empty<GraphLatticeEdge>());
            QuantumLatticeSystem system = new QuantumLatticeSystem(isolated, coupling: 0.0, hbar: 1.3);
            double[] energies = { 0.7, -0.4, 1.1 };
            Complex[] initial =
            {
                new Complex(0.2, -0.1),
                new Complex(-0.3, 0.25),
                new Complex(0.15, 0.05),
            };
            for (int node = 0; node < 3; node++)
            {
                system.SetAmplitude(node, initial[node]);
                system.SetOnsitePotential(node, energies[node]);
            }
            double initialNorm = system.NormSquared();
            double dt = 0.37;
            const int steps = 5;
            double totalTime = dt * steps;
            system.Advance(dt, steps);
            for (int node = 0; node < 3; node++)
            {
                double angle = -energies[node] * totalTime / 1.3;
                Complex expected = initial[node] * new Complex(Math.Cos(angle), Math.Sin(angle));
                AssertComplexClose(system.GetAmplitude(node), expected,
                    $"isolated site {node} onsite phase rotation", 1e-12);
            }
            AssertEqual(system.NormSquared(), initialNorm, "Onsite phase rotation preserves norm", 1e-12);

            // A uniform kinetic eigenstate with uniform onsite potential rotates by the total energy phase.
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(6);
            QuantumLatticeSystem uniform = new QuantumLatticeSystem(ring, coupling: 1.0, hbar: 1.1);
            uniform.SetUniformOnsitePotential(0.9);
            double amplitude = 1.0 / Math.Sqrt(6.0);
            for (int node = 0; node < 6; node++) uniform.SetAmplitude(node, new Complex(amplitude, 0.0));
            double uniformDt = 0.2;
            uniform.Advance(uniformDt, 4);
            double uniformAngle = -0.9 * uniformDt * 4 / 1.1;
            Complex uniformExpected = new Complex(amplitude * Math.Cos(uniformAngle), amplitude * Math.Sin(uniformAngle));
            for (int node = 0; node < 6; node++)
                AssertComplexClose(uniform.GetAmplitude(node), uniformExpected, $"uniform eigenstate site {node}", 1e-12);
        }

        private static void TestUnitaryNormAndReversal()
        {
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(8);
            QuantumLatticeSystem system = new QuantumLatticeSystem(ring, coupling: 1.3, hbar: 0.9);
            for (int node = 0; node < 8; node++)
                system.SetOnsitePotential(node, 0.15 * Math.Sin(0.7 * node) - 0.05);
            for (int node = 0; node < 8; node++)
                system.SetAmplitude(node, new Complex(0.1 + 0.07 * node, -0.2 + 0.11 * (node % 3)));
            Complex[] initial = system.CopyAmplitudes();
            double initialNorm = system.NormSquared();
            double dt = 0.15;
            system.Advance(dt, 25);
            double evolvedNorm = system.NormSquared();
            Assert(Math.Abs(evolvedNorm - initialNorm) < 1e-10 * initialNorm,
                $"Forward unitary evolution changed norm: {initialNorm} -> {evolvedNorm}.");
            double overlap = 0.0;
            for (int node = 0; node < 8; node++)
                overlap += (Complex.Conjugate(initial[node]) * system.GetAmplitude(node)).Real;
            Assert(overlap < initialNorm * 0.99, "Non-trivial evolution changes the state before time reversal.");
            system.Advance(-dt, 25);
            double restoredNorm = system.NormSquared();
            Assert(Math.Abs(restoredNorm - initialNorm) < 1e-9 * initialNorm,
                $"Time reversal changed norm: {initialNorm} -> {restoredNorm}.");
            for (int node = 0; node < 8; node++)
                AssertComplexClose(system.GetAmplitude(node), initial[node], $"time-reversed site {node}", 1e-8);
        }

        private static void TestDispersionRelation()
        {
            const int nodes = 16;
            GraphLatticeTopology ring = GraphLatticeTopology.Ring(nodes);
            const double coupling = 1.5;
            const double hbar = 1.2;
            QuantumLatticeSystem system = new QuantumLatticeSystem(ring, coupling, hbar);
            double amplitude = 1.0 / Math.Sqrt(nodes);
            int[] modes = { 1, 2, 3, 4 };
            double mode2Energy = 0.0;
            foreach (int mode in modes)
            {
                double k = 2.0 * Math.PI * mode / nodes;
                double energy = 2.0 * coupling * (1.0 - Math.Cos(k));
                if (mode == 2) mode2Energy = energy;
                Complex[] planeWave = new Complex[nodes];
                for (int node = 0; node < nodes; node++)
                    planeWave[node] = Complex.FromPolarCoordinates(amplitude, k * node);
                system.SetState(planeWave);
                Complex[] applied = system.ApplyHamiltonian();
                for (int node = 0; node < nodes; node++)
                    AssertComplexClose(applied[node], energy * planeWave[node], $"mode {mode} eigenvalue at node {node}", 1e-12);
                AssertEqual(system.ExpectationEnergy(), energy, $"mode {mode} energy expectation", 1e-12);
            }

            // Crank-Nicolson phase for a kinetic eigenmode is exp(-2i atan(dt E / (2 hbar))).
            double dt = 0.08;
            double k2 = 2.0 * Math.PI * 2 / nodes;
            Complex[] probe = new Complex[nodes];
            for (int node = 0; node < nodes; node++)
                probe[node] = Complex.FromPolarCoordinates(amplitude, k2 * node);
            system.SetState(probe);
            system.Step(dt);
            double phaseAngle = -2.0 * Math.Atan(dt * mode2Energy / (2.0 * hbar));
            Complex phase = new Complex(Math.Cos(phaseAngle), Math.Sin(phaseAngle));
            for (int node = 0; node < nodes; node++)
                AssertComplexClose(system.GetAmplitude(node), phase * probe[node], $"mode 2 CN phase at node {node}", 1e-9);

            // One-step CN phase approaches exp(-i E dt / hbar) at ~O(dt^3) per step (ratio ~8 when dt halves).
            double ErrorAt(double step)
            {
                system.SetState(probe);
                system.Step(step);
                double analyticAngle = -mode2Energy * step / hbar;
                Complex analytic = new Complex(Math.Cos(analyticAngle), Math.Sin(analyticAngle));
                double maxError = 0.0;
                for (int node = 0; node < nodes; node++)
                    maxError = Math.Max(maxError, (system.GetAmplitude(node) - analytic * probe[node]).Magnitude);
                return maxError;
            }
            double error1 = ErrorAt(0.2);
            double error2 = ErrorAt(0.1);
            Assert(error1 > 0.0 && error1 < 1e-3, $"CN phase error at dt=0.2 should be small but non-zero: {error1:E3}.");
            Assert(error2 < error1 / 6.0, $"Halving dt should cut CN phase error by about 8x ({error1:E3} -> {error2:E3}).");
        }

        private static void TestBornRuleProbabilities()
        {
            GraphLatticeTopology topology = GraphLatticeTopology.Chain(4);
            QuantumLatticeSystem system = new QuantumLatticeSystem(topology, coupling: 0.0);
            double[] probabilities = { 0.1, 0.2, 0.3, 0.4 };
            for (int node = 0; node < 4; node++)
            {
                double magnitude = Math.Sqrt(probabilities[node]);
                double angle = node * 0.45;
                system.SetAmplitude(node, Complex.FromPolarCoordinates(magnitude, angle));
            }
            AssertEqual(system.NormSquared(), 1.0, "Born fixture has unit norm", 1e-12);
            for (int node = 0; node < 4; node++)
                AssertEqual(system.GetProbability(node), probabilities[node], $"Born probability node {node}", 1e-12);
            AssertEqual(system.GetRegionProbability(new[] { 0, 3 }), 0.5, "Region probability sums unique nodes", 1e-12);
            AssertEqual(system.GetRegionProbability(new[] { 0, 0, 3 }), 0.5, "Duplicate detector nodes counted once", 1e-12);
            double[] all = system.Probabilities();
            AssertEqual(all[0] + all[1] + all[2] + all[3], 1.0, "Probability vector sums to one", 1e-12);

            // A global phase leaves Born probabilities invariant.
            Complex globalPhase = Complex.FromPolarCoordinates(1.0, 1.234);
            for (int node = 0; node < 4; node++) system.SetAmplitude(node, system.GetAmplitude(node) * globalPhase);
            for (int node = 0; node < 4; node++)
                AssertEqual(system.GetProbability(node), probabilities[node], $"Global phase invariant probability node {node}", 1e-12);

            const int trials = 6000;
            SeededRandom random = new SeededRandom(123456);
            int[] counts = new int[4];
            for (int trial = 0; trial < trials; trial++) counts[system.SampleBornIndex(random)]++;
            for (int node = 0; node < 4; node++)
            {
                double frequency = counts[node] / (double)trials;
                Assert(Math.Abs(frequency - probabilities[node]) < 0.03,
                    $"Born sampling frequency node {node}: expected {probabilities[node]}, got {frequency:F4}.");
            }

            QuantumLatticeSystem zero = new QuantumLatticeSystem(topology);
            Assert(zero.GetProbability(0) == 0.0, "Zero state has zero Born probability.");
            AssertThrows<InvalidOperationException>(() => zero.SampleBornIndex(random), "Zero norm cannot be sampled.");
        }

        private static void TestInterferenceFringe()
        {
            GraphLatticeTopology twoNode = GraphLatticeTopology.Chain(2);
            double[] phases =
            {
                0.0, Math.PI / 4.0, Math.PI / 2.0, 3.0 * Math.PI / 4.0, Math.PI,
                3.0 * Math.PI / 2.0, 2.0 * Math.PI, -Math.PI / 3.0, 2.3,
            };
            double amplitude = 1.0 / Math.Sqrt(2.0);
            foreach (double phase in phases)
            {
                QuantumLatticeSystem system = new QuantumLatticeSystem(twoNode, coupling: 1.0, hbar: 1.0);
                system.SetAmplitude(0, new Complex(amplitude, 0.0));
                system.SetAmplitude(1, Complex.FromPolarCoordinates(amplitude, phase - Math.PI / 2.0));
                double normBefore = system.NormSquared();
                system.Step(1.0);
                double probabilityA = system.GetProbability(0);
                double expected = Math.Pow(Math.Cos(phase / 2.0), 2.0);
                AssertEqual(probabilityA, expected, $"Interference fringe P_A at phi={phase:G6}", 1e-9);
                AssertEqual(system.GetProbability(1), 1.0 - expected, $"Interference fringe P_B at phi={phase:G6}", 1e-9);
                AssertEqual(system.NormSquared(), normBefore, $"Interference step preserves norm at phi={phase:G6}", 1e-9);
            }
            AssertEqual(Math.Pow(Math.Cos(0.0 / 2.0), 2.0), 1.0, "Fringe maximum", 1e-15);
            AssertEqual(Math.Pow(Math.Cos(Math.PI / 2.0), 2.0), 0.0, "Fringe minimum", 1e-15);
        }
    }
}
