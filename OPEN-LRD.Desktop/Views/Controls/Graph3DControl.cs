using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using OPEN_LRD.Desktop.Models;

namespace OPEN_LRD.Desktop.Views.Controls
{
    /// <summary>
    /// Strict-MVVM View-layer 3D viewport host rendering batched frozen node cubes and link beams,
    /// fly/orbit camera physics, 3D raycast picking for nodes &amp; links, and 2D screen-projected labels.
    /// </summary>
    public sealed class Graph3DControl : Grid
    {
        /// <summary>Identifies the NodesSource dependency property.</summary>
        public static readonly DependencyProperty NodesSourceProperty =
            DependencyProperty.Register(nameof(NodesSource), typeof(IEnumerable<VisualizerNodeDto>), typeof(Graph3DControl),
                new PropertyMetadata(null, OnSceneDataChanged));

        /// <summary>Identifies the LinksSource dependency property.</summary>
        public static readonly DependencyProperty LinksSourceProperty =
            DependencyProperty.Register(nameof(LinksSource), typeof(IEnumerable<VisualizerLinkDto>), typeof(Graph3DControl),
                new PropertyMetadata(null, OnSceneDataChanged));

        /// <summary>Identifies the LayoutSource dependency property.</summary>
        public static readonly DependencyProperty LayoutSourceProperty =
            DependencyProperty.Register(nameof(LayoutSource), typeof(VisualizerLayoutDto), typeof(Graph3DControl),
                new PropertyMetadata(null, OnLayoutOverlayChanged));

        /// <summary>Identifies the ShowLayoutOverlay dependency property.</summary>
        public static readonly DependencyProperty ShowLayoutOverlayProperty =
            DependencyProperty.Register(nameof(ShowLayoutOverlay), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(false, OnLayoutOverlayChanged));

        /// <summary>Identifies the SnapshotVersion dependency property.</summary>
        public static readonly DependencyProperty SnapshotVersionProperty =
            DependencyProperty.Register(nameof(SnapshotVersion), typeof(int), typeof(Graph3DControl),
                new PropertyMetadata(0, OnSceneDataChanged));

        /// <summary>Identifies the SelectedNode dependency property.</summary>
        public static readonly DependencyProperty SelectedNodeProperty =
            DependencyProperty.Register(nameof(SelectedNode), typeof(VisualizerNodeDto), typeof(Graph3DControl),
                new PropertyMetadata(null, OnSelectionChanged));

        /// <summary>Identifies the SelectedLink dependency property.</summary>
        public static readonly DependencyProperty SelectedLinkProperty =
            DependencyProperty.Register(nameof(SelectedLink), typeof(VisualizerLinkDto), typeof(Graph3DControl),
                new PropertyMetadata(null, OnSelectionChanged));

        /// <summary>Identifies the SelectNodeCommand dependency property.</summary>
        public static readonly DependencyProperty SelectNodeCommandProperty =
            DependencyProperty.Register(nameof(SelectNodeCommand), typeof(ICommand), typeof(Graph3DControl), new PropertyMetadata(null));

        /// <summary>Identifies the SelectLinkCommand dependency property.</summary>
        public static readonly DependencyProperty SelectLinkCommandProperty =
            DependencyProperty.Register(nameof(SelectLinkCommand), typeof(ICommand), typeof(Graph3DControl), new PropertyMetadata(null));

        /// <summary>Identifies the CloseCommand dependency property.</summary>
        public static readonly DependencyProperty CloseCommandProperty =
            DependencyProperty.Register(nameof(CloseCommand), typeof(ICommand), typeof(Graph3DControl), new PropertyMetadata(null));

        /// <summary>Identifies the ToggleHelpCommand dependency property.</summary>
        public static readonly DependencyProperty ToggleHelpCommandProperty =
            DependencyProperty.Register(nameof(ToggleHelpCommand), typeof(ICommand), typeof(Graph3DControl), new PropertyMetadata(null));

        /// <summary>Identifies the ToggleLabelsCommand dependency property.</summary>
        public static readonly DependencyProperty ToggleLabelsCommandProperty =
            DependencyProperty.Register(nameof(ToggleLabelsCommand), typeof(ICommand), typeof(Graph3DControl), new PropertyMetadata(null));

        /// <summary>Identifies the MeshScale dependency property.</summary>
        public static readonly DependencyProperty MeshScaleProperty =
            DependencyProperty.Register(nameof(MeshScale), typeof(double), typeof(Graph3DControl),
                new PropertyMetadata(1.0, OnMeshScaleChanged));

        /// <summary>Identifies the MovementSpeed dependency property.</summary>
        public static readonly DependencyProperty MovementSpeedProperty =
            DependencyProperty.Register(nameof(MovementSpeed), typeof(double), typeof(Graph3DControl), new PropertyMetadata(1.0));

        /// <summary>Identifies the RotationSpeed dependency property.</summary>
        public static readonly DependencyProperty RotationSpeedProperty =
            DependencyProperty.Register(nameof(RotationSpeed), typeof(double), typeof(Graph3DControl), new PropertyMetadata(1.0));

        /// <summary>Identifies the InvertMouseX dependency property.</summary>
        public static readonly DependencyProperty InvertMouseXProperty =
            DependencyProperty.Register(nameof(InvertMouseX), typeof(bool), typeof(Graph3DControl), new PropertyMetadata(true));

        /// <summary>Identifies the InvertMouseY dependency property.</summary>
        public static readonly DependencyProperty InvertMouseYProperty =
            DependencyProperty.Register(nameof(InvertMouseY), typeof(bool), typeof(Graph3DControl), new PropertyMetadata(false));

        /// <summary>Identifies the ShowLabels dependency property.</summary>
        public static readonly DependencyProperty ShowLabelsProperty =
            DependencyProperty.Register(nameof(ShowLabels), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(true, OnOverlaySettingChanged));

        /// <summary>Identifies the LabelMode dependency property.</summary>
        public static readonly DependencyProperty LabelModeProperty =
            DependencyProperty.Register(nameof(LabelMode), typeof(string), typeof(Graph3DControl),
                new PropertyMetadata("Focused", OnOverlaySettingChanged));

