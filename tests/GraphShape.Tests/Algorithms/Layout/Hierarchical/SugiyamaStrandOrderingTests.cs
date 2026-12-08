using System;
using System.Collections.Generic;
using System.Linq;
using GraphShape.Algorithms.Layout;
using JetBrains.Annotations;
using NUnit.Framework;
using QuikGraph;

namespace GraphShape.Tests.Algorithms.Layout
{
    /// <summary>
    /// Regression tests for stable, crossing-free strand ordering in the Sugiyama layout
    /// (parcel-history graphs reported from the field).
    ///
    /// Requirements (as specified by the user):
    ///  * Each strand must stay straight (its nodes keep a single row across all layers).
    ///  * Strands may be reordered freely, but ONLY to reduce crossings (crossing-avoidance
    ///    has priority over the ordering vertex's preferred order).
    ///  * The result must be deterministic (no run-to-run variation).
    /// </summary>
    [TestFixture]
    internal class SugiyamaStrandOrderingTests : LayoutAlgorithmTestBase
    {
        private static BidirectionalGraph<string, Edge<string>> NewGraph() =>
            new BidirectionalGraph<string, Edge<string>>();

        /// <summary>
        /// Exact graph dumped from order "wrongOrdered" (29 vertices incl. ordering vertex 28,
        /// with parallel edges). Vertex 28 is the invisible ordering vertex (IsLayoutOnly=True);
        /// its out-edge order is [24, 20, 11, 3, 5, 7, 0].
        /// </summary>
        private static BidirectionalGraph<string, Edge<string>> BuildWrongOrderedCase()
        {
            var graph = NewGraph();

            void E(string s, string t) => graph.AddVerticesAndEdge(new Edge<string>(s, t));

            E("0", "1");
            E("1", "2");
            E("3", "4");
            E("4", "9");
            E("4", "10");
            E("5", "6");
            E("6", "9");
            E("6", "10");
            E("7", "8");
            E("8", "9");
            E("8", "10");
            E("9", "14");
            E("9", "14");
            E("9", "14");
            E("10", "17");
            E("10", "17");
            E("10", "17");
            E("11", "12");
            E("12", "13");
            E("14", "15");
            E("14", "16");
            E("14", "15");
            E("14", "16");
            E("14", "15");
            E("14", "16");
            E("15", "25");
            E("15", "25");
            E("15", "25");
            E("17", "18");
            E("17", "19");
            E("17", "18");
            E("17", "19");
            E("17", "18");
            E("17", "19");
            E("19", "21");
            E("19", "21");
            E("19", "21");
            E("20", "22");
            E("21", "23");
            E("21", "23");
            E("21", "23");
            E("22", "23");
            E("24", "26");
            E("25", "27");
            E("25", "27");
            E("25", "27");
            E("26", "27");

            // Ordering vertex 28 -> strand roots (insertion order 24, 20, 11, 3, 5, 7, 0).
            E("28", "24");
            E("28", "20");
            E("28", "11");
            E("28", "3");
            E("28", "5");
            E("28", "7");
            E("28", "0");

            return graph;
        }

        /// <summary>
        /// Exact graph dumped from order 26A089627 / 25A104565 (reported broken + non-deterministic).
        ///
        /// Vertex 8 is the invisible ordering vertex (IsLayoutOnly=True); its out-edge order is
        /// [2, 5, 0]. Node 4 is a convergence of the strands rooted at 2 and 0, while strand 5 sits
        /// between them in the ordering order — so the preferred order forces a crossing. The only
        /// crossing-free layout reorders to [2, 0, 5] (or [5, 2, 0]).
        /// </summary>
        private static BidirectionalGraph<string, Edge<string>> BuildRealConvergenceCase()
        {
            var graph = NewGraph();

            // Strand edges first (exactly as the application inserts them).
            graph.AddVerticesAndEdge(new Edge<string>("0", "1"));
            graph.AddVerticesAndEdge(new Edge<string>("1", "4"));
            graph.AddVerticesAndEdge(new Edge<string>("2", "3"));
            graph.AddVerticesAndEdge(new Edge<string>("3", "4"));
            graph.AddVerticesAndEdge(new Edge<string>("5", "6"));
            graph.AddVerticesAndEdge(new Edge<string>("6", "7"));

            // Ordering vertex 8 -> strand roots, appended afterwards (insertion order 2, 5, 0).
            graph.AddVerticesAndEdge(new Edge<string>("8", "2"));
            graph.AddVerticesAndEdge(new Edge<string>("8", "5"));
            graph.AddVerticesAndEdge(new Edge<string>("8", "0"));

            return graph;
        }

