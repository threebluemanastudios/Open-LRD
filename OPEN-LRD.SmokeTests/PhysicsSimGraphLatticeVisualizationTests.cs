using System;
using System.Collections.Generic;
using System.Linq;
using OPEN_LRD.PhysicsSim;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticeVisualizationTests
    {
        public static void RunAll()
        {
            Run("Graph lattice fixed and routing-cost spring embeddings are deterministic and finite", TestEmbeddings);
            Run("Graph lattice visualization thresholds nodes and selects top-flux edges deterministically", TestVisualizationHelpers);
            Run("Graph lattice snapshot validation rejects bad topology and layout arrays", TestSnapshotTopologyValidation);
        }

        private static GraphLatticeSnapshot BuildChainSnapshot(double[] edgeCosts, double[] edgeFluxes, double[] saturations)
        {
            int nodes = saturations.Length;
            int edges = edgeCosts.Length;
            double[] states = new double[nodes * 2];
            int[] dominant = new int[nodes];
            int[] edgeA = new int[edges];
            int[] edgeB = new int[edges];
            for (int e = 0; e < edges; e++)
            {
                edgeA[e] = e;
                edgeB[e] = e + 1;
            }
            double[] layout = new double[nodes * 2];
            for (int i = 0; i < nodes; i++)
            {
                layout[i * 2] = i;
                states[i * 2] = saturations[i];
                dominant[i] = Math.Abs(saturations[i]) > 0 ? 0 : 1;
            }
            return new GraphLatticeSnapshot(0, 0.0, 1, 2, edges, states, saturations, dominant, edgeA, edgeB,
                edgeCosts, edgeFluxes, 2, layout, new GraphLatticeDiagnostics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        }

        private static void TestEmbeddings()
        {
            GraphLatticeSnapshot snapshot = BuildChainSnapshot(new[] { 0.1, 2.0 }, new double[4], new[] { 0.1, 0.2, 0.3 });
            GraphLatticeCostEmbedding fixedA = new GraphLatticeCostEmbedding(snapshot, GraphLatticeEmbeddingMode.Fixed, 2, 1);
            GraphLatticeCostEmbedding fixedB = new GraphLatticeCostEmbedding(snapshot, GraphLatticeEmbeddingMode.Fixed, 2, 1);
            Assert(fixedA.Landmarks.SequenceEqual(new[] { 0 }), "Lowest-load node chosen as landmark.");
            for (int node = 0; node < 3; node++)
            {
                VecN pa = fixedA.GetPosition(node), pb = fixedB.GetPosition(node);
                for (int d = 0; d < 3; d++)
                {
                    Assert(double.IsFinite(pa[d]) && pa[d] == pb[d], "Fixed projection is deterministic and finite.");
                }
            }
            double[] before = fixedA.CopyPositions();
            fixedA.Update(snapshot);
            double[] after = fixedA.CopyPositions();
            Assert(before.SequenceEqual(after) && fixedA.UpdateCount == 0, "Fixed mode ignores updates.");

            GraphLatticeSnapshot changedEdge = BuildChainSnapshot(new[] { 0.1, 2.0 }, new double[4], new[] { 0.1, 0.2, 0.3 });
            GraphLatticeSnapshot variant = new GraphLatticeSnapshot(0, 0, 1, 2, 2, new double[6], new[] { 0.1, 0.2, 0.3 },
                new[] { 0, 0, 0 }, new[] { 0, 0 }, new[] { 1, 2 }, new[] { 1.0, 1.0 }, new double[4], 2,
                new[] { 0.0, 0.0, 1.0, 0.0, 2.0, 0.0 }, changedEdge.Diagnostics);
            Assert(!fixedA.MatchesTopology(variant), "Different edge endpoints do not match topology.");

            GraphLatticeCostEmbedding springsA = new GraphLatticeCostEmbedding(snapshot, GraphLatticeEmbeddingMode.RoutingCostSprings, 4, 1);
            GraphLatticeCostEmbedding springsB = new GraphLatticeCostEmbedding(snapshot, GraphLatticeEmbeddingMode.RoutingCostSprings, 4, 1);
            for (int step = 0; step < 80; step++)
            {
                springsA.Update(snapshot);
                springsB.Update(snapshot);
            }
            Assert(springsA.UpdateCount == 80, "Spring update count increments once per Update call.");
            double[] aPositions = springsA.CopyPositions();
            double[] bPositions = springsB.CopyPositions();
            Assert(aPositions.SequenceEqual(bPositions), "Spring embedding updates are bit-identical.");
            VecN p0 = springsA.GetPosition(0), p1 = springsA.GetPosition(1), p2 = springsA.GetPosition(2);
            double lowCostDistance = (p1 - p0).Norm();
            double highCostDistance = (p2 - p1).Norm();
            Assert(lowCostDistance < highCostDistance,
                $"Low-cost edge should compress more than high-cost edge ({lowCostDistance:F4} vs {highCostDistance:F4}).");
            for (int node = 0; node < 3; node++)
            {
                VecN p = springsA.GetPosition(node);
                Assert(double.IsFinite(p[0]) && double.IsFinite(p[1]) && double.IsFinite(p[2]), "Spring positions stay finite.");
                Assert(p.Norm() <= 2.51, "Spring positions stay within the bounded radius.");
            }
            AssertThrows<ArgumentException>(() => springsA.Update(variant), "Spring update rejects mismatched topology.");
            AssertThrows<ArgumentOutOfRangeException>(() => new GraphLatticeCostEmbedding(snapshot, GraphLatticeEmbeddingMode.Fixed, 0), "Iterations must be positive.");
            AssertThrows<ArgumentOutOfRangeException>(() => new GraphLatticeCostEmbedding(snapshot, GraphLatticeEmbeddingMode.Fixed, 2, 4), "Landmarks cannot exceed nodes.");
        }

        private static void TestVisualizationHelpers()
        {
            Assert(GraphLatticeVisualization.NodeSizeFactor(0.0) == 0.0, "Zero saturation has zero size factor.");
            Assert(GraphLatticeVisualization.NodeSizeFactor(1.0) == 1.0, "Unit saturation has full size factor.");
            Assert(GraphLatticeVisualization.NodeSizeFactor(0.5) > 0.0 && GraphLatticeVisualization.NodeSizeFactor(0.5) < 1.0,
                "Size factor monotonically spans (0, 1).");
            AssertEqual(GraphLatticeVisualization.NodeOpacityFactor(0.0), 0.1, "Vacuum opacity floor", 1e-15);
            AssertEqual(GraphLatticeVisualization.NodeOpacityFactor(1.0), 1.0, "Full saturation opacity", 1e-15);
            Assert(GraphLatticeVisualization.IsVisibleAtThreshold(0.1, 0.05), "Node above S_min is visible.");
            Assert(!GraphLatticeVisualization.IsVisibleAtThreshold(0.01, 0.05), "Node below S_min is culled.");
            Assert(GraphLatticeVisualization.IsVisibleAtThreshold(0.0, -1.0), "Negative S_min uses zero threshold.");

            double[] costs = new double[20];
            double[] fluxes = new double[20];
            for (int e = 0; e < 20; e++)
            {
                costs[e] = 1.0;
                fluxes[e] = 1.0;
            }
            fluxes[0] = 10.0;
            fluxes[19] = 9.0;
            GraphLatticeSnapshot snapshot = new GraphLatticeSnapshot(0, 0, 1, 1, 20, new double[] { 0.5, -0.2 }, new double[] { 0.5, -0.2 },
                new[] { 0, 0 }, new int[20], Enumerable.Repeat(1, 20).ToArray(), costs, fluxes, 0, Array.Empty<double>(),
                new GraphLatticeDiagnostics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            Assert(GraphLatticeVisualization.EdgeFluxMagnitude(snapshot, 0) == 10.0, "Edge flux magnitude sums component absolutes.");
            int[] topOne = GraphLatticeVisualization.TopFluxEdgeIndices(snapshot, 0.05);
            Assert(topOne.SequenceEqual(new[] { 0 }), "Top 5% of 20 edges selects the highest-flux edge.");
            int[] topThree = GraphLatticeVisualization.TopFluxEdgeIndices(snapshot, 0.15);
            Assert(topThree.SequenceEqual(new[] { 0, 19, 1 }), "Top edges sort by flux desc then edge index asc.");
            Assert(GraphLatticeVisualization.TopFluxEdgeIndices(snapshot, 0.0).Length == 0, "Zero fraction selects no edges.");
            Assert(GraphLatticeVisualization.TopFluxEdgeIndices(snapshot, 2.0).Length == 20, "Fraction clamps to 1.");
            Assert(GraphLatticeVisualization.IsComponentEnabled(ulong.MaxValue, 3), "All components enabled by default mask.");
            GraphLatticeSnapshot dim2 = new GraphLatticeSnapshot(0, 0, 1, 2, 1,
                new[] { 0.4, 0.2, -0.3, 0.1 }, new[] { 0.6, -0.2 }, new[] { 1, 0 },
                new[] { 0 }, new[] { 1 }, new[] { 1.0 }, new[] { 2.0, -3.0 }, 0, Array.Empty<double>(),
                new GraphLatticeDiagnostics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            AssertEqual(GraphLatticeVisualization.EffectiveSaturation(dim2, 0, 1UL), 0.4, "Mask component 0 saturation", 1e-15);
            AssertEqual(GraphLatticeVisualization.EffectiveSaturation(dim2, 0, 2UL), 0.2, "Mask component 1 saturation", 1e-15);
            AssertEqual(GraphLatticeVisualization.EffectiveSaturation(dim2, 0, 3UL), 0.6, "Combined mask saturation", 1e-15);
            Assert(GraphLatticeVisualization.EffectiveSaturation(dim2, 0, 0UL) == 0.0, "Empty mask yields zero saturation.");
            Assert(GraphLatticeVisualization.EffectiveDominantComponent(dim2, 0, 1UL) == 0 &&
                   GraphLatticeVisualization.EffectiveDominantComponent(dim2, 0, 2UL) == 1 &&
                   GraphLatticeVisualization.EffectiveDominantComponent(dim2, 0, 3UL) == 0,
                "Component mask filters dominant component.");
            Assert(GraphLatticeVisualization.EdgeFluxMagnitude(dim2, 0, 1UL) == 2.0 &&
                   GraphLatticeVisualization.EdgeFluxMagnitude(dim2, 0, 2UL) == 3.0 &&
                   GraphLatticeVisualization.EdgeFluxMagnitude(dim2, 0, 3UL) == 5.0,
                "Edge flux magnitude respects component mask.");
        }

        private static void TestSnapshotTopologyValidation()
        {
            double[] states = new double[6];
            double[] sats = new double[3];
            int[] dominant = new int[3];
            double[] costs = new double[2];
            double[] fluxes = new double[4];
            GraphLatticeDiagnostics diag = new GraphLatticeDiagnostics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, states, sats, dominant,
                new[] { 0, 1 }, new[] { 1, 3 }, costs, fluxes, 0, Array.Empty<double>(), diag), "Out-of-range edge endpoint rejected.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, states, sats, dominant,
                new[] { 0, 1 }, new[] { 0, 2 }, costs, fluxes, 0, Array.Empty<double>(), diag), "Self-loop edge rejected.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, states, sats, dominant,
                new[] { 0, 1 }, new[] { 1, 2 }, costs, fluxes, 1, Array.Empty<double>(), diag), "Layout length mismatch rejected.");
            AssertThrows<ArgumentException>(() => new GraphLatticeSnapshot(0, 0, 1, 2, 2, states, sats, dominant,
                new[] { 0, 1 }, new[] { 1, 2 }, costs, fluxes, 0, new[] { 1.0 }, diag), "Unexpected layout positions rejected.");
        }
    }
}
