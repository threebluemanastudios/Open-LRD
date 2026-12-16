using System;
using System.Collections.Generic;
using System.Linq;
using OPEN_LRD;
using OPEN_LRD.Foundations;
using OPEN_LRD.PhysicsSim;
using OPEN_LRD.PhysicsSim.Bridge;
using static OPEN_LRD.SmokeTests.Program;

namespace OPEN_LRD.SmokeTests
{
    internal static class PhysicsSimGraphLatticeImportTests
    {
        public static void RunAll()
        {
            Run("Graph lattice Phase 6 import maps trusted nodes, edges, weights, and core layout positions", TestImportMapping);
            Run("Graph lattice Phase 6 import filters seeds, hops, authors, relation types, weights, and edge caps", TestImportFiltering);
            Run("Graph lattice Phase 6 import computes deterministic fallback layout coordinates", TestFallbackLayout);
            Run("Graph lattice Phase 6 import validates options and missing inputs", TestImportValidation);
        }

        private sealed class Fixture : IDisposable
        {
            internal Fixture()
            {
                Core = LRD_Core.Instance;
                Core.ResetCore();
                Core.InitializeCore();
                for (int i = 0; i < 4; i++)
                {
                    Guid senseId = Guid.NewGuid();
                    Assert(Core.AddTrustedSense(new SenseBox(senseId)), "Fixture sense should be trusted.");
                    Guid nodeId = Core.GetTrustedNodeByTarget(NodeTargetKind.Sense, senseId)!.GetNodeID();
                    NodeIds.Add(nodeId);
                    SenseIds.Add(senseId);
                }
                Assert(Core.AddReasoningLink(NodeIds[0], NodeIds[1], NodeRelationType.Custom, 0.6, "forward", "alice"),
                    "Forward link should be added.");
                Assert(Core.AddReasoningLink(NodeIds[1], NodeIds[0], NodeRelationType.Custom, 0.4, "reverse", "bob"),
                    "Reverse link should be added.");
                Assert(Core.AddReasoningLink(NodeIds[1], NodeIds[2], NodeRelationType.Custom, 0.8, "alice-n1-n2", "alice"),
                    "Second alice link should be added.");
                Assert(Core.AddReasoningLink(NodeIds[2], NodeIds[3], NodeRelationType.Custom, 0.2, "bob-n2-n3", "bob"),
                    "Bob link should be added.");
                Assert(Core.AddReasoningLink(NodeIds[0], NodeIds[3], NodeRelationType.Custom, 0.5, "alice-shortcut", "alice"),
                    "Shortcut link should be added.");
                Assert(Core.AddReasoningLink(NodeIds[0], NodeIds[2], NodeRelationType.Custom, 0.1, "alice-weak", "alice"),
                    "Weak alice link should be added.");
            }

            internal LRD_Core Core { get; }
            internal List<Guid> NodeIds { get; } = new List<Guid>();
            internal List<Guid> SenseIds { get; } = new List<Guid>();

            public void Dispose() => Core.ResetCore();
        }

        private static GraphLatticeImportOptions SeedOptions(Fixture fixture) => new GraphLatticeImportOptions
        {
            SeedNodeIds = fixture.NodeIds,
        };

        private static GraphLatticeImportedEdge? FindEdge(GraphLatticeSubgraphImport import, Guid first, Guid second)
        {
            if (!import.TryGetNodeIndex(first, out int a) || !import.TryGetNodeIndex(second, out int b)) return null;
            if (a > b) (a, b) = (b, a);
            return import.ImportedEdges.FirstOrDefault(edge => edge.NodeA == a && edge.NodeB == b);
        }

