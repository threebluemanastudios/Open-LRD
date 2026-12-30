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
        private const int MaximumClusterSpheres = 64;
        private const float CameraFramingDistanceFactor = 2.8f;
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

        /// <summary>Identifies the hierarchy primary-category source dependency property.</summary>
        public static readonly DependencyProperty PrimaryBucketsSourceProperty =
            DependencyProperty.Register(nameof(PrimaryBucketsSource),
                typeof(IEnumerable<VisualizerLayoutBucketDto>), typeof(Graph3DControl),
                new PropertyMetadata(null, OnLayoutOverlayChanged));

        /// <summary>Identifies the persisted sub-cluster sphere overlay dependency property.</summary>
        public static readonly DependencyProperty SubClusterSpheresSourceProperty =
            DependencyProperty.Register(nameof(SubClusterSpheresSource), typeof(IEnumerable<VisualizerSubClusterSphereDto>),
                typeof(Graph3DControl), new PropertyMetadata(null, OnLayoutOverlayChanged));

        /// <summary>Identifies the macro-overview hub badge source dependency property.</summary>
        public static readonly DependencyProperty MacroHubBadgesSourceProperty =
            DependencyProperty.Register(nameof(MacroHubBadgesSource), typeof(IEnumerable<VisualizerMacroHubBadgeDto>),
                typeof(Graph3DControl), new PropertyMetadata(null, OnLayoutOverlayChanged));

        /// <summary>Identifies the macro-overview inter-cluster link source dependency property.</summary>
        public static readonly DependencyProperty MacroInterClusterLinksSourceProperty =
            DependencyProperty.Register(nameof(MacroInterClusterLinksSource),
                typeof(IEnumerable<VisualizerAggregatedInterClusterLinkDto>), typeof(Graph3DControl),
                new PropertyMetadata(null, OnLayoutOverlayChanged));

        /// <summary>Identifies the bounded top-weighted macro landmark source dependency property.</summary>
        public static readonly DependencyProperty MacroLandmarksSourceProperty =
            DependencyProperty.Register(nameof(MacroLandmarksSource), typeof(IEnumerable<VisualizerNodeDto>),
                typeof(Graph3DControl), new PropertyMetadata(null, OnLayoutOverlayChanged));

        /// <summary>Identifies the ShowLayoutOverlay dependency property.</summary>
        public static readonly DependencyProperty ShowLayoutOverlayProperty =
            DependencyProperty.Register(nameof(ShowLayoutOverlay), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(false, OnLayoutOverlayChanged));

        /// <summary>Identifies the ShowClusterSpheres dependency property (sphere-first solid spheres, S1).</summary>
        public static readonly DependencyProperty ShowClusterSpheresProperty =
            DependencyProperty.Register(nameof(ShowClusterSpheres), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(true, OnLayoutOverlayChanged));

        /// <summary>Identifies the HierarchyScene dependency property (sphere-first drill-down presentation).</summary>
        public static readonly DependencyProperty HierarchySceneProperty =
            DependencyProperty.Register(nameof(HierarchyScene), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(false, OnLayoutOverlayChanged));

        /// <summary>Identifies the ShowPrimarySpheres dependency property for the root hierarchy level.</summary>
        public static readonly DependencyProperty ShowPrimarySpheresProperty =
            DependencyProperty.Register(nameof(ShowPrimarySpheres), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(true, OnLayoutOverlayChanged));

        /// <summary>Identifies the ShowClusterArms dependency property (root axial arms to the centre anchor).</summary>
        public static readonly DependencyProperty ShowClusterArmsProperty =
            DependencyProperty.Register(nameof(ShowClusterArms), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(true, OnLayoutOverlayChanged));

        /// <summary>Identifies the ShowSphereLabels dependency property (floating sphere labels, S1/S2).</summary>
        public static readonly DependencyProperty ShowSphereLabelsProperty =
            DependencyProperty.Register(nameof(ShowSphereLabels), typeof(bool), typeof(Graph3DControl),
                new PropertyMetadata(true, OnOverlaySettingChanged));

        /// <summary>Identifies the FocusedSphereKey dependency property (translucent shell plus wire outline, S2).</summary>
        public static readonly DependencyProperty FocusedSphereKeyProperty =
            DependencyProperty.Register(nameof(FocusedSphereKey), typeof(string), typeof(Graph3DControl),
                new PropertyMetadata(null, OnLayoutOverlayChanged));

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

        /// <summary>Identifies the command invoked when a visible primary layout bucket sphere is picked.</summary>
        public static readonly DependencyProperty FocusClusterCommandProperty =
            DependencyProperty.Register(nameof(FocusClusterCommand), typeof(ICommand), typeof(Graph3DControl), new PropertyMetadata(null));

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
        private int activeSubClusterSphereCount;
        private int activePrimarySphereCount;
        private int activeFocusedSphereCount;
        private int activeAggregatedInterClusterBeamCount;
        private int activeMacroLandmarkCount;
        private int lastRenderedMacroHubBadgeCount;
        private int lastRenderedSubClusterLabelCount;
        private bool cameraTransitionActive;
        private Vector3 cameraTransitionStartPosition;
        private Vector3 cameraTransitionTargetPosition;
        private float cameraTransitionStartYaw;
        private float cameraTransitionTargetYaw;
        private float cameraTransitionStartPitch;
        private float cameraTransitionTargetPitch;
        private double cameraTransitionElapsed;
        private double cameraTransitionDuration;
        private const double DefaultCameraTransitionDurationSeconds = 0.4;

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

        /// <summary>Gets or sets the populated primary category buckets rendered at the hierarchy root.</summary>
        public IEnumerable<VisualizerLayoutBucketDto>? PrimaryBucketsSource
        {
            get => (IEnumerable<VisualizerLayoutBucketDto>?)GetValue(PrimaryBucketsSourceProperty);
            set => SetValue(PrimaryBucketsSourceProperty, value);
        }

        /// <summary>Gets or sets the persisted sub-cluster spheres shown with the layout overlay.</summary>
        public IEnumerable<VisualizerSubClusterSphereDto>? SubClusterSpheresSource
        {
            get => (IEnumerable<VisualizerSubClusterSphereDto>?)GetValue(SubClusterSpheresSourceProperty);
            set => SetValue(SubClusterSpheresSourceProperty, value);
        }

        /// <summary>Gets or sets the macro-overview hub badges projected above primary layout buckets.</summary>
        public IEnumerable<VisualizerMacroHubBadgeDto>? MacroHubBadgesSource
        {
            get => (IEnumerable<VisualizerMacroHubBadgeDto>?)GetValue(MacroHubBadgesSourceProperty);
            set => SetValue(MacroHubBadgesSourceProperty, value);
        }

        /// <summary>Gets or sets aggregated inter-cluster links rendered between macro hubs.</summary>
        public IEnumerable<VisualizerAggregatedInterClusterLinkDto>? MacroInterClusterLinksSource
        {
            get => (IEnumerable<VisualizerAggregatedInterClusterLinkDto>?)GetValue(MacroInterClusterLinksSourceProperty);
            set => SetValue(MacroInterClusterLinksSourceProperty, value);
        }

        /// <summary>Gets or sets the bounded top-weighted nodes highlighted in macro overview.</summary>
        public IEnumerable<VisualizerNodeDto>? MacroLandmarksSource
        {
            get => (IEnumerable<VisualizerNodeDto>?)GetValue(MacroLandmarksSourceProperty);
            set => SetValue(MacroLandmarksSourceProperty, value);
        }

        /// <summary>Gets or sets whether layout spokes and virtual sphere wireframes are visible.</summary>
        public bool ShowLayoutOverlay
        {
            get => (bool)GetValue(ShowLayoutOverlayProperty);
            set => SetValue(ShowLayoutOverlayProperty, value);
        }

        /// <summary>Gets or sets whether primary/sub-cluster spheres render as solid meshes (focused sphere translucent plus wire, S1/S2).</summary>
        public bool ShowClusterSpheres
        {
            get => (bool)GetValue(ShowClusterSpheresProperty);
            set => SetValue(ShowClusterSpheresProperty, value);
        }

        /// <summary>Gets or sets whether the control renders the hierarchical sphere-first scene.</summary>
        public bool HierarchyScene
        {
            get => (bool)GetValue(HierarchySceneProperty);
            set => SetValue(HierarchySceneProperty, value);
        }

        /// <summary>Gets or sets whether the root primary category spheres are rendered.</summary>
        public bool ShowPrimarySpheres
        {
            get => (bool)GetValue(ShowPrimarySpheresProperty);
            set => SetValue(ShowPrimarySpheresProperty, value);
        }

        /// <summary>Gets or sets whether root axial arms join category spheres to the centre anchor.</summary>
        public bool ShowClusterArms
        {
            get => (bool)GetValue(ShowClusterArmsProperty);
            set => SetValue(ShowClusterArmsProperty, value);
        }

        /// <summary>Gets or sets whether floating primary/sub-cluster sphere labels are drawn (S1).</summary>
        public bool ShowSphereLabels
        {
            get => (bool)GetValue(ShowSphereLabelsProperty);
            set => SetValue(ShowSphereLabelsProperty, value);
        }

        /// <summary>Gets or sets the focused sphere key (layout bucket key or sub-cluster focus key), or null at overview.</summary>
        public string? FocusedSphereKey
        {
            get => (string?)GetValue(FocusedSphereKeyProperty);
            set => SetValue(FocusedSphereKeyProperty, value);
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

        /// <summary>Gets or sets the command invoked when a visible layout bucket sphere is picked.</summary>
        public ICommand? FocusClusterCommand
        {
            get => (ICommand?)GetValue(FocusClusterCommandProperty);
            set => SetValue(FocusClusterCommandProperty, value);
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

        /// <summary>Gets the number of currently rendered persisted sub-cluster spheres for verification.</summary>
        internal int ActiveSubClusterSphereCount => activeSubClusterSphereCount;

        /// <summary>Gets the number of currently rendered primary bucket spheres for verification.</summary>
        internal int ActivePrimarySphereCount => activePrimarySphereCount;

        /// <summary>Gets the number of currently rendered focused (translucent shell plus wire) spheres for verification.</summary>
        internal int ActiveFocusedSphereCount => activeFocusedSphereCount;

        /// <summary>Gets the number of sub-cluster sphere labels drawn on the most recent 2D overlay pass.</summary>
        internal int LastRenderedSubClusterLabelCount => lastRenderedSubClusterLabelCount;

        /// <summary>Gets the number of aggregated inter-cluster beams in the current layout overlay.</summary>
        internal int ActiveAggregatedInterClusterBeamCount => activeAggregatedInterClusterBeamCount;

        /// <summary>Gets the number of loaded-snapshot landmark halos rendered in the layout overlay.</summary>
        internal int ActiveMacroLandmarkCount => activeMacroLandmarkCount;

        /// <summary>Gets the number of macro hub badges drawn on the most recent 2D overlay pass.</summary>
        internal int LastRenderedMacroHubBadgeCount => lastRenderedMacroHubBadgeCount;

        /// <summary>Draws the macro hub badges through the normal 2D overlay renderer for STA tests.</summary>
        internal int RenderMacroHubBadgesForTest(DrawingContext drawingContext) =>
            labelOverlay.DrawMacroHubBadgesForTest(drawingContext);

        /// <summary>Draws the sub-cluster sphere labels through the normal 2D overlay renderer for STA tests.</summary>
        internal int RenderSubClusterSphereLabelsForTest(DrawingContext drawingContext) =>
            labelOverlay.DrawSubClusterSphereLabelsForTest(drawingContext);

        /// <summary>Exposes transition state and camera pose to deterministic STA lifecycle tests.</summary>
        internal bool IsCameraTransitionActiveForTest => cameraTransitionActive;

        /// <summary>Gets the current camera position for deterministic STA lifecycle tests.</summary>
        internal Point3D CameraPositionForTest => camera.Position;

        /// <summary>Gets the current camera transition target for deterministic STA lifecycle tests.</summary>
        internal Point3D CameraTransitionTargetForTest => new(
            cameraTransitionTargetPosition.X,
            cameraTransitionTargetPosition.Y,
            cameraTransitionTargetPosition.Z);

        /// <summary>Advances the active camera transition using a deterministic elapsed-time delta for STA tests.</summary>
        internal void AdvanceCameraTransitionForTest(double elapsedSeconds)
        {
            if (UpdateCameraTransition(elapsedSeconds))
            {
                SyncCameraVisual();
                labelOverlay.InvalidateVisual();
            }
        }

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
            var control = (Graph3DControl)d;
            control.RebuildLayoutOverlay();
            control.labelOverlay.InvalidateVisual();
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
                cameraTransitionActive = false;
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
            cameraTransitionActive = false;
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

            bool cameraTransitionChanged = dt > 0.0 && UpdateCameraTransition(dt);
            if (cameraTransitionChanged)
            {
                SyncCameraVisual();
                labelOverlay.InvalidateVisual();
            }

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

            cameraTransitionActive = false;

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

        /// <summary>
        /// Renders exactly one drill-down level: root category shells plus axial arms, or the
        /// focused category's child spheres, or leaf nodes (handled by scene geometry only).
        /// Expanded shells and parent arms are never emitted into this level's overlay.
        /// </summary>
        private void RebuildHierarchyLayoutOverlay()
        {
            if (LayoutSource is null) return;
            var anchor = new Vector3(
                (float)LayoutSource.AnchorX,
                (float)LayoutSource.AnchorY,
                (float)LayoutSource.AnchorZ);

            if (ShowPrimarySpheres)
            {
                var armMesh = new MeshGeometry3D();
                foreach (IGrouping<bool?, VisualizerLayoutBucketDto> trustGroup in
                         GetHierarchyPrimaryBuckets().GroupBy(bucket => bucket.IsTrusted))
                {
                    var sphereMesh = new MeshGeometry3D();
                    foreach (VisualizerLayoutBucketDto bucket in trustGroup)
                    {
                        if (!IsValidLayoutSphere(bucket)) continue;
                        var center = new Vector3(
                            (float)bucket.CenterX,
                            (float)bucket.CenterY,
                            (float)bucket.CenterZ);
                        float radius = (float)bucket.Radius;
                        AppendSolidSphere(sphereMesh, center, radius);
                        if (ShowClusterArms) AppendBeam(armMesh, anchor, center, 0.035f);
                        activePrimarySphereCount++;
                    }

                    Color color = trustGroup.Key switch
                    {
                        true => Color.FromRgb(74, 222, 128),
                        false => Color.FromRgb(251, 191, 36),
                        _ => Color.FromRgb(148, 163, 184)
                    };
                    AddFrozenMeshBatch(layoutOverlayGroup, sphereMesh, color);
                }

                if (ShowClusterArms)
                {
                    AddFrozenMeshBatch(layoutOverlayGroup, armMesh, Color.FromRgb(96, 165, 250), emissive: true);
                    var anchorMesh = new MeshGeometry3D();
                    AppendCube(anchorMesh, anchor, 0.3f);
                    AddFrozenMeshBatch(layoutOverlayGroup, anchorMesh, Color.FromRgb(250, 250, 250), emissive: true);
                }
            }

            Color[] palette =
            {
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(192, 132, 252),
                Color.FromRgb(251, 191, 36),
                Color.FromRgb(74, 222, 128),
                Color.FromRgb(251, 113, 133),
                Color.FromRgb(45, 212, 191)
            };
            foreach (IGrouping<int, VisualizerSubClusterSphereDto> paletteGroup in
                     GetRenderableSubClusterSpheres()
                     .Where(sphere => sphere.PaletteIndex >= 0 && sphere.PaletteIndex < palette.Length)
                     .GroupBy(sphere => sphere.PaletteIndex)
                     .OrderBy(group => group.Key))
            {
                var mesh = new MeshGeometry3D();
                foreach (VisualizerSubClusterSphereDto sphere in paletteGroup)
                {
                    if (!double.IsFinite(sphere.Radius) || sphere.Radius <= 0.0 ||
                        !double.IsFinite(sphere.CenterX) || !double.IsFinite(sphere.CenterY) ||
                        !double.IsFinite(sphere.CenterZ))
                    {
                        continue;
                    }
                    AppendSolidSphere(
                        mesh,
                        new Vector3((float)sphere.CenterX, (float)sphere.CenterY, (float)sphere.CenterZ),
                        (float)sphere.Radius,
                        segments: 12,
                        rings: 8);
                    activeSubClusterSphereCount++;
                }
                AddFrozenMeshBatch(layoutOverlayGroup, mesh, palette[paletteGroup.Key]);
            }
        }

        private void RebuildLayoutOverlay()
        {
            layoutOverlayGroup.Children.Clear();
            activeSubClusterSphereCount = 0;
            activePrimarySphereCount = 0;
            activeFocusedSphereCount = 0;
            activeAggregatedInterClusterBeamCount = 0;
            activeMacroLandmarkCount = 0;
            bool showSpheres = ShowClusterSpheres;
            bool showOverlay = ShowLayoutOverlay;
            if (HierarchyScene && LayoutSource is not null)
            {
                RebuildHierarchyLayoutOverlay();
                return;
            }
            if ((!showSpheres && !showOverlay) || LayoutSource is null) return;

            var anchor = new Vector3(
                (float)LayoutSource.AnchorX,
                (float)LayoutSource.AnchorY,
                (float)LayoutSource.AnchorZ);

            foreach (var trustGroup in LayoutSource.Buckets.GroupBy(bucket => bucket.IsTrusted))
            {
                var mesh = new MeshGeometry3D();
                var focusedSolidMesh = new MeshGeometry3D();
                var focusedWireMesh = new MeshGeometry3D();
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
                    if (showOverlay) AppendBeam(mesh, anchor, center, 0.035f);
                    bool focused = string.Equals(bucket.Key, FocusedSphereKey, StringComparison.Ordinal);
                    if (focused && showSpheres)
                    {
                        // S2: focused sphere is a translucent shell plus a wire outline.
                        AppendSolidSphere(focusedSolidMesh, center, (float)bucket.Radius);
                        AppendWireSphere(focusedWireMesh, center, (float)bucket.Radius);
                        activeFocusedSphereCount++;
                    }
                    else if (showSpheres)
                    {
                        AppendSolidSphere(mesh, center, (float)bucket.Radius);
                    }
                    else
                    {
                        AppendWireSphere(mesh, center, (float)bucket.Radius);
                    }
                    activePrimarySphereCount++;
                }

                Color color = trustGroup.Key switch
                {
                    true => Color.FromRgb(74, 222, 128),
                    false => Color.FromRgb(251, 191, 36),
                    _ => Color.FromRgb(148, 163, 184)
                };
                AddFrozenMeshBatch(layoutOverlayGroup, mesh, color, emissive: !showSpheres);
                AddFrozenMeshBatch(layoutOverlayGroup, focusedSolidMesh, color, emissive: false, alpha: 90);
                AddFrozenMeshBatch(layoutOverlayGroup, focusedWireMesh, color, emissive: true);
            }

            if (!showOverlay && !showSpheres) return;

            var bucketsByKey = LayoutSource.Buckets.ToDictionary(bucket => bucket.Key, StringComparer.Ordinal);
            var aggregateMesh = new MeshGeometry3D();
            foreach (VisualizerAggregatedInterClusterLinkDto link in
                     showOverlay
                         ? MacroInterClusterLinksSource ?? Array.Empty<VisualizerAggregatedInterClusterLinkDto>()
                         : Array.Empty<VisualizerAggregatedInterClusterLinkDto>())
            {
                if (!bucketsByKey.TryGetValue(link.SourceBucketKey, out VisualizerLayoutBucketDto? source) ||
                    !bucketsByKey.TryGetValue(link.TargetBucketKey, out VisualizerLayoutBucketDto? target) ||
                    !double.IsFinite(source.CenterX) || !double.IsFinite(source.CenterY) || !double.IsFinite(source.CenterZ) ||
                    !double.IsFinite(target.CenterX) || !double.IsFinite(target.CenterY) || !double.IsFinite(target.CenterZ))
                {
                    continue;
                }

                float averageConfidence = link.LinkCount > 0
                    ? (float)Math.Clamp(link.AggregateConfidence / link.LinkCount, 0.0, 1.0)
                    : 0.0f;
                float thickness = Math.Clamp(0.035f + MathF.Log2(Math.Max(1, link.LinkCount)) * 0.018f +
                                              averageConfidence * 0.025f, 0.035f, 0.16f);
                AppendBeam(
                    aggregateMesh,
                    new Vector3((float)source.CenterX, (float)source.CenterY, (float)source.CenterZ),
                    new Vector3((float)target.CenterX, (float)target.CenterY, (float)target.CenterZ),
                    thickness);
                activeAggregatedInterClusterBeamCount++;
            }
            AddFrozenMeshBatch(layoutOverlayGroup, aggregateMesh, Color.FromRgb(56, 189, 248), emissive: true);

            var landmarkMesh = new MeshGeometry3D();
            foreach (VisualizerNodeDto landmark in showOverlay
                         ? MacroLandmarksSource ?? Array.Empty<VisualizerNodeDto>()
                         : Array.Empty<VisualizerNodeDto>())
            {
                if (!nodeById.ContainsKey(landmark.Id) ||
                    !double.IsFinite(landmark.X) || !double.IsFinite(landmark.Y) || !double.IsFinite(landmark.Z))
                {
                    continue;
                }

                float radius = Math.Clamp(0.55f + (float)Math.Clamp(landmark.Weight, 0.0, 1.0) * 0.7f, 0.55f, 1.25f);
                AppendWireSphere(
                    landmarkMesh,
                    new Vector3((float)landmark.X, (float)landmark.Y, (float)landmark.Z),
                    radius,
                    segments: 8,
                    longitudeRings: 3);
                activeMacroLandmarkCount++;
            }
            AddFrozenMeshBatch(layoutOverlayGroup, landmarkMesh, Color.FromRgb(253, 224, 71), emissive: true);

            Color[] subClusterPalette =
            {
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(192, 132, 252),
                Color.FromRgb(251, 191, 36),
                Color.FromRgb(74, 222, 128),
                Color.FromRgb(251, 113, 133),
                Color.FromRgb(45, 212, 191)
            };
            foreach (IGrouping<int, VisualizerSubClusterSphereDto> paletteGroup in
                     GetRenderableSubClusterSpheres()
                     .Where(sphere => sphere.PaletteIndex >= 0 && sphere.PaletteIndex < subClusterPalette.Length)
                     .GroupBy(sphere => sphere.PaletteIndex)
                     .OrderBy(group => group.Key))
            {
                var mesh = new MeshGeometry3D();
                var focusedSolidMesh = new MeshGeometry3D();
                var focusedWireMesh = new MeshGeometry3D();
                foreach (VisualizerSubClusterSphereDto sphere in paletteGroup)
                {
                    if (!bucketsByKey.TryGetValue(sphere.ParentBucketKey, out VisualizerLayoutBucketDto? parent) ||
                        !double.IsFinite(sphere.Radius) || sphere.Radius <= 0.0 ||
                        !double.IsFinite(sphere.CenterX) || !double.IsFinite(sphere.CenterY) ||
                        !double.IsFinite(sphere.CenterZ))
                    {
                        continue;
                    }

                    Vector3 center = new Vector3(
                        (float)sphere.CenterX,
                        (float)sphere.CenterY,
                        (float)sphere.CenterZ);
                    Vector3 parentCenter = new Vector3(
                        (float)parent.CenterX,
                        (float)parent.CenterY,
                        (float)parent.CenterZ);
                    if (showOverlay) AppendBeam(mesh, parentCenter, center, 0.045f);
                    bool focused = string.Equals(sphere.FocusKey, FocusedSphereKey, StringComparison.Ordinal);
                    if (focused && showSpheres)
                    {
                        AppendSolidSphere(focusedSolidMesh, center, (float)sphere.Radius, segments: 12, rings: 8);
                        AppendWireSphere(focusedWireMesh, center, (float)sphere.Radius, segments: 12, longitudeRings: 4);
                        activeFocusedSphereCount++;
                    }
                    else if (showSpheres)
                    {
                        AppendSolidSphere(mesh, center, (float)sphere.Radius, segments: 12, rings: 8);
                    }
                    else
                    {
                        AppendWireSphere(mesh, center, (float)sphere.Radius, segments: 12, longitudeRings: 4);
                    }
                    activeSubClusterSphereCount++;
                }
                AddFrozenMeshBatch(layoutOverlayGroup, mesh, subClusterPalette[paletteGroup.Key], emissive: !showSpheres);
                AddFrozenMeshBatch(layoutOverlayGroup, focusedSolidMesh, subClusterPalette[paletteGroup.Key], emissive: false, alpha: 90);
                AddFrozenMeshBatch(layoutOverlayGroup, focusedWireMesh, subClusterPalette[paletteGroup.Key], emissive: true);
            }

            if (showOverlay)
            {
                var anchorMesh = new MeshGeometry3D();
                AppendCube(anchorMesh, anchor, 0.3f);
                AddFrozenMeshBatch(layoutOverlayGroup, anchorMesh, Color.FromRgb(250, 250, 250), emissive: true);
            }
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
            bool emissive = false,
            byte alpha = 255)
        {
            if (mesh.Positions.Count == 0) return;
            mesh.Freeze();
            var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            brush.Freeze();
            Material material = emissive ? new EmissiveMaterial(brush) : new DiffuseMaterial(brush);
            material.Freeze();
            var model = new GeometryModel3D(mesh, material);
            model.Freeze();
            target.Children.Add(model);
        }

        /// <summary>Appends a filled sphere mesh (lat/long grid with outward normals) for solid sphere-first rendering (S1).</summary>
        private static void AppendSolidSphere(
            MeshGeometry3D mesh,
            Vector3 center,
            float radius,
            int segments = 20,
            int rings = 12)
        {
            int firstIndex = mesh.Positions.Count;
            for (int ring = 0; ring <= rings; ring++)
            {
                float latitude = -MathF.PI / 2f + ring * MathF.PI / rings;
                for (int segment = 0; segment <= segments; segment++)
                {
                    float longitude = segment * MathF.Tau / segments;
                    Vector3 offset = SpherePoint(radius, latitude, longitude);
                    Vector3 point = center + offset;
                    mesh.Positions.Add(new Point3D(point.X, point.Y, point.Z));
                    Vector3 normal = offset.LengthSquared() > 1e-12f ? Vector3.Normalize(offset) : Vector3.UnitY;
                    mesh.Normals.Add(new Vector3D(normal.X, normal.Y, normal.Z));
                }
            }

            int stride = segments + 1;
            for (int ring = 0; ring < rings; ring++)
            {
                for (int segment = 0; segment < segments; segment++)
                {
                    int bottomLeft = firstIndex + ring * stride + segment;
                    int bottomRight = bottomLeft + 1;
                    int topLeft = bottomLeft + stride;
                    int topRight = topLeft + 1;
                    mesh.TriangleIndices.Add(bottomLeft);
                    mesh.TriangleIndices.Add(topLeft);
                    mesh.TriangleIndices.Add(bottomRight);
                    mesh.TriangleIndices.Add(bottomRight);
                    mesh.TriangleIndices.Add(topLeft);
                    mesh.TriangleIndices.Add(topRight);
                }
            }
        }

        private static void AppendWireSphere(
            MeshGeometry3D mesh,
            Vector3 center,
            float radius,
            int segments = 24,
            int longitudeRings = 8)
        {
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

        /// <summary>Frames all visible nodes and active virtual spheres inside the camera frustum.</summary>
        public void FrameAll()
        {
            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            GetFramingBounds(out Vector3 center, out float radius);
            Vector3 scaledCenter = center * scale;
            float dist = MathF.Max(radius * scale * CameraFramingDistanceFactor, 12.0f);
            const float targetYaw = MathF.PI * 1.2f;
            const float targetPitch = -0.25f;
            Vector3 targetPosition = scaledCenter - GetLookVector(targetYaw, targetPitch) * dist;
            StartCameraTransition(targetPosition, targetYaw, targetPitch);
        }

        /// <summary>Immediately resets the camera pose to the standard framed orientation.</summary>
        public void ResetCameraPose()
        {
            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            GetFramingBounds(out Vector3 center, out float radius);
            Vector3 scaledCenter = center * scale;
            float dist = MathF.Max(radius * scale * CameraFramingDistanceFactor, 12.0f);
            camYaw = MathF.PI * 1.2f;
            camPitch = -0.25f;
            camPos = scaledCenter - GetLookVector() * dist;
            cameraTransitionTargetPosition = camPos;
            cameraTransitionTargetYaw = camYaw;
            cameraTransitionTargetPitch = camPitch;
            cameraTransitionActive = false;
            SyncCameraVisual();
            labelOverlay.InvalidateVisual();
        }

        private void GetFramingBounds(out Vector3 center, out float radius)
        {
            Vector3 min = new(float.MaxValue);
            Vector3 max = new(float.MinValue);
            bool hasBounds = false;

            void Include(Vector3 point, float extent)
            {
                Vector3 pad = new(extent);
                min = Vector3.Min(min, point - pad);
                max = Vector3.Max(max, point + pad);
                hasBounds = true;
            }

            foreach (var n in currentNodes)
            {
                Include(new Vector3((float)n.X, (float)n.Y, (float)n.Z), 0f);
            }

            if (HierarchyScene)
            {
                if (ShowPrimarySpheres && LayoutSource is not null)
                {
                    foreach (VisualizerLayoutBucketDto bucket in GetHierarchyPrimaryBuckets())
                    {
                        if (!IsValidLayoutSphere(bucket)) continue;
                        Include(
                            new Vector3((float)bucket.CenterX, (float)bucket.CenterY, (float)bucket.CenterZ),
                            (float)bucket.Radius);
                    }
                }

                foreach (VisualizerSubClusterSphereDto sphere in GetRenderableSubClusterSpheres())
                {
                    if (!double.IsFinite(sphere.Radius) || sphere.Radius <= 0.0 ||
                        !double.IsFinite(sphere.CenterX) || !double.IsFinite(sphere.CenterY) ||
                        !double.IsFinite(sphere.CenterZ))
                    {
                        continue;
                    }

                    Include(
                        new Vector3((float)sphere.CenterX, (float)sphere.CenterY, (float)sphere.CenterZ),
                        (float)sphere.Radius);
                }
            }
            else if (ShowLayoutOverlay || ShowClusterSpheres)
            {
                var activeBucketKeys = currentNodes
                    .Where(node => !string.IsNullOrWhiteSpace(node.LayoutBucketKey))
                    .Select(node => node.LayoutBucketKey)
                    .ToHashSet(StringComparer.Ordinal);
                bool focusedSingleBucket = activeBucketKeys.Count == 1;

                // S2 framing: bounds extend to the focused sphere (plus its parent bucket
                // when a sub-cluster is focused) unioned with any revealed node bounds.
                string? focusedKey = FocusedSphereKey;
                string? focusedParentBucket = focusedKey is null
                    ? null
                    : GetRenderableSubClusterSpheres()
                        .FirstOrDefault(sphere => string.Equals(sphere.FocusKey, focusedKey, StringComparison.Ordinal))
                        ?.ParentBucketKey;

                if (LayoutSource is not null)
                {
                    foreach (VisualizerLayoutBucketDto bucket in LayoutSource.Buckets)
                    {
                        if (!double.IsFinite(bucket.Radius) || bucket.Radius <= 0.0 ||
                            !double.IsFinite(bucket.CenterX) || !double.IsFinite(bucket.CenterY) ||
                            !double.IsFinite(bucket.CenterZ))
                        {
                            continue;
                        }

                        bool includeBucket = focusedKey is not null
                            ? string.Equals(bucket.Key, focusedKey, StringComparison.Ordinal) ||
                              string.Equals(bucket.Key, focusedParentBucket, StringComparison.Ordinal)
                            : !focusedSingleBucket || activeBucketKeys.Contains(bucket.Key);
                        if (!includeBucket) continue;

                        Include(
                            new Vector3((float)bucket.CenterX, (float)bucket.CenterY, (float)bucket.CenterZ),
                            (float)bucket.Radius);
                    }
                }

                foreach (VisualizerSubClusterSphereDto sphere in GetRenderableSubClusterSpheres())
                {
                    if (!double.IsFinite(sphere.Radius) || sphere.Radius <= 0.0 ||
                        !double.IsFinite(sphere.CenterX) || !double.IsFinite(sphere.CenterY) ||
                        !double.IsFinite(sphere.CenterZ))
                    {
                        continue;
                    }

                    bool includeSphere = focusedKey is not null
                        ? string.Equals(sphere.FocusKey, focusedKey, StringComparison.Ordinal) ||
                          string.Equals(sphere.ParentBucketKey, focusedKey, StringComparison.Ordinal)
                        : !focusedSingleBucket || activeBucketKeys.Contains(sphere.ParentBucketKey);
                    if (!includeSphere) continue;

                    Include(
                        new Vector3((float)sphere.CenterX, (float)sphere.CenterY, (float)sphere.CenterZ),
                        (float)sphere.Radius);
                }
            }

            if (!hasBounds)
            {
                center = graphCenter;
                radius = graphRadius;
                return;
            }

            center = (min + max) * 0.5f;
            radius = MathF.Max(Vector3.Distance(min, max) * 0.5f, 6.0f);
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
            Vector3 targetPosition = target - GetLookVector() * standoff;
            StartCameraTransition(targetPosition, camYaw, camPitch);
        }

        private void StartCameraTransition(Vector3 targetPosition, float targetYaw, float targetPitch)
        {
            cameraTransitionStartPosition = camPos;
            cameraTransitionTargetPosition = targetPosition;
            cameraTransitionStartYaw = camYaw;
            cameraTransitionTargetYaw = camYaw + MathF.IEEERemainder(targetYaw - camYaw, MathF.Tau);
            cameraTransitionStartPitch = camPitch;
            cameraTransitionTargetPitch = Math.Clamp(targetPitch, -1.48f, 1.48f);
            cameraTransitionElapsed = 0.0;
            cameraTransitionDuration = DefaultCameraTransitionDurationSeconds;
            cameraTransitionActive = Vector3.DistanceSquared(cameraTransitionStartPosition, cameraTransitionTargetPosition) > 1e-6f ||
                                     MathF.Abs(cameraTransitionTargetYaw - cameraTransitionStartYaw) > 1e-5f ||
                                     MathF.Abs(cameraTransitionTargetPitch - cameraTransitionStartPitch) > 1e-5f;
            if (!cameraTransitionActive)
            {
                SyncCameraVisual();
            }
        }

        private bool UpdateCameraTransition(double elapsedSeconds)
        {
            if (!cameraTransitionActive || !double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0)
            {
                return false;
            }

            cameraTransitionElapsed = Math.Min(cameraTransitionElapsed + elapsedSeconds, cameraTransitionDuration);
            float progress = (float)(cameraTransitionElapsed / cameraTransitionDuration);
            float easedProgress = progress * progress * (3.0f - 2.0f * progress);
            camPos = Vector3.Lerp(cameraTransitionStartPosition, cameraTransitionTargetPosition, easedProgress);
            camYaw = cameraTransitionStartYaw +
                     (cameraTransitionTargetYaw - cameraTransitionStartYaw) * easedProgress;
            camPitch = cameraTransitionStartPitch +
                       (cameraTransitionTargetPitch - cameraTransitionStartPitch) * easedProgress;
            if (progress >= 1.0f)
            {
                camPos = cameraTransitionTargetPosition;
                camYaw = cameraTransitionTargetYaw;
                camPitch = cameraTransitionTargetPitch;
                cameraTransitionActive = false;
            }
            return true;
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
            return GetLookVector(camYaw, camPitch);
        }

        private static Vector3 GetLookVector(float yaw, float pitch)
        {
            float cosP = MathF.Cos(pitch);
            return Vector3.Normalize(new Vector3(
                MathF.Sin(yaw) * cosP,
                MathF.Sin(pitch),
                MathF.Cos(yaw) * cosP));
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
            VisualizerNodeDto? hitNode = FindClosestHitNode(screenPt, out float nodeDistance);
            VisualizerLinkDto? hitLink = FindClosestHitLink(screenPt, out float linkDistance);
            string? hitSubClusterKey = FindClosestHitSubClusterSphere(screenPt, out float subClusterDistance);
            string? hitBucketKey = FindClosestHitLayoutBucket(screenPt, out float bucketDistance);

            float closestDistance = float.MaxValue;
            if (hitNode is not null && nodeDistance < closestDistance) closestDistance = nodeDistance;
            if (hitLink is not null && linkDistance < closestDistance) closestDistance = linkDistance;
            if (hitSubClusterKey is not null && subClusterDistance < closestDistance) closestDistance = subClusterDistance;
            if (hitBucketKey is not null && bucketDistance < closestDistance) closestDistance = bucketDistance;

            if (hitNode is not null && nodeDistance == closestDistance)
            {
                if (SelectNodeCommand?.CanExecute(hitNode) == true)
                {
                    SelectNodeCommand.Execute(hitNode);
                }
                return;
            }

            if (hitLink is not null && linkDistance == closestDistance)
            {
                if (SelectLinkCommand?.CanExecute(hitLink) == true)
                {
                    SelectLinkCommand.Execute(hitLink);
                }
                return;
            }

            string? hitFocusKey = hitSubClusterKey is not null && subClusterDistance == closestDistance
                ? hitSubClusterKey
                : hitBucketKey;
            if (hitFocusKey is not null && FocusClusterCommand?.CanExecute(hitFocusKey) == true)
            {
                FocusClusterCommand.Execute(hitFocusKey);
                return;
            }

            if (SelectNodeCommand?.CanExecute(null) == true)
            {
                SelectNodeCommand.Execute(null);
            }
        }

        private string? FindClosestHitLayoutBucket(Point screenPt, out float closestHit)
        {
            closestHit = float.MaxValue;
            if ((HierarchyScene && !ShowPrimarySpheres) ||
                (!ShowLayoutOverlay && !ShowClusterSpheres) || LayoutSource is null ||
                !TryBuildPickRay(screenPt, out Vector3 rayOrigin, out Vector3 rayDir))
            {
                return null;
            }

            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            string? closestBucketKey = null;
            IEnumerable<VisualizerLayoutBucketDto> buckets = HierarchyScene
                ? GetHierarchyPrimaryBuckets()
                : LayoutSource.Buckets;
            foreach (VisualizerLayoutBucketDto bucket in buckets)
            {
                if (!double.IsFinite(bucket.Radius) || bucket.Radius <= 0.0 ||
                    !double.IsFinite(bucket.CenterX) || !double.IsFinite(bucket.CenterY) ||
                    !double.IsFinite(bucket.CenterZ))
                {
                    continue;
                }

                Vector3 center = new Vector3(
                    (float)bucket.CenterX,
                    (float)bucket.CenterY,
                    (float)bucket.CenterZ) * scale;
                float radius = (float)bucket.Radius * scale;
                if (RayIntersectsSphere(rayOrigin, rayDir, center, radius, out float distance) && distance < closestHit)
                {
                    closestHit = distance;
                    closestBucketKey = bucket.Key;
                }
            }
            return closestBucketKey;
        }

        private string? FindClosestHitSubClusterSphere(Point screenPt, out float closestHit)
        {
            closestHit = float.MaxValue;
            if ((!ShowLayoutOverlay && !ShowClusterSpheres) || SubClusterSpheresSource is null ||
                !TryBuildPickRay(screenPt, out Vector3 rayOrigin, out Vector3 rayDir))
            {
                return null;
            }

            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            string? closestFocusKey = null;
            foreach (VisualizerSubClusterSphereDto sphere in GetRenderableSubClusterSpheres())
            {
                if (!double.IsFinite(sphere.Radius) || sphere.Radius <= 0.0 ||
                    !double.IsFinite(sphere.CenterX) || !double.IsFinite(sphere.CenterY) ||
                    !double.IsFinite(sphere.CenterZ))
                {
                    continue;
                }

                Vector3 center = new Vector3(
                    (float)sphere.CenterX,
                    (float)sphere.CenterY,
                    (float)sphere.CenterZ) * scale;
                float radius = (float)sphere.Radius * scale;
                if (RayIntersectsSphere(rayOrigin, rayDir, center, radius, out float distance) && distance < closestHit)
                {
                    closestHit = distance;
                    closestFocusKey = sphere.FocusKey;
                }
            }
            return closestFocusKey;
        }

        private IEnumerable<VisualizerLayoutBucketDto> GetHierarchyPrimaryBuckets() =>
            PrimaryBucketsSource ?? (IEnumerable<VisualizerLayoutBucketDto>?)LayoutSource?.Buckets
            ?? Array.Empty<VisualizerLayoutBucketDto>();

        private IEnumerable<VisualizerSubClusterSphereDto> GetRenderableSubClusterSpheres()
        {
            if (SubClusterSpheresSource is null || LayoutSource is null)
            {
                return Array.Empty<VisualizerSubClusterSphereDto>();
            }

            int primarySphereCount = HierarchyScene
                ? (ShowPrimarySpheres ? GetHierarchyPrimaryBuckets().Count(IsValidLayoutSphere) : 0)
                : LayoutSource.Buckets.Count(IsValidLayoutSphere);
            int remainingSphereCount = Math.Max(0, MaximumClusterSpheres - primarySphereCount);
            return SubClusterSpheresSource.Take(remainingSphereCount);
        }

        private static bool IsValidLayoutSphere(VisualizerLayoutBucketDto bucket) =>
            double.IsFinite(bucket.Radius) && bucket.Radius > 0.0 &&
            double.IsFinite(bucket.CenterX) && double.IsFinite(bucket.CenterY) &&
            double.IsFinite(bucket.CenterZ);

        /// <summary>STA test seam that sends a screen-point pick through the regular node/link/bucket raycast path.</summary>
        internal void PerformPickForTest(Point screenPt) => PerformRaycastPick(screenPt);

        /// <summary>Projects a sub-cluster sphere center to screen coordinates for deterministic STA picking tests.</summary>
        internal bool TryProjectSubClusterSphereForTest(string focusKey, out Point screenPoint)
        {
            VisualizerSubClusterSphereDto? sphere = SubClusterSpheresSource?.FirstOrDefault(candidate =>
                string.Equals(candidate.FocusKey, focusKey, StringComparison.Ordinal));
            if (sphere is null)
            {
                screenPoint = default;
                return false;
            }
            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            return TryProjectToScreen(new Vector3(
                (float)sphere.CenterX * scale,
                (float)sphere.CenterY * scale,
                (float)sphere.CenterZ * scale), out screenPoint, out _);
        }

        private VisualizerNodeDto? FindClosestHitNode(Point screenPt) => FindClosestHitNode(screenPt, out _);

        private VisualizerNodeDto? FindClosestHitNode(Point screenPt, out float bestT)
        {
            bestT = float.MaxValue;
            if (!TryBuildPickRay(screenPt, out Vector3 rayOrigin, out Vector3 rayDir))
            {
                return null;
            }

            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            VisualizerNodeDto? best = null;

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

        private VisualizerLinkDto? FindClosestHitLink(Point screenPt, out float bestDepth)
        {
            bestDepth = float.MaxValue;
            if (!TryBuildPickRay(screenPt, out Vector3 rayOrigin, out Vector3 rayDir))
            {
                return null;
            }

            float scale = (float)Math.Clamp(MeshScale, 0.1, 5.0);
            VisualizerLinkDto? best = null;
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
        private static readonly Pen TrustedMacroHubBorder;
        private static readonly Pen UntrustedMacroHubBorder;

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

                var trustedHub = new Pen(new SolidColorBrush(Color.FromRgb(56, 189, 248)), 1.4);
                trustedHub.Freeze();
                TrustedMacroHubBorder = trustedHub;

                var untrustedHub = new Pen(new SolidColorBrush(Color.FromRgb(251, 191, 36)), 1.4);
                untrustedHub.Freeze();
                UntrustedMacroHubBorder = untrustedHub;
            }

            private readonly Graph3DControl owner;

            public LabelOverlayElement(Graph3DControl owner)
            {
                this.owner = owner;
            }

            protected override void OnRender(DrawingContext dc)
            {
                base.OnRender(dc);
                owner.lastRenderedMacroHubBadgeCount = 0;
                owner.lastRenderedSubClusterLabelCount = 0;
                bool hasMacroHubs = owner.ShowSphereLabels &&
                                    (owner.ShowLayoutOverlay || owner.ShowClusterSpheres) &&
                                    (!owner.HierarchyScene || owner.ShowPrimarySpheres) &&
                                    (owner.MacroHubBadgesSource?.Any() ?? false);
                bool hasSubClusterLabels = owner.ShowSphereLabels &&
                                           (owner.ShowLayoutOverlay || owner.ShowClusterSpheres) &&
                                           (owner.SubClusterSpheresSource?.Any() ?? false);
                if ((!owner.ShowLabels || owner.currentNodes.Count == 0) && !hasMacroHubs && !hasSubClusterLabels) return;

                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                float scale = (float)Math.Clamp(owner.MeshScale, 0.1, 5.0);
                var placed = new List<Rect>();

                if (owner.ShowLabels && owner.currentNodes.Count > 0)
                {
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

                if (hasMacroHubs) _ = DrawMacroHubBadges(dc, dpi, placed);
                if (hasSubClusterLabels) _ = DrawSubClusterSphereLabels(dc, dpi, placed);
            }

            internal int DrawMacroHubBadgesForTest(DrawingContext drawingContext)
            {
                owner.lastRenderedMacroHubBadgeCount = 0;
                return DrawMacroHubBadges(
                    drawingContext,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip,
                    new List<Rect>());
            }

            internal int DrawSubClusterSphereLabelsForTest(DrawingContext drawingContext)
            {
                owner.lastRenderedSubClusterLabelCount = 0;
                return DrawSubClusterSphereLabels(
                    drawingContext,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip,
                    new List<Rect>());
            }

            private int DrawSubClusterSphereLabels(DrawingContext dc, double dpi, List<Rect> placed)
            {
                if (!owner.ShowSphereLabels ||
                    (!owner.ShowLayoutOverlay && !owner.ShowClusterSpheres) ||
                    owner.SubClusterSpheresSource is null) return 0;

                float scale = (float)Math.Clamp(owner.MeshScale, 0.1, 5.0);
                int drawn = 0;
                foreach (VisualizerSubClusterSphereDto sphere in owner.GetRenderableSubClusterSpheres())
                {
                    Vector3 center = new Vector3(
                        (float)sphere.CenterX,
                        (float)sphere.CenterY,
                        (float)sphere.CenterZ) * scale;
                    if (!owner.TryProjectToScreen(center, out Point point, out _)) continue;

                    string title = sphere.ClusterKey.Length > 30
                        ? sphere.ClusterKey[..27] + "..."
                        : sphere.ClusterKey;
                    string text = $"{title} ({sphere.NodeCount:N0})";
                    var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        BadgeTypeface, 10.0, Brushes.White, dpi);
                    var rect = new Rect(point.X - formatted.Width * 0.5 - 6, point.Y - formatted.Height - 10,
                        formatted.Width + 12, formatted.Height + 6);
                    if (rect.Left < 0 || rect.Top < 0 || rect.Right > ActualWidth || rect.Bottom > ActualHeight) continue;
                    if (placed.Any(existing => existing.IntersectsWith(rect))) continue;

                    placed.Add(rect);
                    dc.DrawRoundedRectangle(BadgeBg, NormalBorder, rect, 4, 4);
                    dc.DrawText(formatted, new Point(rect.X + 6, rect.Y + 3));
                    drawn++;
                }

                owner.lastRenderedSubClusterLabelCount = drawn;
                return drawn;
            }

            private int DrawMacroHubBadges(DrawingContext dc, double dpi, List<Rect> placed)
            {
                if (!owner.ShowSphereLabels ||
                    (owner.HierarchyScene && !owner.ShowPrimarySpheres) ||
                    (!owner.ShowLayoutOverlay && !owner.ShowClusterSpheres) ||
                    owner.MacroHubBadgesSource is null) return 0;

                float scale = (float)Math.Clamp(owner.MeshScale, 0.1, 5.0);
                int drawn = 0;
                foreach (VisualizerMacroHubBadgeDto hub in owner.MacroHubBadgesSource)
                {
                    Vector3 center = new Vector3(
                        (float)hub.CenterX,
                        (float)hub.CenterY,
                        (float)hub.CenterZ) * scale;
                    if (!owner.TryProjectToScreen(center, out Point point, out _)) continue;

                    string title = hub.BucketKey.Length > 34 ? hub.BucketKey[..31] + "..." : hub.BucketKey;
                    string stats = $"{hub.LoadedNodeCount:N0} loaded  ·  {hub.InterClusterLinkCount:N0} links";
                    var titleText = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        BadgeTypeface, 11.0, Brushes.White, dpi);
                    var statsText = new FormattedText(stats, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        BadgeTypeface, 9.5, Brushes.LightGray, dpi);
                    double width = Math.Max(titleText.Width, statsText.Width);
                    var rect = new Rect(point.X - width * 0.5 - 7, point.Y - titleText.Height - statsText.Height - 21,
                        width + 14, titleText.Height + statsText.Height + 12);
                    Rect? badgeRect = null;
                    double stepX = rect.Width + 6;
                    double stepY = rect.Height + 6;
                    foreach ((double OffsetX, double OffsetY) offset in new[]
                             {
                                 (0.0, 0.0), (stepX, 0.0), (-stepX, 0.0),
                                 (0.0, stepY), (0.0, -stepY), (stepX, stepY), (-stepX, stepY)
                             })
                    {
                        Rect candidate = new Rect(rect.X + offset.OffsetX, rect.Y + offset.OffsetY, rect.Width, rect.Height);
                        if (candidate.Left < 0 || candidate.Top < 0 ||
                            candidate.Right > ActualWidth || candidate.Bottom > ActualHeight ||
                            placed.Any(existing => existing.IntersectsWith(candidate)))
                        {
                            continue;
                        }
                        badgeRect = candidate;
                        break;
                    }
                    if (!badgeRect.HasValue) continue;

                    rect = badgeRect.Value;
                    placed.Add(rect);
                    dc.DrawRoundedRectangle(BadgeBg,
                        hub.IsTrusted ? TrustedMacroHubBorder : UntrustedMacroHubBorder,
                        rect, 5, 5);
                    dc.DrawText(titleText, new Point(rect.X + 7, rect.Y + 3));
                    dc.DrawText(statsText, new Point(rect.X + 7, rect.Y + titleText.Height + 4));
                    drawn++;
                }

                owner.lastRenderedMacroHubBadgeCount = drawn;
                return drawn;
            }
        }
    }
}