        /// <summary>Identifies the FrameAllRequestId dependency property.</summary>
        public static readonly DependencyProperty FrameAllRequestIdProperty =
            DependencyProperty.Register(nameof(FrameAllRequestId), typeof(int), typeof(Graph3DControl),
                new PropertyMetadata(0, (d, _) => ((Graph3DControl)d).FrameAll()));

        /// <summary>Identifies the ResetViewRequestId dependency property.</summary>
        public static readonly DependencyProperty ResetViewRequestIdProperty =
            DependencyProperty.Register(nameof(ResetViewRequestId), typeof(int), typeof(Graph3DControl),
                new PropertyMetadata(0, (d, _) => ((Graph3DControl)d).ResetCameraPose()));

        /// <summary>Identifies the CenterSelectionRequestId dependency property.</summary>
        public static readonly DependencyProperty CenterSelectionRequestIdProperty =
            DependencyProperty.Register(nameof(CenterSelectionRequestId), typeof(int), typeof(Graph3DControl),
                new PropertyMetadata(0, (d, _) => ((Graph3DControl)d).CenterOnSelection()));

        private readonly Viewport3D viewport;
        private readonly PerspectiveCamera camera;
        private readonly Model3DGroup rootGroup = new();
        private readonly Model3DGroup meshGroup = new();
        private readonly Model3DGroup highlightGroup = new();
        private readonly Model3DGroup layoutOverlayGroup = new();
        private readonly ScaleTransform3D meshScaleTransform = new(1.0, 1.0, 1.0);
        private readonly LabelOverlayElement labelOverlay;

        private readonly List<VisualizerNodeDto> currentNodes = new();
        private readonly Dictionary<Guid, VisualizerNodeDto> nodeById = new();
        private readonly List<VisualizerLinkDto> currentLinks = new();

        private Vector3 camPos = new(0f, 8f, 45f);
        private float camYaw = MathF.PI;
        private float camPitch = -0.15f;
        private Vector3 graphCenter = Vector3.Zero;
        private float graphRadius = 15f;

        private bool isRightMouseDragging;
        private Point lastMousePoint;
        private Point mouseDownPoint;
        private bool renderingHooked;
        private readonly Stopwatch frameClock = new();
        private double lastFrameSeconds;
        private VisualizerNodeDto? hoveredNode;

        /// <summary>Gets or sets the visible nodes collection.</summary>
        public IEnumerable<VisualizerNodeDto>? NodesSource
        {
            get => (IEnumerable<VisualizerNodeDto>?)GetValue(NodesSourceProperty);
            set => SetValue(NodesSourceProperty, value);
        }

        /// <summary>Gets or sets the visible links collection.</summary>
        public IEnumerable<VisualizerLinkDto>? LinksSource
        {
            get => (IEnumerable<VisualizerLinkDto>?)GetValue(LinksSourceProperty);
            set => SetValue(LinksSourceProperty, value);
        }

        /// <summary>Gets or sets virtual layout geometry for the optional overlay.</summary>
        public VisualizerLayoutDto? LayoutSource
        {
            get => (VisualizerLayoutDto?)GetValue(LayoutSourceProperty);
            set => SetValue(LayoutSourceProperty, value);
        }

        /// <summary>Gets or sets whether layout spokes and virtual sphere wireframes are visible.</summary>
        public bool ShowLayoutOverlay
        {
            get => (bool)GetValue(ShowLayoutOverlayProperty);
            set => SetValue(ShowLayoutOverlayProperty, value);
        }

        /// <summary>Gets or sets the snapshot version trigger.</summary>
        public int SnapshotVersion
        {
            get => (int)GetValue(SnapshotVersionProperty);
            set => SetValue(SnapshotVersionProperty, value);
        }

        /// <summary>Gets or sets the selected node.</summary>
        public VisualizerNodeDto? SelectedNode
        {
            get => (VisualizerNodeDto?)GetValue(SelectedNodeProperty);
            set => SetValue(SelectedNodeProperty, value);
        }

        /// <summary>Gets or sets the selected link.</summary>
        public VisualizerLinkDto? SelectedLink
        {
            get => (VisualizerLinkDto?)GetValue(SelectedLinkProperty);
            set => SetValue(SelectedLinkProperty, value);
        }

        /// <summary>Gets or sets the command invoked when a node is picked in 3D.</summary>
        public ICommand? SelectNodeCommand
        {
            get => (ICommand?)GetValue(SelectNodeCommandProperty);
            set => SetValue(SelectNodeCommandProperty, value);
        }

        /// <summary>Gets or sets the command invoked when a link is picked in 3D.</summary>
        public ICommand? SelectLinkCommand
        {
            get => (ICommand?)GetValue(SelectLinkCommandProperty);
            set => SetValue(SelectLinkCommandProperty, value);
        }

        /// <summary>Gets or sets the command invoked on Escape.</summary>
        public ICommand? CloseCommand
        {
            get => (ICommand?)GetValue(CloseCommandProperty);
            set => SetValue(CloseCommandProperty, value);
        }

        /// <summary>Gets or sets the command invoked on F1 / ?.</summary>
        public ICommand? ToggleHelpCommand
        {
            get => (ICommand?)GetValue(ToggleHelpCommandProperty);
            set => SetValue(ToggleHelpCommandProperty, value);
        }

        /// <summary>Gets or sets the command invoked on L.</summary>
        public ICommand? ToggleLabelsCommand
        {
            get => (ICommand?)GetValue(ToggleLabelsCommandProperty);
            set => SetValue(ToggleLabelsCommandProperty, value);
        }

        /// <summary>Gets or sets uniform scale factor applied to the entire 3D graph mesh.</summary>
        public double MeshScale
        {
            get => (double)GetValue(MeshScaleProperty);
            set => SetValue(MeshScaleProperty, value);
        }

        /// <summary>Gets or sets movement speed multiplier.</summary>
        public double MovementSpeed
        {
            get => (double)GetValue(MovementSpeedProperty);
            set => SetValue(MovementSpeedProperty, value);
        }

        /// <summary>Gets or sets rotation speed multiplier.</summary>
        public double RotationSpeed
        {
            get => (double)GetValue(RotationSpeedProperty);
            set => SetValue(RotationSpeedProperty, value);
        }

