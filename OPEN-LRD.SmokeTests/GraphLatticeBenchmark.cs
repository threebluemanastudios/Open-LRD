using System;
using System.Diagnostics;
using System.Globalization;
using OPEN_LRD.PhysicsSim;

namespace OPEN_LRD.SmokeTests
{
    internal static class GraphLatticeBenchmark
    {
        private static readonly string[] Presets =
        {
            "soliton-stability", "geodesic-bending", "interferometer", "two-packet-collision",
        };

        internal static void Run()
        {
            // Discarded warm-up pass (JIT tiering, caches, and frequency scaling).
            foreach (string preset in Presets) _ = GraphLatticeExperiments.RunPreset(preset);

            CultureInfo inv = CultureInfo.InvariantCulture;
            foreach (string preset in Presets)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                GraphLatticeExperimentResult result = GraphLatticeExperiments.RunPreset(preset);
                stopwatch.Stop();
                GraphLatticeRunMetrics metrics = result.Metrics;
                Console.WriteLine(
                    $"{preset}: {stopwatch.Elapsed.TotalMilliseconds.ToString("F1", inv)} ms | " +
                    $"hash={result.ConfigHash} | outcome={metrics.Outcome} | " +
                    $"peak={metrics.PeakSaturation.ToString("R", inv)} | " +
                    $"stability={metrics.StabilityScore.ToString("R", inv)} | " +
                    $"spectralPeak={metrics.SpectralPeakFraction.ToString("R", inv)} | " +
                    $"eigenmodeFit={metrics.EigenmodeFit.ToString("R", inv)} | " +
                    $"deflection={metrics.DeflectionAngleDegrees.ToString("R", inv)} | " +
                    $"detectorA={metrics.DetectorA.ToString("R", inv)} | detectorB={metrics.DetectorB.ToString("R", inv)} | " +
                    $"visibility={metrics.InterferenceVisibility.ToString("R", inv)} | " +
                    $"conservationResidual={metrics.MaxConservationResidual.ToString("R", inv)}");
            }
        }
    }
}
