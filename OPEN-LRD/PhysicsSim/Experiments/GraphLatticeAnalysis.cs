using System;
using System.Collections.Generic;
using System.Numerics;

namespace OPEN_LRD.PhysicsSim
{
    /// <summary>
    /// Summary metrics extracted from a graph-lattice run or canonical experiment. Fields that are not
    /// applicable to a run are <see cref="double.NaN"/>; <see cref="Outcome"/> is an optional descriptive label.
    /// </summary>
    public sealed class GraphLatticeRunMetrics
    {
        /// <summary>Signed total load at the last recorded step.</summary>
        public double FinalTotalLoad { get; set; }

        /// <summary>Total absolute load sum_i |S_i| at the last recorded step.</summary>
        public double FinalTotalAbsoluteLoad { get; set; }

        /// <summary>Minimal Euclidean state norm squared at the last recorded step.</summary>
        public double FinalNormSquared { get; set; }

        /// <summary>Full wave energy at the last recorded step, or NaN when the wave law defines none.</summary>
        public double FinalWaveEnergy { get; set; } = double.NaN;

        /// <summary>Largest absolute total conservation error (state plus pending residual) across recorded steps.</summary>
        public double MaxConservationResidual { get; set; }

        /// <summary>Largest signed-load magnitude peak saturation |S_i| across recorded steps.</summary>
        public double PeakSaturation { get; set; }

        /// <summary>Sum of overflow volume across recorded diagnostics steps.</summary>
        public double CumulativeOverflowVolume { get; set; }

        /// <summary>Largest absolute reported overflow residual generated in one pass across recorded steps.</summary>
        public double MaxAbsoluteOverflowResidual { get; set; }

        /// <summary>Largest absolute pending carried residual across recorded steps.</summary>
        public double MaxAbsolutePendingResidual { get; set; }

        /// <summary>Last simulated time when peak saturation stayed at or above half its initial value.</summary>
        public double ClusterLifetime { get; set; } = double.NaN;

        /// <summary>Cosine overlap of initial and final absolute-load distributions, in [0, 1].</summary>
        public double StabilityScore { get; set; } = double.NaN;

        /// <summary>Dominant frequency of the temporal total-absolute-load spectrum, in cycles per unit time.</summary>
        public double SpectralDominantFrequency { get; set; }

        /// <summary>Fraction of non-DC temporal spectral power in the dominant harmonic pair, in [0, 1].</summary>
        public double SpectralPeakFraction { get; set; }

        /// <summary>Fraction of spatial power in the dominant Fourier harmonic pair, in [0, 1].</summary>
        public double EigenmodeFit { get; set; } = double.NaN;

        /// <summary>Packet deflection angle in degrees relative to the initial +x heading.</summary>
        public double DeflectionAngleDegrees { get; set; } = double.NaN;

        /// <summary>Cumulative detected flux at detector subgraph A.</summary>
        public double DetectorA { get; set; } = double.NaN;

        /// <summary>Cumulative detected flux at detector subgraph B.</summary>
        public double DetectorB { get; set; } = double.NaN;

        /// <summary>Normalized coincidence rate 2 min(A,B)/(A+B), in [0, 1].</summary>
        public double CoincidenceRate { get; set; } = double.NaN;

        /// <summary>Normalized anti-coincidence rate |A-B|/(A+B), in [0, 1].</summary>
        public double AntiCoincidenceRate { get; set; } = double.NaN;

        /// <summary>Detector interference visibility (max(A,B)-min(A,B))/(A+B), in [0, 1].</summary>
        public double InterferenceVisibility { get; set; } = double.NaN;

        /// <summary>Optional human-readable deterministic outcome label for an experiment.</summary>
        public string Outcome { get; set; } = string.Empty;

        /// <summary>Conservative emergence classification: "none", "stable-structure", "traveling-front", "cyclic", or "mixed".</summary>
        public string EmergenceClassification { get; set; } = "none";

