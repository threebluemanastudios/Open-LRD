using System;
using System.Collections.Generic;
using System.Diagnostics;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.SmokeTests
{
    /// <summary>
    /// Presentation recalculation benchmark. Builds a seeded graph of senses and links in memory, then times
    /// repeated <c>RecalculateAllNodePresentations()</c> calls and records allocation per call.
    /// Run with: <c>--recalc-bench [senses] [linksPerSense] [calls]</c>.
    /// Node collision resolution uses the spatial-hash solver at every scale; graphs of 256 nodes
    /// or fewer additionally run the bounded link-clearance passes.
    /// </summary>
    internal static class RecalcBenchmark
    {
        internal static void Run(int senseCount, int linksPerSense, int calls)
        {
            LRD_Core core = LRD_Core.Instance;
            try
            {
                core.ResetCore();
                core.InitializeCore();
                Random random = new Random(20240601);
                List<Guid> senseIds = new List<Guid>(senseCount);
                using (core.SuspendPresentationRecalculation())
                {
                    for (int i = 0; i < senseCount; i++)
                    {
                        byte[] idBytes = new byte[16];
                        random.NextBytes(idBytes);
                        Guid senseId = new Guid(idBytes);
                        if (!core.AddTrustedSense(new SenseBox(senseId))) throw new InvalidOperationException("Sense rejected.");
                        senseIds.Add(senseId);
                    }
                    int linkCount = senseCount * linksPerSense;
                    for (int i = 0; i < linkCount; i++)
                    {
                        Guid source = senseIds[random.Next(senseIds.Count)];
                        Guid target = senseIds[random.Next(senseIds.Count)];
                        if (source == target) continue;
                        core.AddTrustedLink(
                            core.GetTrustedNodeByTarget(NodeTargetKind.Sense, source)!.GetNodeID(),
                            core.GetTrustedNodeByTarget(NodeTargetKind.Sense, target)!.GetNodeID(),
                            NodeRelationType.Custom, 0.5 + random.NextDouble() * 0.5, "rel" + i);
                    }
                }

                core.RecalculateAllNodePresentations();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                Stopwatch timer = Stopwatch.StartNew();
                for (int call = 0; call < calls; call++) core.RecalculateAllNodePresentations();
                timer.Stop();
                double allocMb = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / 1048576.0;

                Console.WriteLine($"Recalc bench: nodes={senseCount:N0}, links per node={linksPerSense}, calls={calls}");
                Console.WriteLine($"Per call: {timer.Elapsed.TotalMilliseconds / calls:F2} ms, alloc {allocMb / calls:F2} MB, " +
                                  $"gen0 {(GC.CollectionCount(0) - g0) / (double)calls:F2}, gen1 {(GC.CollectionCount(1) - g1) / (double)calls:F2}, " +
                                  $"gen2 {GC.CollectionCount(2) - g2}");
            }
            finally
            {
                core.ResetCore();
                core.InitializeCore();
            }
        }
    }
}
