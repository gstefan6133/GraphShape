using System;
using System.Collections.Generic;
using System.Linq;
using QuikGraph;
using GraphShape.Algorithms.EdgeRouting;
using JetBrains.Annotations;

namespace GraphShape.Algorithms.Layout
{
    /// <summary>
    /// Sugiyama layout algorithm.
    /// </summary>
    /// <typeparam name="TVertex">Vertex type.</typeparam>
    /// <typeparam name="TEdge">Edge type.</typeparam>
    /// <typeparam name="TGraph">Graph type.</typeparam>
    public partial class SugiyamaLayoutAlgorithm<TVertex, TEdge, TGraph>
        : DefaultParameterizedLayoutAlgorithmBase<TVertex, TEdge, TGraph, SugiyamaLayoutParameters>
        , IEdgeRoutingAlgorithm<TVertex, TEdge, TGraph>
        where TVertex : class
        where TEdge : IEdge<TVertex>
        where TGraph : IVertexAndEdgeListGraph<TVertex, TEdge>
    {
        /// <summary>
        /// The copy of the <see cref="LayoutAlgorithmBase{TVertex,TEdge,TGraph}.VisitedGraph"/> which should be laid out.
        /// </summary>
        private IMutableBidirectionalGraph<SugiVertex, SugiEdge> _graph;

        [NotNull]
        private readonly IDictionary<TEdge, IList<SugiVertex>> _dummyVerticesOfEdges =
            new Dictionary<TEdge, IList<SugiVertex>>();

        [CanBeNull]
        private readonly IDictionary<TVertex, Size> _verticesSizes;

        [NotNull]
        private readonly IDictionary<TVertex, SugiVertex> _verticesMap =
            new Dictionary<TVertex, SugiVertex>();

        /// <summary>
        /// Isolated vertices in the visited graph, which will be handled only in
        /// the last step of the layout.
        /// </summary>
        [ItemNotNull]
        private SugiVertex[] _isolatedVertices;

        /// <summary>
        /// It stores the vertices or segments which inside the layers.
        /// </summary>
        [NotNull, ItemNotNull]
        private readonly IList<IList<SugiVertex>> _layers = new List<IList<SugiVertex>>();

        /// <summary>
        /// Fixed default seed used for the crossing-minimization tie-breaking so that the layout
        /// is reproducible across runs. Callers may still override <see cref="ParameterizedLayoutAlgorithmBase{TVertex,TEdge,TGraph,TParameters}.Rand"/>
        /// explicitly (e.g. in tests) to inject their own random source.
        /// </summary>
        private const int DefaultRandomSeed = 12345;

        /// <summary>
        /// Deterministic seeds used by the multi-start crossing minimization. The crossing-
        /// minimization heuristic is seed-sensitive and can get stuck in a poor local optimum
        /// for denser graphs; running it with a few fixed seeds and keeping the arrangement with
        /// the fewest crossings yields a much better AND fully reproducible result.
        /// </summary>
        [NotNull]
        private static readonly int[] MultiStartSeeds = { 0, 1, 2, 3, 4, 5, 6, 7 };

        /// <summary>
        /// True for the temporary child instances spawned by the multi-start driver (prevents
        /// infinite recursion: a child performs a single plain layout run).
        /// </summary>
        private bool _isMultiStartChild;

        /// <summary>
        /// Internal crossing count of the final arrangement (set by crossing minimization),
        /// used to compare multi-start candidates.
        /// </summary>
        private int _lastCrossingCount = int.MaxValue;

        /// <summary>
        /// Initializes a new instance of the <see cref="SugiyamaLayoutAlgorithm{TVertex,TEdge,TGraph}"/> class.
        /// </summary>
        /// <param name="visitedGraph">Graph to layout.</param>
        /// <param name="parameters">Optional algorithm parameters.</param>
        /// <exception cref="T:System.ArgumentNullException"><paramref name="visitedGraph"/> is <see langword="null"/>.</exception>
        public SugiyamaLayoutAlgorithm(
            [NotNull] TGraph visitedGraph,
            [CanBeNull] SugiyamaLayoutParameters parameters = null)
            : this(visitedGraph, null, null, parameters)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="SugiyamaLayoutAlgorithm{TVertex,TEdge,TGraph}"/> class.
        /// </summary>
        /// <param name="visitedGraph">Graph to layout.</param>
        /// <param name="verticesSizes">Vertices sizes.</param>
        /// <param name="parameters">Optional algorithm parameters.</param>
        /// <exception cref="T:System.ArgumentNullException"><paramref name="visitedGraph"/> is <see langword="null"/>.</exception>
        public SugiyamaLayoutAlgorithm(
            [NotNull] TGraph visitedGraph,
            [CanBeNull] IDictionary<TVertex, Size> verticesSizes,
            [CanBeNull] SugiyamaLayoutParameters parameters = null)
            : this(visitedGraph, null, verticesSizes, parameters)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="SugiyamaLayoutAlgorithm{TVertex,TEdge,TGraph}"/> class.
        /// </summary>
        /// <param name="visitedGraph">Graph to layout.</param>
        /// <param name="verticesPositions">Vertices positions.</param>
        /// <param name="verticesSizes">Vertices sizes.</param>
        /// <param name="parameters">Optional algorithm parameters.</param>
        /// <exception cref="T:System.ArgumentNullException"><paramref name="visitedGraph"/> is <see langword="null"/>.</exception>
        public SugiyamaLayoutAlgorithm(
            [NotNull] TGraph visitedGraph,
            [CanBeNull] IDictionary<TVertex, Point> verticesPositions,
            [CanBeNull] IDictionary<TVertex, Size> verticesSizes,
            [CanBeNull] SugiyamaLayoutParameters parameters = null)
            : base(visitedGraph, verticesPositions, parameters)
        {
            _verticesSizes = verticesSizes;

            // Default to a fixed seed so the layout is deterministic across runs.
            // Callers may override Rand afterwards to inject their own random source.
            Rand = new Random(DefaultRandomSeed);
        }

        /// <summary>
        /// Initializes the <see cref="_graph"/> field which stores the graph that we operate on.
        /// </summary>
        private void CopyToWorkingGraph()
        {
            // Make a copy of the original graph
            _graph = new BidirectionalGraph<SugiVertex, SugiEdge>();

            // Copy the vertices
            foreach (TVertex vertex in VisitedGraph.Vertices)
            {
                var size = default(Size);
                _verticesSizes?.TryGetValue(vertex, out size);

                var vertexWrapper = new SugiVertex(vertex, size);
                _graph.AddVertex(vertexWrapper);
                _verticesMap[vertex] = vertexWrapper;
            }

            // Copy the edges
            foreach (TEdge edge in VisitedGraph.Edges)
            {
                var edgeWrapper = new SugiEdge(edge, _verticesMap[edge.Source], _verticesMap[edge.Target]);
                _graph.AddEdge(edgeWrapper);
            }
        }

        #region AlgorithmBase

        /// <inheritdoc />
        protected override void InternalCompute()
        {
            switch (VisitedGraph.VertexCount)
            {
                case 0:
                    return;
                case 1:
                    VerticesPositions[VisitedGraph.Vertices.First()] = default(Point);
                    return;
                default:
                    RunSugiyama();
                    return;
            }

            #region Local function

            void RunSugiyama()
            {
                // The crossing-minimization heuristic is seed-sensitive. For a deterministic AND
                // high-quality result, run the layout with several fixed seeds and keep the one
                // with the fewest crossings. Child instances run a single plain layout.
                if (!_isMultiStartChild && VisitedGraph.EdgeCount > 0)
                {
                    RunMultiStartSugiyama();
                    return;
                }

                RunSingleSugiyama();
            }

            void RunSingleSugiyama()
            {
                CopyToWorkingGraph();

                // First step
                PrepareGraph();

                // Graph is only made of isolated vertices
                if (_graph.IsEdgesEmpty)
                {
                    CalculateOnlyIsolatedVerticesPositions();
                }
                else
                {
                    BuildSparseNormalizedGraph();
                    DoCrossingMinimizations();
                    CalculatePositions();
                }
            }

            void RunMultiStartSugiyama()
            {
                SugiyamaLayoutAlgorithm<TVertex, TEdge, TGraph> best = null;
                int bestCrossings = int.MaxValue;

                foreach (int seed in MultiStartSeeds)
                {
                    var candidate = new SugiyamaLayoutAlgorithm<TVertex, TEdge, TGraph>(
                        VisitedGraph,
                        _verticesSizes,
                        Parameters)
                    {
                        _isMultiStartChild = true
                    };
                    candidate.Rand = new Random(seed);
                    candidate.Compute();

                    if (candidate._lastCrossingCount < bestCrossings)
                    {
                        bestCrossings = candidate._lastCrossingCount;
                        best = candidate;
                        if (bestCrossings == 0)
                            break;
                    }
                }

                if (best is null)
                    return;

                // Adopt the best candidate's result.
                VerticesPositions.Clear();
                foreach (KeyValuePair<TVertex, Point> pair in best.VerticesPositions)
                    VerticesPositions[pair.Key] = pair.Value;

                EdgeRoutes.Clear();
                foreach (KeyValuePair<TEdge, Point[]> pair in best.EdgeRoutes)
                    EdgeRoutes[pair.Key] = pair.Value;
            }

            #endregion
        }

        #endregion

        #region IEdgeRoutingAlgorithm<TVertex,TEdge,TGraph>

        /// <inheritdoc />
        public IDictionary<TEdge, Point[]> EdgeRoutes { get; } = new Dictionary<TEdge, Point[]>();

        #endregion
    }
}