        private static void TestImportMapping()
        {
            using Fixture fixture = new Fixture();
            GraphLatticeSubgraphImport import = GraphLatticeGraphImport.Import(fixture.Core, SeedOptions(fixture));
            Assert(import.Topology.NodeCount == 4 && import.NodeIds.Count == 4, "All four trusted senses imported.");
            Assert(import.Topology.EdgeCount == import.ImportedEdges.Count, "Imported edge mapping matches topology count.");
            Assert(import.Topology.EdgeCount == 5, $"Expected 5 collapsed undirected edges, got {import.Topology.EdgeCount}.");
            Assert(import.NodeIndexByNodeId.Count == 4, "Node ID index map complete.");
            for (int node = 0; node < import.Topology.NodeCount; node++)
            {
                Assert(import.GetNodeIndex(import.GetNodeId(node)) == node, "Node index round-trips through node ID.");
                Assert(import.NodeKinds[node] == NodeTargetKind.Sense, "Node kind mapping preserved.");
            }
            for (int edge = 0; edge < import.Topology.EdgeCount; edge++)
            {
                GraphLatticeImportedEdge mapped = import.ImportedEdges[edge];
                Assert(mapped.EdgeIndex == edge, "Edge index mapping aligned.");
                Assert(mapped.NodeA == import.Topology.EdgeA[edge] && mapped.NodeB == import.Topology.EdgeB[edge],
                    "Edge endpoint mapping matches topology.");
                Assert(mapped.NodeIdA == import.NodeIds[mapped.NodeA] && mapped.NodeIdB == import.NodeIds[mapped.NodeB],
                    "Edge endpoint IDs match node mapping.");
                Assert(mapped.BaseWeight > 0.0 && mapped.BaseWeight == import.Topology.GetBaseWeight(edge),
                    "Edge base weight matches topology.");
                Assert(mapped.DirectedLinkCount == mapped.AssertionIds.Count &&
                       mapped.DirectedLinkCount == mapped.RelationTypes.Count, "Edge provenance lists align.");
                Assert(mapped.DirectedLinkCount == mapped.Labels.Count, "Edge label list aligns.");
            }
            GraphLatticeImportedEdge? combined = FindEdge(import, fixture.NodeIds[0], fixture.NodeIds[1]);
            Assert(combined is not null, "Forward/reverse assertions collapse into one undirected edge.");
            AssertEqual(combined!.BaseWeight, 1.0, "Collapsed weight is sum of directed assertion weights", 1e-12);
            Assert(combined.DirectedLinkCount == 2 && combined.RelationTypes.All(r => r == NodeRelationType.Custom),
                "Collapsed edge retains both directed assertions and relation types.");
            Assert(combined.Labels.Contains("forward") && combined.Labels.Contains("reverse"), "Collapsed edge retains both labels.");
            Assert(combined.AssertionIds.Count == 2 && combined.AssertionIds.Distinct().Count() == 2, "Distinct assertion IDs retained.");

            Assert(import.Topology.HasLayoutPositions, "Imported topology has layout coordinates.");
            Assert(import.LayoutSource == GraphLatticeImportLayoutSource.ExistingCoreLayout, "Default auto import reuses core layout.");
            Assert(import.Topology.LayoutDimension == 3, "Core layout uses 3D coordinates.");
            Dictionary<Guid, VecN> expectedPositions = new Dictionary<Guid, VecN>();
            foreach (NodeRepresentation representation in fixture.Core.GetNodePresentations().Values)
            {
                Vector3 position = representation.GetPosition();
                expectedPositions[representation.GetNodeID()] = new VecN(position.X, position.Y, position.Z);
            }
            for (int node = 0; node < import.Topology.NodeCount; node++)
            {
                VecN actual = import.Topology.GetLayoutPosition(node);
                VecN expected = expectedPositions[import.NodeIds[node]];
                Assert(actual[0] == expected[0] && actual[1] == expected[1] && actual[2] == expected[2],
                    "Imported layout coordinates match core node presentation positions.");
                Assert(double.IsFinite(actual[0]) && double.IsFinite(actual[1]) && double.IsFinite(actual[2]),
                    "Imported layout coordinates are finite.");
            }
            GraphLatticeSnapshot snapshot = new GraphLatticeSystem(import.Topology, 2, new LinearWaveLaw(1.0),
                new StaticCostLaw(1.0)).CreateSnapshot(7);
            Assert(snapshot.LayoutDimension == 3, "Snapshots of imported topology retain 3D layout dimension.");
            for (int node = 0; node < import.Topology.NodeCount; node++)
            {
                VecN position = import.Topology.GetLayoutPosition(node);
                for (int d = 0; d < 3; d++)
                    Assert(snapshot.LayoutPositions[node * 3 + d] == position[d], "Snapshot retains imported layout coordinates.");
            }
        }

        private static void TestImportFiltering()
        {
            using Fixture fixture = new Fixture();
            GraphLatticeSubgraphImport alice = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, AuthorFilter = "  ALICE  ",
            });
            Assert(alice.Topology.EdgeCount == 4, $"Alice-only filter should keep four edges, got {alice.Topology.EdgeCount}.");
            GraphLatticeImportedEdge? forward = FindEdge(alice, fixture.NodeIds[0], fixture.NodeIds[1]);
            Assert(forward is not null && forward.BaseWeight == 0.6 && forward.DirectedLinkCount == 1,
                "Author filter excludes bob's reverse assertion.");