        [Pure]
        [NotNull]
        private IReadOnlyList<string> SweepForCrossings(
            [NotNull] Func<BidirectionalGraph<string, Edge<string>>> buildGraph,
            int maxCrossCount = 0)
        {
            var failures = new List<string>();

            foreach (LayoutDirection direction in Enum.GetValues(typeof(LayoutDirection)))
            foreach (int mode in new[] { -1, 0, 1, 2, 3 })
            foreach (bool optimizeWidth in new[] { false, true })
            foreach (bool minimizeEdgeLength in new[] { false, true })
            {
                for (int seed = 0; seed < 30; ++seed)
                {
                    BidirectionalGraph<string, Edge<string>> graph = buildGraph();
                    IDictionary<string, Size> verticesSizes = GetVerticesSizes(graph.Vertices);

                    var parameters = new SugiyamaLayoutParameters
                    {
                        Direction = direction,
                        PositionMode = mode,
                        OptimizeWidth = optimizeWidth,
                        MinimizeEdgeLength = minimizeEdgeLength,
                        EdgeRouting = SugiyamaEdgeRouting.Traditional
                    };

                    var algorithm = new SugiyamaLayoutAlgorithm<string, Edge<string>, IBidirectionalGraph<string, Edge<string>>>(
                        graph,
                        verticesSizes,
                        parameters)
                    {
                        Rand = new Random(seed)
                    };

                    LayoutResults results = ExecuteLayoutAlgorithm(algorithm, verticesSizes);
                    if (results.CrossCount > maxCrossCount)
                    {
                        failures.Add(
                            $"dir={direction}, mode={mode}, optW={optimizeWidth}, minEL={minimizeEdgeLength}, seed={seed} => {results.CrossCount} crossings");
                    }
                }
            }

            return failures;
        }

        [Test]
        public void RealCase_ConvergenceAcrossNonAdjacentStrands_IsCrossingFree()
        {
            IReadOnlyList<string> failures = SweepForCrossings(BuildRealConvergenceCase);
            Assert.IsEmpty(
                failures,
                $"Expected 0 crossings for every configuration/seed; {failures.Count} failed. First cases:\n"
                + string.Join("\n", failures.Take(25)));
        }

        /// <summary>
        /// Mirrors the Resy app's exact RpGraphLayout configuration (TopToBottom, LayerGap=30,
        /// SliceGap=30, default Traditional routing) with realistic parcel-box sizes. Must produce
        /// a clean, deterministic layout: &lt;= 3 crossings and no node overlaps.
        /// </summary>
        [Test]
        public void WrongOrdered_AppConfig_IsCleanAndDeterministic()
        {
            IDictionary<string, Size> MakeSizes(BidirectionalGraph<string, Edge<string>> g)
                => g.Vertices.ToDictionary(v => v, v => new Size(150, 55));

            SugiyamaLayoutParameters MakeParams() => new SugiyamaLayoutParameters
            {
                Direction = LayoutDirection.TopToBottom,
                LayerGap = 30,
                SliceGap = 30
            };

            var crossCounts = new HashSet<int>();
            foreach (int seed in new[] { 1, 2, 7, 12345 })
            {
                BidirectionalGraph<string, Edge<string>> graph = BuildWrongOrderedCase();
                IDictionary<string, Size> sizes = MakeSizes(graph);

                var algorithm = new SugiyamaLayoutAlgorithm<string, Edge<string>, IBidirectionalGraph<string, Edge<string>>>(
                    graph, sizes, MakeParams())
                {
                    Rand = new Random(seed)
                };

                LayoutResults results = ExecuteLayoutAlgorithm(algorithm, sizes);
                crossCounts.Add(results.CrossCount);
                Assert.AreEqual(0, results.OverlapCount, $"Node overlap at seed {seed}.");
            }

            Assert.LessOrEqual(crossCounts.Max(), 3, $"Crossings: {string.Join(",", crossCounts)}");
            Assert.AreEqual(1, crossCounts.Count, "Crossing count is not deterministic across seeds.");
        }