        /// <summary>Maximum spatial order parameter (standard deviation of absolute node load) over the run.</summary>
        public double OrderParameterMax { get; set; }

        /// <summary>Mean order parameter over the baseline window.</summary>
        public double BaselineOrderMean { get; set; }

        /// <summary>Standard deviation of the order parameter over the baseline window.</summary>
        public double BaselineOrderStd { get; set; }

        /// <summary>First step where the order parameter crosses the early precursor threshold, or -1.</summary>
        public int PrecursorStep { get; set; } = -1;

        /// <summary>First step where the order parameter crosses the emergence threshold, or -1.</summary>
        public int EmergenceStep { get; set; } = -1;

        /// <summary>Steps between early precursor and emergence threshold crossings.</summary>
        public int PrecursorLeadSteps { get; set; }

        /// <summary>Order-parameter growth slope between precursor and emergence steps, per unit time.</summary>
        public double PrecursorGrowthSlope { get; set; }

        /// <summary>Final number of connected active clusters.</summary>
        public int ActiveClusterCount { get; set; }

        /// <summary>Maximum largest-cluster fraction of all nodes.</summary>
        public double LargestClusterFraction { get; set; }

        /// <summary>Maximum consecutive-step lifetime of a qualifying cluster, in simulation time.</summary>
        public double LargestClusterLifetime { get; set; }

        /// <summary>Maximum consecutive steps with a qualifying largest cluster.</summary>
        public double ClusterPersistence { get; set; }

        /// <summary>Step where a persistent cluster first formed, or -1.</summary>
        public int ClusterFormationStep { get; set; } = -1;

        /// <summary>Steps from the order precursor to persistent cluster formation.</summary>
        public int ClusterFormationLeadSteps { get; set; }

        /// <summary>Dominant temporal period of the total-absolute-load signal in simulation time.</summary>
        public double DominantPeriod { get; set; }

        /// <summary>Autocorrelation of the dominant temporal period, in [0, 1].</summary>
        public double CycleCoherence { get; set; }

        /// <summary>Lifetime of the detected cyclic signal in simulation time.</summary>
        public double CycleLifetime { get; set; }

        /// <summary>Step where cyclic behavior first becomes established, or -1.</summary>
        public int CycleFormationStep { get; set; } = -1;

        /// <summary>Steps from the order precursor to cyclic formation.</summary>
        public int CycleFormationLeadSteps { get; set; }

        /// <summary>Peak centroid front speed observed over consecutive active steps, in layout units per time.</summary>
        public double FrontCentroidSpeed { get; set; }

        /// <summary>Net centroid displacement divided by accumulated path length, in [0, 1].</summary>
        public double FrontDirectionality { get; set; }

        /// <summary>Average RMS front width over active steps.</summary>
        public double FrontWidth { get; set; }

        /// <summary>Maximum consecutive steps with front speed above threshold.</summary>
        public double FrontPersistence { get; set; }

        /// <summary>Step where a persistent traveling front first formed, or -1.</summary>
        public int FrontFormationStep { get; set; } = -1;

        /// <summary>Steps from the order precursor to persistent front formation.</summary>
        public int FrontFormationLeadSteps { get; set; }
    }

