using System;
using System.Collections.Generic;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>Diagnostics recorded at one step.</summary>
    /// <param name="Step">Step index after the update (1-based count of completed steps).</param>
    /// <param name="Time">Simulation time after the update.</param>
    /// <param name="Kinetic">Kinetic energy.</param>
    /// <param name="Potential">Pair potential energy.</param>
    /// <param name="Total">Kinetic plus potential energy.</param>
    /// <param name="Momentum">Total linear momentum.</param>
    public readonly record struct NBodyDiagnostics(long Step, double Time, double Kinetic, double Potential, double Total, VecN Momentum);

    /// <summary>How a pair interaction is modified at the cutoff radius.</summary>
    public enum CutoffMode
    {
        /// <summary>
        /// The potential is shifted by its value at the cutoff. U is continuous, but the force still jumps
        /// to zero at the cutoff, so energy is only approximately conserved (O(dt) error per crossing).
        /// </summary>
        PotentialShift = 0,

        /// <summary>
        /// Shifted force: F_cut(r) = F(r) - F(rc) and U_cut(r) = U(r) - U(rc) + F(rc)(r - rc). The force is zero at
        /// the cutoff and U is exactly consistent with it (F = -dU/dr at every r). The force itself is continuous,
        /// but its derivative jumps at the cutoff, so velocity Verlet still leaves a small energy error per crossing.
        /// </summary>
        ShiftedForce = 1,

        /// <summary>
        /// Smoothed force: the potential is multiplied by a switching function S(r) that is 1 below
        /// 0.8 rc, 0 at rc, and has zero slope at both ends (C1 force, C2 potential across the switch). The force is
        /// F_sw = S F - S' U, which is exactly -dU_sw/dr at every r. Energy drift with a cutoff is then limited to
        /// integrator error, not to a force kink at the cutoff.
        /// </summary>
        SmoothedForce = 2,
    }

    /// <summary>
    /// N-body system in N dimensions. Pairwise forces come from an <see cref="IPairLaw"/>, with optional
    /// Plummer-style softening and an optional cutoff. Integrated with velocity Verlet.
    /// </summary>
    public sealed class NBodySystem
    {
        private readonly List<double> masses = new List<double>();
        private readonly List<VecN> positions = new List<VecN>();
        private readonly List<VecN> velocities = new List<VecN>();
        private readonly IPairLaw law;
        private readonly double softening;
        private readonly double cutoff;
        private readonly CutoffMode cutoffMode;
        private VecN[] accelerations = Array.Empty<VecN>();
        private bool accelerationsValid;
        private long stepCount;
        private double time;

        /// <summary>Creates an empty system.</summary>
        /// <param name="dimension">Spatial dimension, at least 1.</param>
        /// <param name="law">Pair law. Must not be null.</param>
        /// <param name="softening">Softening length eps. Pair distance is sqrt(r^2 + eps^2). Non-negative, finite.</param>
        /// <param name="cutoff">Optional cutoff radius. Pairs with r greater than this contribute nothing. Null for no cutoff.</param>
        /// <param name="cutoffMode">How pairs are modified at the cutoff. Ignored when there is no cutoff.</param>
        /// <param name="verifyLawConsistency">
        /// Opt-in. When true, the constructor checks F = -dU/dr for the law (see <see cref="PairLawConsistency"/>)
        /// over a range of separations, including the cutoff, and throws <see cref="InvalidOperationException"/>
        /// if the law is inconsistent. Off by default, so built-in and existing laws are not checked on every construction.
        /// </param>
        public NBodySystem(int dimension, IPairLaw law, double softening = 0.0, double? cutoff = null,
            CutoffMode cutoffMode = CutoffMode.PotentialShift, bool verifyLawConsistency = false)
        {
            if (dimension < 1) throw new ArgumentOutOfRangeException(nameof(dimension));
            Dimension = dimension;
            this.law = law ?? throw new ArgumentNullException(nameof(law));
            if (!double.IsFinite(softening) || softening < 0.0) throw new ArgumentOutOfRangeException(nameof(softening));
            if (cutoff.HasValue && (!double.IsFinite(cutoff.Value) || cutoff.Value <= 0.0)) throw new ArgumentOutOfRangeException(nameof(cutoff));
            if (!Enum.IsDefined(typeof(CutoffMode), cutoffMode)) throw new ArgumentOutOfRangeException(nameof(cutoffMode));
            this.softening = softening;
            this.cutoff = cutoff ?? double.PositiveInfinity;
            this.cutoffMode = cutoffMode;

            if (verifyLawConsistency) VerifyLaw();
        }

        /// <summary>Cutoff handling in use.</summary>
        public CutoffMode CutoffHandling => cutoffMode;

        /// <summary>
        /// Checks the law on a log grid of separations (1e-2 to 1e2, ten per decade) plus the cutoff, for two mass
        /// pairs. Separations are the softened distances the law is actually evaluated at.
        /// </summary>
        private void VerifyLaw()
        {
            var radii = new List<double>();
            for (int k = 0; k <= 40; k++) radii.Add(Math.Pow(10.0, -2.0 + 0.1 * k));
            if (double.IsFinite(cutoff)) radii.Add(cutoff);
            for (int i = 0; i < radii.Count; i++) radii[i] = softenedDistance(radii[i]);

            PairLawConsistency.Verify(law, radii, 1.0, 1.0);
            PairLawConsistency.Verify(law, radii, 2.5, 0.7);
        }

        /// <summary>Spatial dimension.</summary>
        public int Dimension { get; }

        /// <summary>Number of particles.</summary>
        public int Count => masses.Count;

        /// <summary>Current simulation time.</summary>
        public double Time => time;

        /// <summary>Number of completed steps.</summary>
        public long StepCount => stepCount;

        /// <summary>Adds a particle. Mass must be finite and positive; vectors must match the system dimension.</summary>
        /// <param name="mass">Particle mass.</param>
        /// <param name="position">Initial position. Copied.</param>
        /// <param name="velocity">Initial velocity. Copied.</param>
        /// <returns>The index of the new particle.</returns>
        public int AddParticle(double mass, VecN position, VecN velocity)
        {
            if (!double.IsFinite(mass) || mass <= 0.0) throw new ArgumentOutOfRangeException(nameof(mass), "Mass must be finite and positive.");
            if (position is null) throw new ArgumentNullException(nameof(position));
            if (velocity is null) throw new ArgumentNullException(nameof(velocity));
            if (position.Dimension != Dimension || velocity.Dimension != Dimension)
            {
                throw new ArgumentException($"Particle vectors must have dimension {Dimension}.");
            }
            if (!position.IsFinite() || !velocity.IsFinite()) throw new ArgumentException("Particle state must be finite.");

            masses.Add(mass);
            positions.Add(position.Clone());
            velocities.Add(velocity.Clone());
            accelerationsValid = false;
            return masses.Count - 1;
        }

        /// <summary>Returns a copy of the position of particle <paramref name="index"/>.</summary>
        public VecN GetPosition(int index) => positions[index].Clone();

        /// <summary>Returns a copy of the velocity of particle <paramref name="index"/>.</summary>
        public VecN GetVelocity(int index) => velocities[index].Clone();

        /// <summary>Returns a copy of the acceleration of particle <paramref name="index"/> at the current state.</summary>
        public VecN Acceleration(int index) => EnsureAccelerations()[index].Clone();

        /// <summary>Advances the system by one velocity-Verlet step of size dt.</summary>
        /// <param name="dt">Time step, finite and positive.</param>
        public void Step(double dt)
        {
            if (!double.IsFinite(dt) || dt <= 0.0) throw new ArgumentOutOfRangeException(nameof(dt), "Time step must be finite and positive.");
            if (Count == 0)
            {
                time += dt;
                stepCount++;
                return;
            }

            VecN[] a = EnsureAccelerations();
            int n = Count;

            // Build the trial positions in copies. If the force evaluation throws (for example, coincident particles
            // with zero softening), no stored state has changed yet.
            VecN[] trialPositions = new VecN[n];
            for (int i = 0; i < n; i++)
            {
                VecN moved = positions[i].Clone();
                moved.AddScaledInPlace(dt, velocities[i]);
                moved.AddScaledInPlace(0.5 * dt * dt, a[i]);
                trialPositions[i] = moved;
            }
            VecN[] aNew = ComputeAccelerations(trialPositions);

            // Commit: all of positions, velocities, and accelerations change together, after the last fallible step.
            for (int i = 0; i < n; i++)
            {
                positions[i] = trialPositions[i];
                velocities[i].AddScaledInPlace(0.5 * dt, a[i]);
                velocities[i].AddScaledInPlace(0.5 * dt, aNew[i]);
            }
            accelerations = aNew;
            accelerationsValid = true;
            stepCount++;
            time += dt;
        }

        /// <summary>Runs <paramref name="steps"/> steps and records diagnostics every <paramref name="diagnosticsEvery"/> steps and at the end.</summary>
        /// <param name="dt">Time step.</param>
        /// <param name="steps">Number of steps, non-negative.</param>
        /// <param name="diagnosticsEvery">Recording interval, positive.</param>
        /// <returns>The recorded diagnostics in step order.</returns>
        public List<NBodyDiagnostics> Simulate(double dt, int steps, int diagnosticsEvery)
        {
            if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
            if (diagnosticsEvery <= 0) throw new ArgumentOutOfRangeException(nameof(diagnosticsEvery));
            var record = new List<NBodyDiagnostics> { Diagnostics() };
            for (int s = 1; s <= steps; s++)
            {
                Step(dt);
                if (s % diagnosticsEvery == 0 || s == steps)
                {
                    record.Add(Diagnostics());
                }
            }
            return record;
        }

        /// <summary>Kinetic energy sum 1/2 m v^2.</summary>
        public double KineticEnergy()
        {
            double k = 0.0;
            for (int i = 0; i < Count; i++)
            {
                k += 0.5 * masses[i] * velocities[i].NormSquared();
            }
            return k;
        }

        /// <summary>Pair potential energy, summed over unordered pairs inside the cutoff.</summary>
        public double PotentialEnergy()
        {
            double u = 0.0;
            for (int i = 0; i < Count; i++)
            {
                for (int j = i + 1; j < Count; j++)
                {
                    double r = (positions[i] - positions[j]).Norm();
                    if (r > cutoff) continue;
                    PairForceAndPotential(r, masses[i], masses[j], out _, out double pu);
                    u += pu;
                }
            }
            return u;
        }

        /// <summary>Total linear momentum sum m v.</summary>
        public VecN Momentum()
        {
            VecN p = new VecN(Dimension);
            for (int i = 0; i < Count; i++)
            {
                p.AddScaledInPlace(masses[i], velocities[i]);
            }
            return p;
        }

        /// <summary>Returns the diagnostics at the current state.</summary>
        public NBodyDiagnostics Diagnostics()
        {
            double k = KineticEnergy();
            double u = PotentialEnergy();
            return new NBodyDiagnostics(stepCount, time, k, u, k + u, Momentum());
        }

        private double softenedDistance(double r) => Math.Sqrt(r * r + softening * softening);

        /// <summary>
        /// Force magnitude (along the softened direction) and potential for one pair inside the cutoff, after the
        /// cutoff treatment. Used by both the force loop and the energy, so they always agree.
        /// <list type="bullet">
        /// <item>No cutoff: F(rs), U(rs).</item>
        /// <item><see cref="CutoffMode.PotentialShift"/>: F(rs), U(rs) - U(rcs).</item>
        /// <item><see cref="CutoffMode.ShiftedForce"/>: F(rs) - F(rcs), U(rs) - U(rcs) + F(rcs)(rs - rcs).</item>
        /// </list>
        /// rs is the softened distance and rcs the softened cutoff. Both are evaluated at the softened distance,
        /// so dU/dr = -F holds for the stored radial force.
        /// </summary>
        private void PairForceAndPotential(double r, double massI, double massJ, out double force, out double potential)
        {
            double rs = softenedDistance(r);
            force = law.Force(rs, massI, massJ);
            potential = law.Potential(rs, massI, massJ);
            if (double.IsFinite(cutoff))
            {
                double rcs = softenedDistance(cutoff);
                if (cutoffMode == CutoffMode.SmoothedForce)
                {
                    // V = S U, so F_sw = S F - S' U, with S the switch evaluated at the softened distance.
                    double s = SwitchValue(rs, rcs, out double ds);
                    force = s * force - ds * potential;
                    potential *= s;
                }
                else
                {
                    double uc = law.Potential(rcs, massI, massJ);
                    if (cutoffMode == CutoffMode.PotentialShift)
                    {
                        potential -= uc;
                    }
                    else
                    {
                        double fc = law.Force(rcs, massI, massJ);
                        force -= fc;
                        potential = potential - uc + fc * (rs - rcs);
                    }
                }
            }

            if (!double.IsFinite(force) || !double.IsFinite(potential))
                throw new SimulationException($"Law '{law.Name}' produced a non-finite pair result at r = {r:G17} (softened rs = {rs:G17}).");
        }

        /// <summary>
        /// Switching function S(x) on [0.8 xc, xc]: 1 below the start, 0 at the cutoff, with zero slope at both ends.
        /// <paramref name="ds"/> receives dS/dx (non-positive). Both are exact polynomials in x^2.
        /// </summary>
        private static double SwitchValue(double x, double xc, out double ds)
        {
            double xOn = 0.8 * xc;
            if (x <= xOn) { ds = 0.0; return 1.0; }
            if (x >= xc) { ds = 0.0; return 0.0; }

            double a = xc * xc, b = xOn * xOn, t = x * x;
            double denom = (a - b) * (a - b) * (a - b);
            double s = (a - t) * (a - t) * (a + 2.0 * t - 3.0 * b) / denom;
            ds = -12.0 * x * (a - t) * (t - b) / denom;
            return s;
        }

        private VecN[] EnsureAccelerations()
        {
            if (!accelerationsValid)
            {
                accelerations = ComputeAccelerations(positions);
                accelerationsValid = true;
            }
            return accelerations;
        }

        /// <summary>Accelerations for the given positions. Reads only; throws before any state changes.</summary>
        private VecN[] ComputeAccelerations(IReadOnlyList<VecN> pos)
        {
            int n = Count;
            VecN[] a = new VecN[n];
            for (int i = 0; i < n; i++) a[i] = new VecN(Dimension);

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    VecN delta = pos[i] - pos[j];
                    double r = delta.Norm();
                    if (r > cutoff) continue;
                    if (r == 0.0 && softening == 0.0)
                    {
                        throw new InvalidOperationException($"Particles {i} and {j} overlap with zero softening.");
                    }
                    double rs = softenedDistance(r);
                    if (rs == 0.0) continue;
                    PairForceAndPotential(r, masses[i], masses[j], out double f, out _);
                    // Force on i is f * delta / rs (repulsive when f > 0). Force on j is the opposite.
                    double scale = f / rs;
                    a[i].AddScaledInPlace(scale / masses[i], delta);
                    a[j].AddScaledInPlace(-scale / masses[j], delta);
                }
            }
            return a;
        }
    }
}