            GraphLatticeSubgraphImport heavy = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, AuthorFilter = "alice", MinimumWeight = 0.55,
            });
            Assert(heavy.Topology.EdgeCount == 2, $"Weight filter should keep two edges, got {heavy.Topology.EdgeCount}.");
            Assert(FindEdge(heavy, fixture.NodeIds[1], fixture.NodeIds[2]) is not null &&
                   FindEdge(heavy, fixture.NodeIds[0], fixture.NodeIds[1]) is not null,
                "Heavy filter keeps links at or above 0.55.");

            GraphLatticeSubgraphImport noRelations = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, RelationTypes = new[] { NodeRelationType.Synonym },
            });
            Assert(noRelations.Topology.NodeCount == 4 && noRelations.Topology.EdgeCount == 0,
                "Relation filter can produce an edgeless node set.");

            GraphLatticeSubgraphImport seedOnly = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = new[] { fixture.NodeIds[2] }, MaxHops = 0,
            });
            Assert(seedOnly.Topology.NodeCount == 1 && seedOnly.GetNodeId(0) == fixture.NodeIds[2] && seedOnly.Topology.EdgeCount == 0,
                "Zero-hop seed import selects only the seed node.");

            GraphLatticeSubgraphImport oneHop = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = new[] { fixture.NodeIds[2] }, MaxHops = 1,
            });
            Assert(oneHop.Topology.NodeCount == 4, "One-hop expansion from n2 reaches all four fixture nodes.");
            GraphLatticeSubgraphImport capped = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = new[] { fixture.NodeIds[2] }, MaxHops = 1, MaxNodes = 2,
            });
            Assert(capped.Topology.NodeCount == 2 && capped.TryGetNodeIndex(fixture.NodeIds[2], out _),
                "MaxNodes caps BFS expansion while retaining the seed.");

            GraphLatticeSubgraphImport topEdge = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, MaxEdges = 1,
            });
            Assert(topEdge.Topology.EdgeCount == 1 && topEdge.ImportedEdges.Count == 1, "MaxEdges caps collapsed edges.");
            Assert(topEdge.ImportedEdges[0].BaseWeight == 1.0, "Edge cap keeps the highest aggregated-weight edge.");

            GraphLatticeSubgraphImport computed = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, LayoutMode = GraphLatticeImportLayoutMode.ComputedBfsLayout,
            });
            Assert(computed.LayoutSource == GraphLatticeImportLayoutSource.ComputedBfsLayout && computed.Topology.LayoutDimension == 2,
                "Computed layout mode uses 2D BFS coordinates.");
        }

        private static void TestFallbackLayout()
        {
            using Fixture fixture = new Fixture();
            GraphLatticeSubgraphImport first = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, LayoutMode = GraphLatticeImportLayoutMode.ComputedBfsLayout,
            });
            GraphLatticeSubgraphImport second = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, LayoutMode = GraphLatticeImportLayoutMode.ComputedBfsLayout,
            });
            Assert(first.Topology.LayoutDimension == 2 && first.Topology.HasLayoutPositions, "Fallback layout is 2D.");
            var positions = new List<(double X, double Y)>();
            for (int node = 0; node < first.Topology.NodeCount; node++)
            {
                VecN a = first.Topology.GetLayoutPosition(node);
                VecN b = second.Topology.GetLayoutPosition(node);
                Assert(a[0] == b[0] && a[1] == b[1], "Fallback layout is deterministic.");
                Assert(double.IsFinite(a[0]) && double.IsFinite(a[1]), "Fallback layout coordinates are finite.");
                Assert(Math.Abs(a[0]) <= 1.0 + 1e-12 && Math.Abs(a[1]) <= 1.0 + 1e-12, "Fallback layout is normalized.");
                positions.Add((a[0], a[1]));
            }
            Assert(positions.Distinct().Count() > 1, "Fallback layout spreads nodes apart.");
            GraphLatticeSubgraphImport forcedExisting = GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = fixture.NodeIds, LayoutMode = GraphLatticeImportLayoutMode.ExistingCoreLayout,
            });
            Assert(forcedExisting.LayoutSource == GraphLatticeImportLayoutSource.ExistingCoreLayout,
                "Existing layout mode succeeds when core positions exist.");
        }

        private static void TestImportValidation()
        {
            using Fixture fixture = new Fixture();
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions { MaxNodes = 0 }),
                "MaxNodes must be positive.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions { MaxEdges = -1 }),
                "MaxEdges cannot be negative.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions { MaxHops = -1 }),
                "MaxHops cannot be negative.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions { MinimumWeight = double.NaN }),
                "MinimumWeight must be finite.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions { MinimumWeight = 2.0 }),
                "MinimumWeight must be at most 1.");
            AssertThrows<ArgumentOutOfRangeException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                LayoutMode = (GraphLatticeImportLayoutMode)99,
            }), "Undefined layout mode rejected.");
            AssertThrows<InvalidOperationException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                SeedNodeIds = new[] { Guid.NewGuid() },
            }), "Unknown seed IDs rejected.");
            AssertThrows<InvalidOperationException>(() => GraphLatticeGraphImport.Import(fixture.Core, new GraphLatticeImportOptions
            {
                TargetKinds = new[] { NodeTargetKind.Word },
            }), "Node target-kind filter with no matches rejected.");
            AssertThrows<ArgumentNullException>(() => GraphLatticeGraphImport.Import(null!),
                "Null core rejected.");
        }
    }
}