    /// <summary>Shared analysis helpers for graph-lattice diagnostics and experiment observables.</summary>
    public static class GraphLatticeAnalysis
    {
        /// <summary>Computes common run metrics from a diagnostics sequence.</summary>
        /// <param name="diagnostics">Recorded diagnostics in step order, non-empty.</param>
        /// <param name="dt">Step time used to convert temporal spectral bins to cycles per unit time.</param>
        /// <returns>The metrics; experiment-specific fields remain NaN or zero.</returns>
        public static GraphLatticeRunMetrics FromDiagnostics(IReadOnlyList<GraphLatticeDiagnostics> diagnostics, double dt)
        {
            if (diagnostics is null) throw new ArgumentNullException(nameof(diagnostics));
            if (diagnostics.Count == 0) throw new ArgumentException("Diagnostics sequence must not be empty.", nameof(diagnostics));
            if (!double.IsFinite(dt) || dt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(dt), "Time step must be finite and positive.");

            double maxConservation = 0.0;
            double peak = 0.0;
            double overflowVolume = 0.0;
            double maxResidual = 0.0;
            double maxPending = 0.0;
            for (int i = 0; i < diagnostics.Count; i++)
            {
                GraphLatticeDiagnostics diag = diagnostics[i];
                maxConservation = Math.Max(maxConservation, Math.Abs(diag.ConservationError));
                peak = Math.Max(peak, diag.PeakSaturation);
                overflowVolume += diag.OverflowVolume;
                maxResidual = Math.Max(maxResidual, Math.Abs(diag.OverflowResidual));
                maxPending = Math.Max(maxPending, Math.Abs(diag.PendingResidual));
            }
            GraphLatticeDiagnostics last = diagnostics[diagnostics.Count - 1];
            (double frequency, double peakFraction) = ComputeTemporalSpectrum(diagnostics, dt);
            double initialPeak = diagnostics[0].PeakSaturation;
            return new GraphLatticeRunMetrics
            {
                FinalTotalLoad = last.TotalLoad,
                FinalTotalAbsoluteLoad = last.TotalAbsoluteLoad,
                FinalNormSquared = last.NormSquared,
                FinalWaveEnergy = last.WaveEnergy,
                MaxConservationResidual = maxConservation,
                PeakSaturation = peak,
                CumulativeOverflowVolume = overflowVolume,
                MaxAbsoluteOverflowResidual = maxResidual,
                MaxAbsolutePendingResidual = maxPending,
                ClusterLifetime = ComputeClusterLifetime(diagnostics, initialPeak, 0.5),
                SpectralDominantFrequency = frequency,
                SpectralPeakFraction = peakFraction,
            };
        }