        /// <summary>Gets or sets horizontal mouse look inversion.</summary>
        public bool InvertMouseX
        {
            get => (bool)GetValue(InvertMouseXProperty);
            set => SetValue(InvertMouseXProperty, value);
        }

        /// <summary>Gets or sets vertical mouse look inversion.</summary>
        public bool InvertMouseY
        {
            get => (bool)GetValue(InvertMouseYProperty);
            set => SetValue(InvertMouseYProperty, value);
        }

        /// <summary>Gets or sets whether projected labels are shown.</summary>
        public bool ShowLabels
        {
            get => (bool)GetValue(ShowLabelsProperty);
            set => SetValue(ShowLabelsProperty, value);
        }

        /// <summary>Gets or sets label mode (Focused or All Visible).</summary>
        public string LabelMode
        {
            get => (string)GetValue(LabelModeProperty);
            set => SetValue(LabelModeProperty, value);
        }

        /// <summary>Gets or sets FrameAll trigger counter.</summary>
        public int FrameAllRequestId
        {
            get => (int)GetValue(FrameAllRequestIdProperty);
            set => SetValue(FrameAllRequestIdProperty, value);
        }

        /// <summary>Gets or sets ResetView trigger counter.</summary>
        public int ResetViewRequestId
        {
            get => (int)GetValue(ResetViewRequestIdProperty);
            set => SetValue(ResetViewRequestIdProperty, value);
        }

        /// <summary>Gets or sets CenterSelection trigger counter.</summary>
        public int CenterSelectionRequestId
        {
            get => (int)GetValue(CenterSelectionRequestIdProperty);
            set => SetValue(CenterSelectionRequestIdProperty, value);
        }

        /// <summary>Gets count of active 3D geometry batches in the scene (for verification).</summary>
        internal int ActiveGeometryBatchCount => meshGroup.Children.Count;

        /// <summary>Gets count of active virtual layout overlay batches (for verification).</summary>
        internal int ActiveLayoutOverlayBatchCount => layoutOverlayGroup.Children.Count;

        /// <summary>Initializes a new instance of <see cref="Graph3DControl"/>.</summary>
        public Graph3DControl()
        {
            ClipToBounds = true;
            Focusable = true;
            Background = new LinearGradientBrush(
                Color.FromRgb(14, 17, 25),
                Color.FromRgb(5, 7, 12),
                new Point(0, 0),
                new Point(0, 1));

            camera = new PerspectiveCamera
            {
                FieldOfView = 55.0,
                NearPlaneDistance = 0.05,
                FarPlaneDistance = 10000.0,
                UpDirection = new Vector3D(0, 1, 0)
            };

            rootGroup.Children.Add(new AmbientLight(Color.FromRgb(95, 95, 105)));
            rootGroup.Children.Add(new DirectionalLight(Color.FromRgb(235, 235, 240), new Vector3D(-1, -1.2, -1.5)));
            rootGroup.Children.Add(new DirectionalLight(Color.FromRgb(110, 140, 185), new Vector3D(1, 0.6, 1)));

            meshGroup.Transform = meshScaleTransform;
            highlightGroup.Transform = meshScaleTransform;
            layoutOverlayGroup.Transform = meshScaleTransform;
            rootGroup.Children.Add(meshGroup);
            rootGroup.Children.Add(highlightGroup);
            rootGroup.Children.Add(layoutOverlayGroup);

            viewport = new Viewport3D
            {
                Camera = camera,
                ClipToBounds = true,
                IsHitTestVisible = false
            };
            viewport.Children.Add(new ModelVisual3D { Content = rootGroup });

            labelOverlay = new LabelOverlayElement(this)
            {
                IsHitTestVisible = false
            };

            Children.Add(viewport);
            Children.Add(labelOverlay);

            SyncCameraVisual();

            Loaded += OnControlLoaded;
            Unloaded += OnControlUnloaded;
        }

        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            if (!renderingHooked)
            {
                frameClock.Restart();
                lastFrameSeconds = 0;
                CompositionTarget.Rendering += OnCompositionRendering;
                renderingHooked = true;
            }
            RebuildSceneGeometry();
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            if (renderingHooked)
            {
                CompositionTarget.Rendering -= OnCompositionRendering;
                renderingHooked = false;
                frameClock.Stop();
            }
        }

