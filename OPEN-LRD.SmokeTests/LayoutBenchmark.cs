using System;
using System.Collections.Generic;
using System.Diagnostics;
using OPEN_LRD.Foundations;

namespace OPEN_LRD.SmokeTests
{
    /// <summary>
    /// Layout calculation benchmark for the spatial-hash collision solver (S7). Builds a seeded
    /// single-bucket graph, discards one warm-up calculation, then times repeated
    /// <c>NodeLayoutCalculator.Calculate</c> calls.
    /// Run with: <c>--layout-bench [nodes] [calls]</c>.
    /// </summary>
    internal static class LayoutBenchmark
    {
        internal static void Run(int nodeCount, int calls)
        {
            var random = new Random(20261211);
            var ids = new Guid[nodeCount];
            var snapshots = new Dictionary<Guid, NodeDerivationSnapshot>(nodeCount);
            for (int i = 0; i < nodeCount; i++)
            {
                byte[] idBytes = new byte[16];
                random.NextBytes(idBytes);
                ids[i] = new Guid(idBytes);
            }

            for (int i = 0; i < nodeCount; i++)
            {
                var links = new List<NodeDerivationLink>();
                if (i > 0)
                {
                    links.Add(new NodeDerivationLink(Guid.NewGuid(), NodeRelationType.Custom, 0.7, ids[i - 1]));
                }
                if (i + 1 < nodeCount)
                {
                    links.Add(new NodeDerivationLink(Guid.NewGuid(), NodeRelationType.Custom, 0.7, ids[i + 1]));
                }
                snapshots[ids[i]] = new NodeDerivationSnapshot(ids[i], ids[i], NodeTargetKind.Symbol, true,
                    NodeRelationType.Custom, 0.5, 1.0, "bench", links, links.ConvertAll(link => link.OtherNodeId));
            }

            Dictionary<Guid, double> sizes = snapshots.ToDictionary(
                pair => pair.Key, pair => NodePresentationCalculator.CalculateSize(pair.Value));
            var splitKinds = new[] { NodeTargetKind.Symbol };

            // Warm-up pass (discarded): absorbs JIT tiering and cold caches.
            NodeLayoutResult warmup = NodeLayoutCalculator.Calculate(
                snapshots, sizes, splitKinds, new NodeLayoutOptions());
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            NodeLayoutResult result = warmup;
            for (int call = 0; call < calls; call++)
            {
                result = NodeLayoutCalculator.Calculate(snapshots, sizes, splitKinds, new NodeLayoutOptions());
            }
            timer.Stop();
            double allocMb = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / 1048576.0;

            Console.WriteLine($"Layout bench: nodes={nodeCount:N0} (single bucket), calls={calls}, warm-up discarded");
            Console.WriteLine($"Per call: {timer.Elapsed.TotalMilliseconds / calls:F2} ms, alloc {allocMb / calls:F2} MB, " +
                              $"overlapPairs={result.OverlapPairCount}, worstRatio={result.WorstOverlapRatio:G6}, " +
                              $"collisionIterations={result.CollisionIterations}");
        }
    }
}