        /// <summary>
        /// Returns the last simulated time at which peak saturation was at least
        /// <paramref name="thresholdFraction"/> times <paramref name="initialPeak"/>.
        /// </summary>
        /// <param name="diagnostics">Recorded diagnostics in step order.</param>
        /// <param name="initialPeak">Reference initial peak saturation.</param>
        /// <param name="thresholdFraction">Fraction of the initial peak, in [0, 1].</param>
        /// <returns>Lifetime in time units, or zero when the initial peak is non-positive.</returns>
        public static double ComputeClusterLifetime(IReadOnlyList<GraphLatticeDiagnostics> diagnostics, double initialPeak,
            double thresholdFraction = 0.5)
        {
            if (diagnostics is null) throw new ArgumentNullException(nameof(diagnostics));
            if (!double.IsFinite(thresholdFraction) || thresholdFraction < 0.0 || thresholdFraction > 1.0)
                throw new ArgumentOutOfRangeException(nameof(thresholdFraction));
            if (!double.IsFinite(initialPeak) || initialPeak <= 0.0) return 0.0;
            double threshold = thresholdFraction * initialPeak;
            double lifetime = 0.0;
            for (int i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].PeakSaturation >= threshold) lifetime = diagnostics[i].Time;
            }
            return lifetime;
        }

        /// <summary>
        /// Cosine overlap of two non-negative load-distribution vectors: dot(a,b)/(|a||b|).
        /// Returns zero when either norm is zero and clamps the result to [0, 1].
        /// </summary>
        /// <param name="initial">Initial absolute-load distribution.</param>
        /// <param name="final">Final absolute-load distribution of the same length.</param>
        public static double ComputeStabilityOverlap(IReadOnlyList<double> initial, IReadOnlyList<double> final)
        {
            if (initial is null) throw new ArgumentNullException(nameof(initial));
            if (final is null) throw new ArgumentNullException(nameof(final));
            if (initial.Count != final.Count)
                throw new ArgumentException("Load distributions must have the same length.");
            double dot = 0.0, normA = 0.0, normB = 0.0;
            for (int i = 0; i < initial.Count; i++)
            {
                double a = Math.Abs(initial[i]);
                double b = Math.Abs(final[i]);
                dot += a * b;
                normA += a * a;
                normB += b * b;
            }
            if (normA <= 0.0 || normB <= 0.0) return 0.0;
            double value = dot / Math.Sqrt(normA * normB);
            if (value < 0.0) value = 0.0;
            if (value > 1.0) value = 1.0;
            return value;
        }

        /// <summary>
        /// Computes the dominant temporal harmonic of the recorded total-absolute-load history using the FFT.
        /// The mean is removed before transforming; the DC bin is excluded from the power denominator.
        /// </summary>
        /// <param name="diagnostics">Recorded diagnostics in step order.</param>
        /// <param name="dt">Time between diagnostics samples (or the sample stride if recorded sparsely).</param>
        /// <returns>Dominant frequency in cycles per unit time and fraction of non-DC power in its harmonic pair.</returns>
        public static (double Frequency, double PeakFraction) ComputeTemporalSpectrum(IReadOnlyList<GraphLatticeDiagnostics> diagnostics, double dt)
        {
            if (diagnostics is null) throw new ArgumentNullException(nameof(diagnostics));
            if (!double.IsFinite(dt) || dt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(dt), "Sample time must be finite and positive.");
            if (diagnostics.Count < 2) return (0.0, 0.0);
            double[] samples = new double[diagnostics.Count];
            for (int i = 0; i < samples.Length; i++) samples[i] = diagnostics[i].TotalAbsoluteLoad;
            return ComputeHarmonic(samples, dt);
        }

        /// <summary>
        /// Fraction of non-DC discrete Fourier power carried by the dominant conjugate harmonic pair of a real
        /// spatial sample sequence (for example a ring ladder). Returns zero for empty, constant, or non-finite data.
        /// </summary>
        /// <param name="samples">Real spatial samples.</param>
        public static double ComputeEigenmodeFit(IReadOnlyList<double> samples)
        {
            if (samples is null) throw new ArgumentNullException(nameof(samples));
            if (samples.Count < 2) return 0.0;
            double[] values = new double[samples.Count];
            for (int i = 0; i < values.Length; i++) values[i] = samples[i];
            (_, double fraction) = ComputeHarmonic(values, 1.0);
            return fraction;
        }

        private static (double Frequency, double PeakFraction) ComputeHarmonic(double[] samples, double sampleSpacing)
        {
            int n = samples.Length;
            if (n < 2) return (0.0, 0.0);
            double mean = 0.0;
            for (int i = 0; i < n; i++)
            {
                if (!double.IsFinite(samples[i])) return (0.0, 0.0);
                mean += samples[i];
            }
            mean /= n;
            Complex[] input = new Complex[n];
            for (int i = 0; i < n; i++) input[i] = new Complex(samples[i] - mean, 0.0);
            Complex[] spectrum = Fft.Transform(input, false);
            double[] power = new double[n];
            double total = 0.0;
            for (int k = 1; k < n; k++)
            {
                double magnitude = spectrum[k].Magnitude;
                power[k] = magnitude * magnitude;
                total += power[k];
            }
            if (!(total > 0.0)) return (0.0, 0.0);

            double bestPair = 0.0;
            int bestBin = 0;
            int maxBin = n / 2;
            for (int k = 1; k <= maxBin; k++)
            {
                int partner = n - k;
                double pairPower = power[k];
                if (partner != k) pairPower += power[partner];
                if (pairPower > bestPair)
                {
                    bestPair = pairPower;
                    bestBin = k;
                }
            }
            double frequency = bestBin / (n * sampleSpacing);
            double fraction = bestPair / total;
            if (fraction < 0.0) fraction = 0.0;
            if (fraction > 1.0) fraction = 1.0;
            return (frequency, fraction);
        }
    }
}