        private static void OnSceneDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((Graph3DControl)d).RebuildSceneGeometry();
        }

        private static void OnSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var ctrl = (Graph3DControl)d;
            ctrl.RebuildHighlights();
            ctrl.labelOverlay.InvalidateVisual();
        }

        private static void OnMeshScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var ctrl = (Graph3DControl)d;
            double s = Math.Clamp(ctrl.MeshScale, 0.1, 5.0);
            ctrl.meshScaleTransform.ScaleX = s;
            ctrl.meshScaleTransform.ScaleY = s;
            ctrl.meshScaleTransform.ScaleZ = s;
            ctrl.labelOverlay.InvalidateVisual();
        }

        private static void OnOverlaySettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((Graph3DControl)d).labelOverlay.InvalidateVisual();
        }

        private static void OnLayoutOverlayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((Graph3DControl)d).RebuildLayoutOverlay();
        }

        /// <inheritdoc/>
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            mouseDownPoint = e.GetPosition(this);
            lastMousePoint = mouseDownPoint;

            if (e.ChangedButton == MouseButton.Right)
            {
                isRightMouseDragging = true;
                CaptureMouse();
                e.Handled = true;
            }
        }

        /// <inheritdoc/>
        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.ChangedButton == MouseButton.Right && isRightMouseDragging)
            {
                isRightMouseDragging = false;
                ReleaseMouseCapture();
                e.Handled = true;
                return;
            }

            if (e.ChangedButton == MouseButton.Left)
            {
                Point upPt = e.GetPosition(this);
                if ((upPt - mouseDownPoint).Length <= 5.0)
                {
                    PerformRaycastPick(upPt);
                    e.Handled = true;
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point pt = e.GetPosition(this);

            if (isRightMouseDragging)
            {
                double dx = pt.X - lastMousePoint.X;
                double dy = pt.Y - lastMousePoint.Y;
                lastMousePoint = pt;

                double rotMult = Math.Clamp(RotationSpeed, 0.1, 5.0);
                float sens = (float)(0.003 * rotMult);
                float signX = InvertMouseX ? -1f : 1f;
                float signY = InvertMouseY ? 1f : -1f;

                camYaw += (float)dx * sens * signX;
                camPitch = Math.Clamp(camPitch + (float)dy * sens * signY, -1.48f, 1.48f);
                SyncCameraVisual();
                labelOverlay.InvalidateVisual();
                return;
            }

            var prevHover = hoveredNode;
            hoveredNode = FindClosestHitNode(pt);
            if (!ReferenceEquals(prevHover, hoveredNode))
            {
                RebuildHighlights();
                labelOverlay.InvalidateVisual();
            }
        }

        /// <inheritdoc/>
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            float step = e.Delta > 0 ? 3.0f : -3.0f;
            float speedScale = (float)Math.Clamp(MovementSpeed, 0.1, 5.0);
            camPos += GetLookVector() * (step * speedScale);
            SyncCameraVisual();
            labelOverlay.InvalidateVisual();
            e.Handled = true;
        }

        /// <inheritdoc/>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Keyboard.FocusedElement is TextBox)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.F:
                    if (SelectedNode is not null || SelectedLink is not null) CenterOnSelection();
                    else FrameAll();
                    e.Handled = true;
                    break;
                case Key.R:
                    ResetCameraPose();
                    e.Handled = true;
                    break;
                case Key.L:
                    if (ToggleLabelsCommand?.CanExecute(null) == true) ToggleLabelsCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.F1:
                case Key.OemQuestion:
                    if (ToggleHelpCommand?.CanExecute(null) == true) ToggleHelpCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Escape:
                    if (CloseCommand?.CanExecute(null) == true) CloseCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }

        private void OnCompositionRendering(object? sender, EventArgs e)
        {
            double now = frameClock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - lastFrameSeconds, 0.0, 0.1);
            lastFrameSeconds = now;

            if (!IsKeyboardFocusWithin || Keyboard.FocusedElement is TextBox || dt <= 0.0)
            {
                return;
            }

            bool shift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
            bool alt = Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt);

            float fwd = 0f, strafe = 0f, vert = 0f;
            if (Keyboard.IsKeyDown(Key.W)) fwd += 1f;
            if (Keyboard.IsKeyDown(Key.S)) fwd -= 1f;
            if (Keyboard.IsKeyDown(Key.D)) strafe += 1f;
            if (Keyboard.IsKeyDown(Key.A)) strafe -= 1f;
            if (Keyboard.IsKeyDown(Key.E) || Keyboard.IsKeyDown(Key.Space)) vert += 1f;
            if (Keyboard.IsKeyDown(Key.Q)) vert -= 1f;

            if (fwd == 0f && strafe == 0f && vert == 0f)
            {
                return;
            }

            float boost = shift ? 4.0f : 1.0f;

            if (alt)
            {
                // Orbit around the selection when there is one, otherwise around the graph center.
                Vector3 pivot = GetSelectionWorldCenter();
                Vector3 offset = camPos - pivot;
                float dist = MathF.Max(offset.Length(), 1.5f);
                float rotRate = (float)(1.2 * Math.Clamp(RotationSpeed, 0.1, 5.0) * boost * dt);
                camYaw += strafe * rotRate;
                camPitch = Math.Clamp(camPitch + fwd * rotRate, -1.48f, 1.48f);
                camPos = pivot - GetLookVector() * dist;
            }
            else
            {
                float baseSpeed = MathF.Max(8.0f, graphRadius * 0.6f);
                float moveRate = (float)(baseSpeed * Math.Clamp(MovementSpeed, 0.1, 5.0) * boost * dt);
                Vector3 look = GetLookVector();
                Vector3 right = Vector3.Normalize(Vector3.Cross(look, Vector3.UnitY));
                Vector3 move = look * fwd + right * strafe + Vector3.UnitY * vert;
                if (move.LengthSquared() > 1e-6f)
                {
                    camPos += Vector3.Normalize(move) * moveRate;
                }
            }

            SyncCameraVisual();
            labelOverlay.InvalidateVisual();
        }

        /// <summary>Rebuilds frozen 3D cube and link beam batches from <see cref="NodesSource"/> and <see cref="LinksSource"/>.</summary>
        public void RebuildSceneGeometry()
        {
            meshGroup.Children.Clear();
            highlightGroup.Children.Clear();
            currentNodes.Clear();
            nodeById.Clear();
            currentLinks.Clear();

            if (NodesSource is not null)
            {
                foreach (var n in NodesSource)
                {
                    currentNodes.Add(n);
                    nodeById[n.Id] = n;
                }
            }

            if (LinksSource is not null)
            {
                foreach (var l in LinksSource)
                {
                    if (nodeById.ContainsKey(l.SourceId) && nodeById.ContainsKey(l.TargetId))
                    {
                        currentLinks.Add(l);
                    }
                }
            }

            RebuildLayoutOverlay();
            if (currentNodes.Count == 0)
            {
                graphCenter = Vector3.Zero;
                graphRadius = 15f;
                labelOverlay.InvalidateVisual();
                return;
            }

            Vector3 min = new(float.MaxValue);
            Vector3 max = new(float.MinValue);
            foreach (var n in currentNodes)
            {
                var p = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            graphCenter = (min + max) * 0.5f;
            graphRadius = MathF.Max(Vector3.Distance(min, max) * 0.5f, 6.0f);

            // Group nodes by quantized RGB color so stored NodePresentationCalculator colors are preserved
            var colorBuckets = currentNodes.GroupBy(n => ((byte)(n.R & 0xF8), (byte)(n.G & 0xF8), (byte)(n.B & 0xF8)));
            foreach (var bucket in colorBuckets)
            {
                var mesh = new MeshGeometry3D();
                foreach (var node in bucket)
                {
                    AppendCube(mesh, new Vector3((float)node.X, (float)node.Y, (float)node.Z), (float)Math.Max(0.01, node.Size) * 0.45f);
                }
                mesh.Freeze();

                var color = Color.FromRgb(bucket.Key.Item1, bucket.Key.Item2, bucket.Key.Item3);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                var mat = new DiffuseMaterial(brush);
                mat.Freeze();

                var geomModel = new GeometryModel3D(mesh, mat);
                geomModel.Freeze();
                meshGroup.Children.Add(geomModel);
            }

            // Structural links retain their provenance color; all other links are batched by relation.
            foreach (var relationGroup in currentLinks.GroupBy(link =>
                         link.Origin.Equals("Structural", StringComparison.OrdinalIgnoreCase)
                             ? "Structural"
                             : link.RelationType))
            {
                var mesh = new MeshGeometry3D();
                bool isStructural = relationGroup.Key == "Structural";
                foreach (var link in relationGroup)
                {
                    if (!nodeById.TryGetValue(link.SourceId, out var sNode) ||
                        !nodeById.TryGetValue(link.TargetId, out var tNode))
                    {
                        continue;
                    }
                    var p0 = new Vector3((float)sNode.X, (float)sNode.Y, (float)sNode.Z);
                    var p1 = new Vector3((float)tNode.X, (float)tNode.Y, (float)tNode.Z);
                    float thickness = isStructural
                        ? 0.045f
                        : (float)(0.05 + 0.05 * Math.Clamp(link.Confidence, 0.1, 1.0));
                    AppendBeam(mesh, p0, p1, thickness);
                }
                AddFrozenMeshBatch(meshGroup, mesh, isStructural
                    ? Color.FromRgb(90, 115, 145)
                    : GetRelationColor(relationGroup.Key));
            }

            RebuildHighlights();
            labelOverlay.InvalidateVisual();
        }

        private void RebuildLayoutOverlay()
        {
            layoutOverlayGroup.Children.Clear();
            if (!ShowLayoutOverlay || LayoutSource is null) return;

            var anchor = new Vector3(
                (float)LayoutSource.AnchorX,
                (float)LayoutSource.AnchorY,
                (float)LayoutSource.AnchorZ);

            foreach (var trustGroup in LayoutSource.Buckets.GroupBy(bucket => bucket.IsTrusted))
            {
                var mesh = new MeshGeometry3D();
                foreach (var bucket in trustGroup)
                {
                    if (!double.IsFinite(bucket.Radius) || bucket.Radius <= 0.0 ||
                        !double.IsFinite(bucket.CenterX) || !double.IsFinite(bucket.CenterY) ||
                        !double.IsFinite(bucket.CenterZ))
                    {
                        continue;
                    }

                    var center = new Vector3(
                        (float)bucket.CenterX,
                        (float)bucket.CenterY,
                        (float)bucket.CenterZ);
                    AppendBeam(mesh, anchor, center, 0.035f);
                    AppendWireSphere(mesh, center, (float)bucket.Radius);
                }

                Color color = trustGroup.Key switch
                {
                    true => Color.FromRgb(74, 222, 128),
                    false => Color.FromRgb(251, 191, 36),
                    _ => Color.FromRgb(148, 163, 184)
                };
                AddFrozenMeshBatch(layoutOverlayGroup, mesh, color, emissive: true);
            }

            var anchorMesh = new MeshGeometry3D();
            AppendCube(anchorMesh, anchor, 0.3f);
            AddFrozenMeshBatch(layoutOverlayGroup, anchorMesh, Color.FromRgb(250, 250, 250), emissive: true);
        }

        internal static Color GetRelationColor(string relationType) => relationType switch
        {
            "HasSense" => Color.FromRgb(167, 139, 250),
            "HasUsage" => Color.FromRgb(192, 132, 252),
            "ContainsSymbol" => Color.FromRgb(129, 140, 248),
            "ContainsWord" => Color.FromRgb(96, 165, 250),
            "ContainsSentence" => Color.FromRgb(45, 212, 191),
            "ContainsGroup" => Color.FromRgb(52, 211, 153),
            "LeadingWord" => Color.FromRgb(163, 230, 53),
            "TrailingWord" => Color.FromRgb(190, 242, 100),
            "Synonym" => Color.FromRgb(192, 132, 252),
            "Antonym" => Color.FromRgb(251, 113, 133),
            "IsA" => Color.FromRgb(74, 222, 128),
            "PartOf" => Color.FromRgb(251, 191, 36),
            "Causes" => Color.FromRgb(249, 115, 22),
            "Implies" => Color.FromRgb(56, 189, 248),
            "EvaluatesWithFunction" => Color.FromRgb(45, 212, 191),
            _ => Color.FromRgb(161, 161, 170)
        };

        private static void AddFrozenMeshBatch(
            Model3DGroup target,
            MeshGeometry3D mesh,
            Color color,
            bool emissive = false)
        {
            if (mesh.Positions.Count == 0) return;
            mesh.Freeze();
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Material material = emissive ? new EmissiveMaterial(brush) : new DiffuseMaterial(brush);
            material.Freeze();
            var model = new GeometryModel3D(mesh, material);
            model.Freeze();
            target.Children.Add(model);
        }

        private static void AppendWireSphere(MeshGeometry3D mesh, Vector3 center, float radius)
        {
            const int segments = 24;
            const int longitudeRings = 8;
            float[] latitudes = { -60f, -30f, 0f, 30f, 60f };

            foreach (float latitudeDegrees in latitudes)
            {
                float latitude = latitudeDegrees * MathF.PI / 180f;
                float ringRadius = radius * MathF.Cos(latitude);
                float y = radius * MathF.Sin(latitude);
                for (int i = 0; i < segments; i++)
                {
                    float a = i * MathF.Tau / segments;
                    float b = (i + 1) * MathF.Tau / segments;
                    AppendBeam(mesh,
                        center + new Vector3(ringRadius * MathF.Cos(a), y, ringRadius * MathF.Sin(a)),
                        center + new Vector3(ringRadius * MathF.Cos(b), y, ringRadius * MathF.Sin(b)),
                        0.025f);
                }
            }

            for (int ring = 0; ring < longitudeRings; ring++)
            {
                float longitude = ring * MathF.Tau / longitudeRings;
                for (int i = 0; i < segments; i++)
                {
                    float a = -MathF.PI / 2f + i * MathF.PI / segments;
                    float b = -MathF.PI / 2f + (i + 1) * MathF.PI / segments;
                    AppendBeam(mesh,
                        center + SpherePoint(radius, a, longitude),
                        center + SpherePoint(radius, b, longitude),
                        0.025f);
                }
            }
        }

        private static Vector3 SpherePoint(float radius, float latitude, float longitude) => new(
            radius * MathF.Cos(latitude) * MathF.Cos(longitude),
            radius * MathF.Sin(latitude),
            radius * MathF.Cos(latitude) * MathF.Sin(longitude));

        private void RebuildHighlights()
        {
            highlightGroup.Children.Clear();

            if (SelectedNode is not null && nodeById.TryGetValue(SelectedNode.Id, out var selNode))
            {
                var mesh = new MeshGeometry3D();
                AppendCube(mesh, new Vector3((float)selNode.X, (float)selNode.Y, (float)selNode.Z), (float)Math.Max(0.01, selNode.Size) * 0.58f);
                mesh.Freeze();
                var matGroup = new MaterialGroup();
                matGroup.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(140, 56, 189, 248))));
                matGroup.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(56, 189, 248))));
                matGroup.Freeze();
                highlightGroup.Children.Add(new GeometryModel3D(mesh, matGroup));
            }

            if (hoveredNode is not null && (SelectedNode is null || hoveredNode.Id != SelectedNode.Id))
            {
                var mesh = new MeshGeometry3D();
                AppendCube(mesh, new Vector3((float)hoveredNode.X, (float)hoveredNode.Y, (float)hoveredNode.Z), (float)Math.Max(0.01, hoveredNode.Size) * 0.54f);
                mesh.Freeze();
                var mat = new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(250, 204, 21)));
                mat.Freeze();
                highlightGroup.Children.Add(new GeometryModel3D(mesh, mat));
            }

            if (SelectedLink is not null &&
                nodeById.TryGetValue(SelectedLink.SourceId, out var ls) &&
                nodeById.TryGetValue(SelectedLink.TargetId, out var lt))
            {
                var mesh = new MeshGeometry3D();
                AppendBeam(mesh, new Vector3((float)ls.X, (float)ls.Y, (float)ls.Z), new Vector3((float)lt.X, (float)lt.Y, (float)lt.Z), 0.16f);
                mesh.Freeze();
                var mat = new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(250, 204, 21)));
                mat.Freeze();
                highlightGroup.Children.Add(new GeometryModel3D(mesh, mat));
            }
        }

        /// <summary>Frames all visible nodes inside the camera frustum.</summary>
        public void FrameAll()
        {
            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            Vector3 scaledCenter = graphCenter * scale;
            float dist = MathF.Max(graphRadius * scale * 2.2f, 12.0f);
            camYaw = MathF.PI * 1.2f;
            camPitch = -0.25f;
            camPos = scaledCenter - GetLookVector() * dist;
            SyncCameraVisual();
            labelOverlay.InvalidateVisual();
        }

        /// <summary>Resets camera pose to initial framed orientation.</summary>
        public void ResetCameraPose()
        {
            FrameAll();
        }

        /// <summary>Centers the camera on the currently selected Node or Link midpoint.</summary>
        public void CenterOnSelection()
        {
            if (SelectedNode is null && SelectedLink is null)
            {
                FrameAll();
                return;
            }

            Vector3 target = GetSelectionWorldCenter();
            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            float standoff = MathF.Max(6.0f * scale, 5.0f);
            camPos = target - GetLookVector() * standoff;
            SyncCameraVisual();
            labelOverlay.InvalidateVisual();
        }

        private Vector3 GetSelectionWorldCenter()
        {
            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            if (SelectedNode is not null)
            {
                return new Vector3((float)SelectedNode.X, (float)SelectedNode.Y, (float)SelectedNode.Z) * scale;
            }

            if (SelectedLink is not null &&
                nodeById.TryGetValue(SelectedLink.SourceId, out var s) &&
                nodeById.TryGetValue(SelectedLink.TargetId, out var t))
            {
                var p0 = new Vector3((float)s.X, (float)s.Y, (float)s.Z) * scale;
                var p1 = new Vector3((float)t.X, (float)t.Y, (float)t.Z) * scale;
                return (p0 + p1) * 0.5f;
            }

            return graphCenter * scale;
        }

        private Vector3 GetLookVector()
        {
            float cosP = MathF.Cos(camPitch);
            return Vector3.Normalize(new Vector3(
                MathF.Sin(camYaw) * cosP,
                MathF.Sin(camPitch),
                MathF.Cos(camYaw) * cosP));
        }

        private void SyncCameraVisual()
        {
            Vector3 look = GetLookVector();
            camera.Position = new Point3D(camPos.X, camPos.Y, camPos.Z);
            camera.LookDirection = new Vector3D(look.X, look.Y, look.Z);
            camera.UpDirection = new Vector3D(0, 1, 0);
        }

        private void PerformRaycastPick(Point screenPt)
        {
            var hitNode = FindClosestHitNode(screenPt);
            if (hitNode is not null)
            {
                if (SelectNodeCommand?.CanExecute(hitNode) == true)
                {
                    SelectNodeCommand.Execute(hitNode);
                }
                return;
            }

            var hitLink = FindClosestHitLink(screenPt);
            if (hitLink is not null)
            {
                if (SelectLinkCommand?.CanExecute(hitLink) == true)
                {
                    SelectLinkCommand.Execute(hitLink);
                }
                return;
            }

            if (SelectNodeCommand?.CanExecute(null) == true)
            {
                SelectNodeCommand.Execute(null);
            }
        }

        private VisualizerNodeDto? FindClosestHitNode(Point screenPt)
        {
            if (!TryBuildPickRay(screenPt, out Vector3 rayOrigin, out Vector3 rayDir))
            {
                return null;
            }

            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            VisualizerNodeDto? best = null;
            float bestT = float.MaxValue;

            foreach (var n in currentNodes)
            {
                Vector3 center = new Vector3((float)n.X, (float)n.Y, (float)n.Z) * scale;
                float radius = (float)Math.Max(0.01, n.Size) * 0.52f * scale;
                if (RayIntersectsSphere(rayOrigin, rayDir, center, radius, out float t) && t < bestT)
                {
                    bestT = t;
                    best = n;
                }
            }

            return best;
        }

        private VisualizerLinkDto? FindClosestHitLink(Point screenPt)
        {
            if (!TryBuildPickRay(screenPt, out Vector3 rayOrigin, out Vector3 rayDir))
            {
                return null;
            }

            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            VisualizerLinkDto? best = null;
            float bestDepth = float.MaxValue;
            float hitRadius = 0.22f * scale;

            foreach (var link in currentLinks)
            {
                if (!nodeById.TryGetValue(link.SourceId, out var s) || !nodeById.TryGetValue(link.TargetId, out var t))
                {
                    continue;
                }
                Vector3 a = new Vector3((float)s.X, (float)s.Y, (float)s.Z) * scale;
                Vector3 b = new Vector3((float)t.X, (float)t.Y, (float)t.Z) * scale;
                if (RaySegmentDistance(rayOrigin, rayDir, a, b, out float rayT, out float dist) &&
                    rayT > 0.05f && dist <= hitRadius && rayT < bestDepth)
                {
                    bestDepth = rayT;
                    best = link;
                }
            }

            return best;
        }

        private bool TryBuildPickRay(Point screenPt, out Vector3 origin, out Vector3 dir)
        {
            origin = camPos;
            dir = Vector3.UnitZ;
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 1.0 || h <= 1.0) return false;

            double ndcX = (2.0 * screenPt.X / w) - 1.0;
            double ndcY = 1.0 - (2.0 * screenPt.Y / h);
            double aspect = w / h;
            double tanHalfHorizontal = Math.Tan(camera.FieldOfView * Math.PI / 360.0);
            double tanHalfVertical = tanHalfHorizontal / aspect;

            Vector3 look = GetLookVector();
            Vector3 right = Vector3.Normalize(Vector3.Cross(look, Vector3.UnitY));
            Vector3 up = Vector3.Normalize(Vector3.Cross(right, look));

            dir = Vector3.Normalize(
                look +
                right * (float)(ndcX * tanHalfHorizontal) +
                up * (float)(ndcY * tanHalfVertical));
            return true;
        }

        private bool TryProjectToScreen(Vector3 worldPt, out Point screenPt, out float depth)
        {
            screenPt = default;
            depth = 0f;
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 1.0 || h <= 1.0) return false;

            Vector3 look = GetLookVector();
            Vector3 delta = worldPt - camPos;
            depth = Vector3.Dot(delta, look);
            if (depth <= 0.1f || depth > 5000f) return false;

            Vector3 right = Vector3.Normalize(Vector3.Cross(look, Vector3.UnitY));
            Vector3 up = Vector3.Normalize(Vector3.Cross(right, look));

            double aspect = w / h;
            double tanHalfHorizontal = Math.Tan(camera.FieldOfView * Math.PI / 360.0);
            double tanHalfVertical = tanHalfHorizontal / aspect;

            double ndcX = Vector3.Dot(delta, right) / (depth * tanHalfHorizontal);
            double ndcY = Vector3.Dot(delta, up) / (depth * tanHalfVertical);
            if (Math.Abs(ndcX) > 1.05 || Math.Abs(ndcY) > 1.05) return false;

            screenPt = new Point((ndcX + 1.0) * 0.5 * w, (1.0 - ndcY) * 0.5 * h);
            return true;
        }

        private static bool RayIntersectsSphere(Vector3 rayOrigin, Vector3 rayDir, Vector3 center, float radius, out float t)
        {
            t = 0f;
            Vector3 oc = rayOrigin - center;
            float b = Vector3.Dot(oc, rayDir);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;
            if (disc < 0f) return false;
            float sqrtDisc = MathF.Sqrt(disc);
            float t0 = -b - sqrtDisc;
            float t1 = -b + sqrtDisc;
            t = t0 > 0.05f ? t0 : t1;
            return t > 0.05f;
        }

        private static bool RaySegmentDistance(Vector3 rayOrigin, Vector3 rayDir, Vector3 a, Vector3 b, out float rayT, out float distance)
        {
            Vector3 u = rayDir;
            Vector3 v = b - a;
            Vector3 w = rayOrigin - a;
            float aDot = Vector3.Dot(u, u);
            float bDot = Vector3.Dot(u, v);
            float cDot = Vector3.Dot(v, v);
            float dDot = Vector3.Dot(u, w);
            float eDot = Vector3.Dot(v, w);
            float denom = aDot * cDot - bDot * bDot;

            float sc, tc;
            if (denom < 1e-6f)
            {
                sc = 0f;
                tc = cDot > 1e-6f ? Math.Clamp(eDot / cDot, 0f, 1f) : 0f;
            }
            else
            {
                sc = (bDot * eDot - cDot * dDot) / denom;
                tc = Math.Clamp((aDot * eDot - bDot * dDot) / denom, 0f, 1f);
                sc = MathF.Max(0f, Vector3.Dot(u, (a + v * tc) - rayOrigin));
            }

            rayT = sc;
            Vector3 closestRay = rayOrigin + u * sc;
            Vector3 closestSeg = a + v * tc;
            distance = Vector3.Distance(closestRay, closestSeg);
            return true;
        }

        private static void AppendCube(MeshGeometry3D mesh, Vector3 center, float halfSize)
        {
            int baseIdx = mesh.Positions.Count;
            Span<Vector3> corners = stackalloc Vector3[8]
            {
                center + new Vector3(-halfSize, -halfSize,  halfSize),
                center + new Vector3( halfSize, -halfSize,  halfSize),
                center + new Vector3( halfSize,  halfSize,  halfSize),
                center + new Vector3(-halfSize,  halfSize,  halfSize),
                center + new Vector3(-halfSize, -halfSize, -halfSize),
                center + new Vector3( halfSize, -halfSize, -halfSize),
                center + new Vector3( halfSize,  halfSize, -halfSize),
                center + new Vector3(-halfSize,  halfSize, -halfSize)
            };

            foreach (var c in corners)
            {
                mesh.Positions.Add(new Point3D(c.X, c.Y, c.Z));
            }

            ReadOnlySpan<int> tris = stackalloc int[36]
            {
                0,1,2, 0,2,3, // front
                1,5,6, 1,6,2, // right
                5,4,7, 5,7,6, // back
                4,0,3, 4,3,7, // left
                3,2,6, 3,6,7, // top
                4,5,1, 4,1,0  // bottom
            };

            foreach (int idx in tris)
            {
                mesh.TriangleIndices.Add(baseIdx + idx);
            }
        }

        private static void AppendBeam(MeshGeometry3D mesh, Vector3 a, Vector3 b, float halfWidth)
        {
            Vector3 dir = b - a;
            if (dir.LengthSquared() < 1e-6f) return;
            Vector3 nDir = Vector3.Normalize(dir);
            Vector3 refUp = MathF.Abs(nDir.Y) > 0.92f ? Vector3.UnitX : Vector3.UnitY;
            Vector3 side1 = Vector3.Normalize(Vector3.Cross(nDir, refUp)) * halfWidth;
            Vector3 side2 = Vector3.Normalize(Vector3.Cross(nDir, side1)) * halfWidth;

            int baseIdx = mesh.Positions.Count;
            mesh.Positions.Add(new Point3D(a.X - side1.X, a.Y - side1.Y, a.Z - side1.Z));
            mesh.Positions.Add(new Point3D(a.X + side1.X, a.Y + side1.Y, a.Z + side1.Z));
            mesh.Positions.Add(new Point3D(b.X + side1.X, b.Y + side1.Y, b.Z + side1.Z));
            mesh.Positions.Add(new Point3D(b.X - side1.X, b.Y - side1.Y, b.Z - side1.Z));

            mesh.Positions.Add(new Point3D(a.X - side2.X, a.Y - side2.Y, a.Z - side2.Z));
            mesh.Positions.Add(new Point3D(a.X + side2.X, a.Y + side2.Y, a.Z + side2.Z));
            mesh.Positions.Add(new Point3D(b.X + side2.X, b.Y + side2.Y, b.Z + side2.Z));
            mesh.Positions.Add(new Point3D(b.X - side2.X, b.Y - side2.Y, b.Z - side2.Z));

            ReadOnlySpan<int> tris = stackalloc int[24]
            {
                0,1,2, 0,2,3,
                2,1,0, 3,2,0,
                4,5,6, 4,6,7,
                6,5,4, 7,6,4
            };
            foreach (int idx in tris)
            {
                mesh.TriangleIndices.Add(baseIdx + idx);
            }
        }

        private sealed class LabelOverlayElement : FrameworkElement
        {
            private static readonly Typeface BadgeTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            private static readonly Brush BadgeBg;
            private static readonly Pen NormalBorder;
            private static readonly Pen SelectedBorder;
            private static readonly Pen HoveredBorder;

            static LabelOverlayElement()
            {
                var bg = new SolidColorBrush(Color.FromArgb(215, 15, 18, 26));
                bg.Freeze();
                BadgeBg = bg;

                var nb = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.0);
                nb.Freeze();
                NormalBorder = nb;

                var sb = new Pen(new SolidColorBrush(Color.FromRgb(56, 189, 248)), 1.6);
                sb.Freeze();
                SelectedBorder = sb;

                var hb = new Pen(new SolidColorBrush(Color.FromRgb(250, 204, 21)), 1.5);
                hb.Freeze();
                HoveredBorder = hb;
            }

            private readonly Graph3DControl owner;

            public LabelOverlayElement(Graph3DControl owner)
            {
                this.owner = owner;
            }

            protected override void OnRender(DrawingContext dc)
            {
                base.OnRender(dc);
                if (!owner.ShowLabels || owner.currentNodes.Count == 0) return;

                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                float scale = (float)Math.Clamp(owner.MeshScale, 0.1, 5.0);
                var placed = new List<Rect>();

                void TryDrawNodeLabel(VisualizerNodeDto node, Pen borderPen, bool forceDraw)
                {
                    Vector3 world = new Vector3((float)node.X, (float)node.Y, (float)node.Z) * scale;
                    if (!owner.TryProjectToScreen(world, out Point pt, out _)) return;

                    string text = node.Label.Length > 42 ? node.Label[..42] + "..." : node.Label;
                    var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BadgeTypeface, 11.5, Brushes.White, dpi);
                    var rect = new Rect(pt.X - ft.Width * 0.5 - 6, pt.Y - ft.Height - 14, ft.Width + 12, ft.Height + 6);

                    if (!forceDraw)
                    {
                        foreach (var r in placed)
                        {
                            if (r.IntersectsWith(rect)) return;
                        }
                    }

                    placed.Add(rect);
                    dc.DrawRoundedRectangle(BadgeBg, borderPen, rect, 4, 4);
                    dc.DrawText(ft, new Point(rect.X + 6, rect.Y + 3));
                }

                if (owner.SelectedNode is not null && owner.nodeById.TryGetValue(owner.SelectedNode.Id, out var sel))
                {
                    TryDrawNodeLabel(sel, SelectedBorder, true);
                }

                if (owner.hoveredNode is not null && (owner.SelectedNode is null || owner.hoveredNode.Id != owner.SelectedNode.Id))
                {
                    TryDrawNodeLabel(owner.hoveredNode, HoveredBorder, true);
                }

                if (string.Equals(owner.LabelMode, "All Visible", StringComparison.OrdinalIgnoreCase))
                {
                    var sorted = owner.currentNodes
                        .Select(n => (Node: n, DistSq: Vector3.DistanceSquared(owner.camPos, new Vector3((float)n.X, (float)n.Y, (float)n.Z) * scale)))
                        .OrderBy(x => x.DistSq)
                        .Take(45);

                    foreach (var item in sorted)
                    {
                        if (placed.Count >= 40) break;
                        if (owner.SelectedNode?.Id == item.Node.Id || owner.hoveredNode?.Id == item.Node.Id) continue;
                        TryDrawNodeLabel(item.Node, NormalBorder, false);
                    }
                }
            }
        }
    }
}