        /// <summary>
        /// Large dense case (parallel edges, several convergences) that previously rendered with
        /// a poor, run-dependent arrangement (observed 3..9 crossings, 8 distinct layouts). The
        /// empirical minimum over 300 seeds is 3 crossings; multi-start must reach it deterministically.
        /// </summary>
        [Test]
        public void WrongOrdered_ReachesMinimumCrossings_Deterministically()
        {
            const int expectedMaxCrossings = 3;

            var crossCounts = new HashSet<int>();
            var signatures = new HashSet<string>();

            foreach (int seed in new[] { 0, 1, 7, 42, 12345, 99999 })
            {
                BidirectionalGraph<string, Edge<string>> graph = BuildWrongOrderedCase();
                IDictionary<string, Size> verticesSizes = GetVerticesSizes(graph.Vertices);

                var parameters = new SugiyamaLayoutParameters
                {
                    Direction = LayoutDirection.LeftToRight,
                    EdgeRouting = SugiyamaEdgeRouting.Traditional
                };

                var algorithm = new SugiyamaLayoutAlgorithm<string, Edge<string>, IBidirectionalGraph<string, Edge<string>>>(
                    graph, verticesSizes, parameters)
                {
                    Rand = new Random(seed)
                };

                LayoutResults results = ExecuteLayoutAlgorithm(algorithm, verticesSizes);
                crossCounts.Add(results.CrossCount);

                signatures.Add(string.Join("|", algorithm.VerticesPositions
                    .OrderBy(kv => Math.Round(kv.Value.Y, 1))
                    .ThenBy(kv => Math.Round(kv.Value.X, 1))
                    .Select(kv => kv.Key)));
            }

            Assert.LessOrEqual(crossCounts.Max(), expectedMaxCrossings,
                $"Crossing count regressed: {string.Join(",", crossCounts.OrderBy(x => x))}");
            Assert.AreEqual(1, signatures.Count,
                $"Layout is non-deterministic: {signatures.Count} distinct arrangements across seeds.");
        }

        [Test]
        public void RealCase_IsDeterministic_AcrossSeeds()
        {
            var signatures = new HashSet<string>();
            for (int seed = 0; seed < 25; ++seed)
            {
                BidirectionalGraph<string, Edge<string>> graph = BuildRealConvergenceCase();
                IDictionary<string, Size> verticesSizes = GetVerticesSizes(graph.Vertices);

                var parameters = new SugiyamaLayoutParameters
                {
                    Direction = LayoutDirection.LeftToRight,
                    EdgeRouting = SugiyamaEdgeRouting.Traditional
                };

                var algorithm = new SugiyamaLayoutAlgorithm<string, Edge<string>, IBidirectionalGraph<string, Edge<string>>>(
                    graph,
                    verticesSizes,
                    parameters)
                {
                    Rand = new Random(seed)
                };

                ExecuteLayoutAlgorithm(algorithm, verticesSizes);

                string signature = string.Join("|", algorithm.VerticesPositions
                    .OrderBy(kv => Math.Round(kv.Value.Y, 1))
                    .ThenBy(kv => Math.Round(kv.Value.X, 1))
                    .Select(kv => kv.Key));
                signatures.Add(signature);
            }

            Assert.AreEqual(
                1,
                signatures.Count,
                $"Layout is non-deterministic: {signatures.Count} distinct arrangements across seeds:\n"
                + string.Join("\n", signatures));
        }
    }
}
