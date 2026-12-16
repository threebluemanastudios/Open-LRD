using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OPEN_LRD.PhysicsSim;

namespace OPEN_LRD.Desktop.Views.Controls
{
    /// <summary>
    /// Strict-MVVM view-layer 3D sprite viewport for graph-lattice snapshots. Renders saturation-thresholded
    /// nodes with saturation-driven size/opacity and dominant-component color, top-flux edge filaments, a fixed
    /// or routing-cost spring projection, mouse orbit/zoom, and click-to-probe node picking.
    /// </summary>
    public sealed class GraphLatticeViewportControl : FrameworkElement
    {
        private const int MaxRenderedEdges = 2000;
        private static readonly Brush BackgroundBrush = FrozenBrush(Color.FromRgb(9, 9, 11));
        private static readonly Color[] ComponentPalette =
        {
            Color.FromRgb(56, 189, 248),
            Color.FromRgb(245, 158, 11),
            Color.FromRgb(167, 139, 250),
            Color.FromRgb(52, 211, 153),
            Color.FromRgb(251, 113, 133),
            Color.FromRgb(34, 211, 238),
            Color.FromRgb(251, 146, 60),
            Color.FromRgb(163, 230, 53),
        };

        /// <summary>Identifies the snapshot dependency property.</summary>
        public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(
            nameof(Snapshot), typeof(GraphLatticeSnapshot), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the embedding dependency property.</summary>
        public static readonly DependencyProperty EmbeddingProperty = DependencyProperty.Register(
            nameof(Embedding), typeof(GraphLatticeCostEmbedding), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the minimum-saturation threshold dependency property.</summary>
        public static readonly DependencyProperty MinSaturationProperty = DependencyProperty.Register(
            nameof(MinSaturation), typeof(double), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(0.05, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the top-flux edge fraction dependency property.</summary>
        public static readonly DependencyProperty TopFluxFractionProperty = DependencyProperty.Register(
            nameof(TopFluxFraction), typeof(double), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(0.05, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the selected node index dependency property.</summary>
        public static readonly DependencyProperty SelectedNodeIndexProperty = DependencyProperty.Register(
            nameof(SelectedNodeIndex), typeof(int), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the select-node command dependency property.</summary>
        public static readonly DependencyProperty SelectNodeCommandProperty = DependencyProperty.Register(
            nameof(SelectNodeCommand), typeof(ICommand), typeof(GraphLatticeViewportControl),
            new PropertyMetadata(null));

        /// <summary>Identifies the bounded active-node budget dependency property.</summary>
        public static readonly DependencyProperty MaxVisibleNodesProperty = DependencyProperty.Register(
            nameof(MaxVisibleNodes), typeof(int), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(4000, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the enabled component bitmask dependency property.</summary>
        public static readonly DependencyProperty ComponentMaskProperty = DependencyProperty.Register(
            nameof(ComponentMask), typeof(ulong), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(ulong.MaxValue, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Identifies the 2D XY slice-view dependency property.</summary>
        public static readonly DependencyProperty IsSliceView2DProperty = DependencyProperty.Register(
            nameof(IsSliceView2D), typeof(bool), typeof(GraphLatticeViewportControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

        private double yaw = 0.65;
        private double pitch = 0.35;
        private double zoom = 1.0;
        private Point lastMousePosition;
        private bool dragging;
        private bool dragMoved;

        private double[] projectionX = Array.Empty<double>();
        private double[] projectionY = Array.Empty<double>();
        private double[] projectionDepth = Array.Empty<double>();
        private double[] projectionPerspective = Array.Empty<double>();
        private double[] screenX = Array.Empty<double>();
        private double[] screenY = Array.Empty<double>();
        private double[] screenRadius = Array.Empty<double>();
        private bool[] screenVisible = Array.Empty<bool>();
        private int lastProjectedNodeCount = -1;
        private readonly List<int> visibleNodesBuffer = new List<int>();
        private int lastRenderedNodeCount;
        private int lastRenderedEdgeCount;

        /// <summary>Creates the graph-lattice viewport control.</summary>
        public GraphLatticeViewportControl()
        {
            ClipToBounds = true;
            Focusable = true;
            SnapsToDevicePixels = true;
        }

        /// <summary>Snapshot to render.</summary>
        public GraphLatticeSnapshot? Snapshot
        {
            get => (GraphLatticeSnapshot?)GetValue(SnapshotProperty);
            set => SetValue(SnapshotProperty, value);
        }

        /// <summary>3D projection embedding used to place nodes.</summary>
        public GraphLatticeCostEmbedding? Embedding
        {
            get => (GraphLatticeCostEmbedding?)GetValue(EmbeddingProperty);
            set => SetValue(EmbeddingProperty, value);
        }

        /// <summary>Minimum absolute saturation S_min below which nodes are culled.</summary>
        public double MinSaturation
        {
            get => (double)GetValue(MinSaturationProperty);
            set => SetValue(MinSaturationProperty, value);
        }

        /// <summary>Fraction of highest-flux edges rendered as filaments.</summary>
        public double TopFluxFraction
        {
            get => (double)GetValue(TopFluxFractionProperty);
            set => SetValue(TopFluxFractionProperty, value);
        }

        /// <summary>Selected node index highlighted in the viewport.</summary>
        public int SelectedNodeIndex
        {
            get => (int)GetValue(SelectedNodeIndexProperty);
            set => SetValue(SelectedNodeIndexProperty, value);
        }

        /// <summary>Command executed with the picked node index (or -1 when clicking empty space).</summary>
        public ICommand? SelectNodeCommand
        {
            get => (ICommand?)GetValue(SelectNodeCommandProperty);
            set => SetValue(SelectNodeCommandProperty, value);
        }

        /// <summary>Maximum number of visible nodes drawn per frame (highest saturation kept first).</summary>
        public int MaxVisibleNodes
        {
            get => (int)GetValue(MaxVisibleNodesProperty);
            set => SetValue(MaxVisibleNodesProperty, value);
        }

        /// <summary>Enabled component bitmask for dimensional solo/mute filtering (bit 0 = component 0).</summary>
        public ulong ComponentMask
        {
            get => (ulong)GetValue(ComponentMaskProperty);
            set => SetValue(ComponentMaskProperty, value);
        }

        /// <summary>True to render an orthographic 2D slice over the embedding XY plane without 3D occlusion.</summary>
        public bool IsSliceView2D
        {
            get => (bool)GetValue(IsSliceView2DProperty);
            set => SetValue(IsSliceView2DProperty, value);
        }

        /// <summary>Visible node count from the most recent render (for diagnostics/tests).</summary>
        internal int LastRenderedNodeCount => lastRenderedNodeCount;

        /// <summary>Rendered top-flux edge count from the most recent render (for diagnostics/tests).</summary>
        internal int LastRenderedEdgeCount => lastRenderedEdgeCount;

        /// <summary>Resets the orbit camera to the default isometric view.</summary>
        internal void ResetCamera()
        {
            yaw = 0.65;
            pitch = 0.35;
            zoom = 1.0;
            InvalidateVisual();
        }

        /// <summary>Picks the nearest visible node at a point (for tests).</summary>
        internal int PickNodeForTest(Point point) => PickNode(point);

        /// <summary>Invokes render directly into a drawing context (for tests).</summary>
        internal void RenderForTest(DrawingContext drawingContext) => OnRender(drawingContext);

        /// <summary>Returns a projected node screen point when rendered visible (for tests).</summary>
        internal Point? GetProjectedNodePointForTest(int node)
        {
            if (node < 0 || lastProjectedNodeCount <= node || !screenVisible[node]) return null;
            return new Point(screenX[node], screenY[node]);
        }

        /// <inheritdoc/>
        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            drawingContext.DrawRectangle(BackgroundBrush, null, new Rect(0, 0, ActualWidth, ActualHeight));
            GraphLatticeSnapshot? snapshot = Snapshot;
            GraphLatticeCostEmbedding? embedding = Embedding;
            lastRenderedNodeCount = 0;
            lastRenderedEdgeCount = 0;
            if (snapshot is null || embedding is null || snapshot.NodeCount != embedding.NodeCount ||
                snapshot.EdgeCount != embedding.EdgeCount || ActualWidth < 2.0 || ActualHeight < 2.0)
            {
                lastProjectedNodeCount = -1;
                return;
            }

            int nodeCount = snapshot.NodeCount;
            EnsureBuffers(nodeCount);
            double[] positions = embedding.CopyPositions();
            double centerX = ActualWidth * 0.5;
            double centerY = ActualHeight * 0.5;
            ulong componentMask = ComponentMask;
            if (IsSliceView2D)
            {
                double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
                double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
                for (int node = 0; node < nodeCount; node++)
                {
                    double x = positions[node * 3], y = positions[node * 3 + 1];
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
                double spanX = Math.Max(1e-6, maxX - minX);
                double spanY = Math.Max(1e-6, maxY - minY);
                double sliceScale = Math.Min((ActualWidth - 36.0) / spanX, (ActualHeight - 36.0) / spanY) * zoom;
                if (!double.IsFinite(sliceScale) || sliceScale <= 0.0) sliceScale = 1.0;
                double midX = 0.5 * (minX + maxX);
                double midY = 0.5 * (minY + maxY);
                for (int node = 0; node < nodeCount; node++)
                {
                    projectionX[node] = centerX + (positions[node * 3] - midX) * sliceScale;
                    projectionY[node] = centerY - (positions[node * 3 + 1] - midY) * sliceScale;
                    projectionDepth[node] = 0.0;
                    projectionPerspective[node] = 1.0;
                    screenVisible[node] = false;
                }
            }
            else
            {
                double scale = Math.Min(ActualWidth, ActualHeight) * 0.33 * zoom;
                double cosYaw = Math.Cos(yaw), sinYaw = Math.Sin(yaw);
                double cosPitch = Math.Cos(pitch), sinPitch = Math.Sin(pitch);
                for (int node = 0; node < nodeCount; node++)
                {
                    double x = positions[node * 3], y = positions[node * 3 + 1], z = positions[node * 3 + 2];
                    double x1 = x * cosYaw + z * sinYaw;
                    double z1 = -x * sinYaw + z * cosYaw;
                    double y1 = y * cosPitch - z1 * sinPitch;
                    double z2 = y * sinPitch + z1 * cosPitch;
                    double perspective = 3.2 / Math.Max(0.5, 3.2 + z2);
                    projectionX[node] = centerX + x1 * scale * perspective;
                    projectionY[node] = centerY - y1 * scale * perspective;
                    projectionDepth[node] = z2;
                    projectionPerspective[node] = perspective;
                    screenVisible[node] = false;
                }
            }
            lastProjectedNodeCount = nodeCount;

            int[] topFluxEdges = GraphLatticeVisualization.TopFluxEdgeIndices(snapshot, TopFluxFraction, componentMask);
            if (topFluxEdges.Length > 0)
            {
                double maxFlux = 0.0;
                for (int i = 0; i < topFluxEdges.Length; i++)
                    maxFlux = Math.Max(maxFlux,
                        GraphLatticeVisualization.EdgeFluxMagnitude(snapshot, topFluxEdges[i], componentMask));
                if (maxFlux <= 0.0) maxFlux = 1.0;
                int edgeLimit = Math.Min(topFluxEdges.Length, MaxRenderedEdges);
                for (int i = 0; i < edgeLimit; i++)
                {
                    int edge = topFluxEdges[i];
                    double ratio = Math.Clamp(
                        GraphLatticeVisualization.EdgeFluxMagnitude(snapshot, edge, componentMask) / maxFlux, 0.0, 1.0);
                    int a = snapshot.EdgeA[edge];
                    int b = snapshot.EdgeB[edge];
                    byte alpha = (byte)(20 + 120 * ratio);
                    Color color = Color.FromArgb(alpha, 56, 189, 248);
                    Pen pen = new Pen(FrozenBrush(color), 0.7 + 1.6 * ratio);
                    pen.Freeze();
                    drawingContext.DrawLine(pen, new Point(projectionX[a], projectionY[a]), new Point(projectionX[b], projectionY[b]));
                    lastRenderedEdgeCount++;
                }
            }

            double threshold = MinSaturation > 1e-12 ? MinSaturation : 0.0;
            int selected = SelectedNodeIndex;
            visibleNodesBuffer.Clear();
            for (int node = 0; node < nodeCount; node++)
            {
                double magnitude = Math.Abs(GraphLatticeVisualization.EffectiveSaturation(snapshot, node, componentMask));
                if (magnitude >= threshold || node == selected) visibleNodesBuffer.Add(node);
            }
            int budget = MaxVisibleNodes > 0 ? MaxVisibleNodes : nodeCount;
            if (visibleNodesBuffer.Count > budget)
            {
                visibleNodesBuffer.Sort((left, right) =>
                {
                    int cmp = Math.Abs(GraphLatticeVisualization.EffectiveSaturation(snapshot, right, componentMask))
                        .CompareTo(Math.Abs(GraphLatticeVisualization.EffectiveSaturation(snapshot, left, componentMask)));
                    return cmp != 0 ? cmp : left.CompareTo(right);
                });
                if (visibleNodesBuffer.Count > budget) visibleNodesBuffer.RemoveRange(budget, visibleNodesBuffer.Count - budget);
            }
            visibleNodesBuffer.Sort((left, right) =>
            {
                int cmp = projectionDepth[right].CompareTo(projectionDepth[left]);
                return cmp != 0 ? cmp : left.CompareTo(right);
            });

            for (int index = 0; index < visibleNodesBuffer.Count; index++)
            {
                int node = visibleNodesBuffer[index];
                double saturation = GraphLatticeVisualization.EffectiveSaturation(snapshot, node, componentMask);
                double magnitude = Math.Abs(saturation);
                double factor = GraphLatticeVisualization.NodeSizeFactor(magnitude);
                double perspective = projectionPerspective[node];
                double radius = Math.Clamp((1.2 + 9.0 * factor) * perspective, 0.8, 24.0);
                double opacity = GraphLatticeVisualization.NodeOpacityFactor(magnitude);
                if (magnitude < threshold) opacity = Math.Max(0.35, opacity);
                byte alphaByte = (byte)Math.Clamp(opacity * 255.0, 0.0, 255.0);
                int dominant = GraphLatticeVisualization.EffectiveDominantComponent(snapshot, node, componentMask);
                Color baseColor = ComponentPalette[Math.Max(0, dominant) % ComponentPalette.Length];
                Color tint = saturation >= 0.0 ? Color.FromRgb(250, 204, 21) : Color.FromRgb(30, 64, 175);
                Color color = Blend(baseColor, tint, 0.32 * Math.Min(1.0, magnitude));
                Brush brush = FrozenBrush(Color.FromArgb(alphaByte, color.R, color.G, color.B));
                Point center = new Point(projectionX[node], projectionY[node]);
                drawingContext.DrawEllipse(brush, null, center, radius, radius);
                if (node == selected)
                {
                    Pen selectionPen = new Pen(FrozenBrush(Color.FromRgb(250, 250, 250)), 2.4);
                    selectionPen.Freeze();
                    drawingContext.DrawEllipse(null, selectionPen, center, radius + 2.0, radius + 2.0);
                }
                screenX[node] = center.X;
                screenY[node] = center.Y;
                screenRadius[node] = radius;
                screenVisible[node] = true;
                lastRenderedNodeCount++;
            }
        }

        /// <inheritdoc/>
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            dragging = true;
            dragMoved = false;
            lastMousePosition = e.GetPosition(this);
            CaptureMouse();
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging || e.LeftButton != MouseButtonState.Pressed) return;
            Point position = e.GetPosition(this);
            double dx = position.X - lastMousePosition.X;
            double dy = position.Y - lastMousePosition.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 0.5) dragMoved = true;
            yaw += dx * 0.01;
            pitch = Math.Clamp(pitch + dy * 0.01, -1.5, 1.5);
            lastMousePosition = position;
            InvalidateVisual();
        }

        /// <inheritdoc/>
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            if (!dragMoved)
            {
                int node = PickNode(e.GetPosition(this));
                ICommand? command = SelectNodeCommand;
                if (command is not null && command.CanExecute(node)) command.Execute(node);
            }
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            zoom = Math.Clamp(zoom * (e.Delta > 0 ? 1.1 : 1.0 / 1.1), 0.2, 8.0);
            InvalidateVisual();
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            ResetCamera();
            e.Handled = true;
        }

        private int PickNode(Point point)
        {
            GraphLatticeSnapshot? snapshot = Snapshot;
            if (snapshot is null || lastProjectedNodeCount != snapshot.NodeCount) return -1;
            int bestNode = -1;
            double bestDistanceSquared = double.PositiveInfinity;
            for (int node = 0; node < snapshot.NodeCount; node++)
            {
                if (!screenVisible[node]) continue;
                double dx = point.X - screenX[node];
                double dy = point.Y - screenY[node];
                double reach = Math.Max(screenRadius[node] + 4.0, 6.0);
                double distanceSquared = dx * dx + dy * dy;
                if (distanceSquared <= reach * reach && distanceSquared < bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    bestNode = node;
                }
            }
            return bestNode;
        }

        private void EnsureBuffers(int nodeCount)
        {
            if (projectionX.Length >= nodeCount && screenX.Length >= nodeCount) return;
            int size = Math.Max(nodeCount, 16);
            projectionX = new double[size];
            projectionY = new double[size];
            projectionDepth = new double[size];
            projectionPerspective = new double[size];
            screenX = new double[size];
            screenY = new double[size];
            screenRadius = new double[size];
            screenVisible = new bool[size];
        }

        private static Brush FrozenBrush(Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Color Blend(Color a, Color b, double amount)
        {
            amount = Math.Clamp(amount, 0.0, 1.0);
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * amount),
                (byte)Math.Round(a.G + (b.G - a.G) * amount),
                (byte)Math.Round(a.B + (b.B - a.B) * amount));
        }
    }
}
