using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using OPEN_LRD.Foundations;
using OPEN_LRD.Persistence;

namespace OPEN_LRD.SmokeTests
{
    /// <summary>
    /// Opt-in load benchmark for disk-paged checkpoints. Generates a store of trusted senses,
    /// then repeatedly opens it and materializes it, recording elapsed time, GC collection
    /// counts per generation, managed allocation on the calling thread, and total GC pause time.
    /// Run with: <c>--store-bench [senseCount] [iterations]</c>.
    /// </summary>
    internal static class StoreLoadBenchmark
    {
        internal static void Run(int senseCount, int iterations)
        {
            string directory = Path.Combine(Path.GetTempPath(), "open-lrd-store-bench-" + senseCount.ToString() + "-" + Guid.NewGuid().ToString("N"));
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                Stopwatch generation = Stopwatch.StartNew();
                using (core.SuspendPresentationRecalculation())
                {
                    for (int i = 0; i < senseCount; i++)
                    {
                        if (!core.AddTrustedSense(new SenseBox(Guid.NewGuid())))
                            throw new InvalidOperationException("Benchmark sense was rejected.");
                    }
                }
                generation.Stop();

                Stopwatch write = Stopwatch.StartNew();
                core.StreamTrustedDictionariesToDisk(directory);
                write.Stop();

                core.ResetCore();
                core.InitializeCore();
                core.OpenDiskStore(directory, 0);
                int formatVersion = core.GetDiskStoreDiagnostics()?.FormatVersion ?? -1;

                Console.WriteLine($"Store bench: senses={senseCount:N0}, format=v{formatVersion}, iterations={iterations}");
                Console.WriteLine($"Generation {generation.Elapsed.TotalSeconds:F2} s, write {write.Elapsed.TotalSeconds:F2} s");
                Console.WriteLine("iter | store open ms | core open ms | materialize ms | gen0 | gen1 | gen2 | alloc MB | GC pause ms");

                List<double> materializeTimes = new List<double>();
                for (int iteration = 1; iteration <= iterations; iteration++)
                {
                    // Store-only phase: hashing, index load, and CRC validation without core rebuild.
                    Stopwatch storeTimer = Stopwatch.StartNew();
                    using (PartitionedBinaryStore store = PartitionedBinaryStore.Open(directory, 0))
                    {
                        storeTimer.Stop();
                        _ = store.GetRecordCount(DiskPartition.Senses);
                    }
                    double storeOpenMs = storeTimer.Elapsed.TotalMilliseconds;

                    core.ResetCore();
                    core.InitializeCore();

                    Stopwatch openTimer = Stopwatch.StartNew();
                    core.OpenDiskStore(directory, 0);
                    openTimer.Stop();

                    // Snapshot GC state immediately before materialization so the counters cover only that phase.
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    TimeSpan pauseBefore = GC.GetTotalPauseDuration();

                    Stopwatch materialize = Stopwatch.StartNew();
                    core.MaterializeDiskStore();
                    materialize.Stop();

                    int d0 = GC.CollectionCount(0) - g0;
                    int d1 = GC.CollectionCount(1) - g1;
                    int d2 = GC.CollectionCount(2) - g2;
                    double allocMb = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / 1048576.0;
                    double pauseMs = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds;
                    materializeTimes.Add(materialize.Elapsed.TotalMilliseconds);

                    Console.WriteLine($"{iteration,4} | {storeOpenMs,8:F1} | {openTimer.Elapsed.TotalMilliseconds,7:F1} | {materialize.Elapsed.TotalMilliseconds,14:F1} | {d0,4} | {d1,4} | {d2,4} | {allocMb,8:F1} | {pauseMs,11:F1}");
                }

                materializeTimes.Sort();
                double median = materializeTimes[materializeTimes.Count / 2];
                Console.WriteLine($"Median materialize: {median:F1} ms over {materializeTimes.Count} runs");
            }
            finally
            {
                core.ResetCore();
                core.InitializeCore();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}

namespace OPEN_LRD.SmokeTests
{
    /// <summary>
    /// Merge benchmark. The base store is loaded into memory (untimed). Each iteration times
    /// <c>StreamTrustedDictionariesFromDisk(incoming, replaceExisting: false)</c> of a second store with disjoint senses.
    /// Run with: <c>--merge-bench [sensesPerStore] [iterations]</c>.
    /// </summary>
    internal static class MergeLoadBenchmark
    {
        internal static void Run(int sensesPerStore, int iterations)
        {
            string tag = Guid.NewGuid().ToString("N");
            string baseDirectory = Path.Combine(Path.GetTempPath(), "open-lrd-merge-base-" + tag);
            string incomingDirectory = Path.Combine(Path.GetTempPath(), "open-lrd-merge-incoming-" + tag);
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                WriteSenses(core, sensesPerStore, baseDirectory);
                WriteSenses(core, sensesPerStore, incomingDirectory);

                Console.WriteLine($"Merge bench: senses per store={sensesPerStore:N0}, iterations={iterations}");
                Console.WriteLine("iter | merge ms | gen0 | gen1 | gen2 | alloc MB | GC pause ms | trusted nodes");
                List<double> times = new List<double>();
                for (int iteration = 1; iteration <= iterations; iteration++)
                {
                    core.ResetCore();
                    core.InitializeCore();
                    core.StreamTrustedDictionariesFromDisk(baseDirectory, true, true, 0);

                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    TimeSpan pauseBefore = GC.GetTotalPauseDuration();

                    Stopwatch timer = Stopwatch.StartNew();
                    core.StreamTrustedDictionariesFromDisk(incomingDirectory, false, false, 0);
                    timer.Stop();

                    int d0 = GC.CollectionCount(0) - g0;
                    int d1 = GC.CollectionCount(1) - g1;
                    int d2 = GC.CollectionCount(2) - g2;
                    double allocMb = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / 1048576.0;
                    double pauseMs = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds;
                    times.Add(timer.Elapsed.TotalMilliseconds);
                    int merged = core.GetTrustedNodeCount();
                    Console.WriteLine($"{iteration,4} | {timer.Elapsed.TotalMilliseconds,8:F1} | {d0,4} | {d1,4} | {d2,4} | {allocMb,8:F1} | {pauseMs,11:F1} | {merged,13:N0}");
                }
                times.Sort();
                Console.WriteLine($"Median merge: {times[times.Count / 2]:F1} ms over {times.Count} runs");
            }
            finally
            {
                core.ResetCore();
                core.InitializeCore();
                if (Directory.Exists(baseDirectory)) Directory.Delete(baseDirectory, true);
                if (Directory.Exists(incomingDirectory)) Directory.Delete(incomingDirectory, true);
            }
        }

        private static void WriteSenses(LRD_Core core, int count, string directory)
        {
            core.ResetCore();
            core.InitializeCore();
            using (core.SuspendPresentationRecalculation())
            {
                for (int i = 0; i < count; i++)
                {
                    if (!core.AddTrustedSense(new SenseBox(Guid.NewGuid())))
                        throw new InvalidOperationException("Benchmark sense was rejected.");
                }
            }
            core.StreamTrustedDictionariesToDisk(directory);
        }
    }
}
