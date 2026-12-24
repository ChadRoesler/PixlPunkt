using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PixlPunkt.Core.Animation;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.History;
using PixlPunkt.Core.Document.Layer;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Imaging;
using PixlPunkt.Core.Painting;
using PixlPunkt.Core.Palette;
using PixlPunkt.Core.Rendering;
using PixlPunkt.Core.Selection;
using PixlPunkt.Core.Structs;
using PixlPunkt.Core.Symmetry;
using PixlPunkt.Core.Tools;
using PixlPunkt.Core.Viewport;
using PixlPunkt.UI.Helpers;
using PixlPunkt.UI.Rendering;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using Windows.Foundation;
#if HAS_UNO
using Uno.WinUI.Graphics2DSK;
#endif
using Windows.Graphics;
using Windows.UI;
using PixlPunkt.Core.Platform;
using Microsoft.UI.Dispatching;

namespace PixlPunkt.UI.CanvasHost
{
    /// <summary>
    /// Hosts an SKCanvasElement for rendering and interacting with a pixel-art document.
    /// Uses Uno's direct Skia integration for hardware-accelerated rendering.
    /// 
    /// This is the core partial class containing:
    /// - Fields and properties
    /// - Construction and initialization
    /// - Document hooks and composition
    /// - Tool state binding and synchronization
    /// - Shared utility methods used by other partials
    /// 
    /// Other functionality is split into partial classes:
    /// - CanvasViewHost.Rendering.cs: Draw methods, grids, background
    /// - CanvasViewHost.Input.cs: Pointer events, wheel, keyboard
    /// - CanvasViewHost.Painting.cs: Stroke painting, commit, painters
    /// - CanvasViewHost.Shapes.cs: Shape tools, preview, modifiers
    /// - CanvasViewHost.BrushOverlay.cs: Cursor overlay, snapshot
    /// - CanvasViewHost.Viewport.cs: Zoom, pan, fit, viewport tracking
    /// - CanvasViewHost.Selection.cs: Selection tools, transforms, ants
    /// - CanvasViewHost.History.cs: Undo/redo, lift/commit
    /// </summary>
    public sealed partial class CanvasViewHost : UserControl
    {
        // ════════════════════════════════════════════════════════════════════
        // CONSTANTS
        // ════════════════════════════════════════════════════════════════════

        private const int MinBrushSize = 1;
        private const int MaxBrushSize = 64;
        private const double ZoomInFactor = 1.1;
        private const double ZoomOutFactor = 0.9;
        private const double MinZoomScale = 0.1;
        private const double MaxZoomScale = 64.0;
        private readonly PatternBackgroundService _patternService = new() { StripeBandDip = 4f, RepeatCycles = 16 };


        // ════════════════════════════════════════════════════════════════════
        // EVENTS
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Fired when a new frame of pixels is ready after a change. BGRA byte array, width, height.
        /// Useful for previews or external recording.
        /// </summary>
        public event Action<byte[], int, int>? FrameReady;

        /// <summary>
        /// Fired when the brush overlay position or size changes (for custom cursor previews).
        /// </summary>
        public event Action<Vector2, float>? BrushOverlayChanged;

        /// <summary>
        /// Fired for live FG sampling via dropper.
        /// </summary>
        public event Action<uint>? ForegroundSampledLive;

        /// <summary>
        /// Fired for live BG sampling via dropper.
        /// </summary>
        public event Action<uint>? BackgroundSampledLive;

        // ════════════════════════════════════════════════════════════════════
        // PROPERTIES
        // ════════════════════════════════════════════════════════════════════

        /// <summary>Gets the canvas document being edited.</summary>
        public CanvasDocument Document { get; }

        /// <summary>Gets the current brush opacity (0-255).</summary>
        public byte BrushOpacity => _brushOpacity;

        /// <summary>Current brush overlay snapshot (for preview/minimap).</summary>
        public BrushOverlaySnapshot CurrentBrushOverlay => _currentBrushOverlay;

        public uint ForegroundColor => _fg;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - SKCANVASELEMENT INSTANCES (Uno platforms)
        // ════════════════════════════════════════════════════════════════════

#if HAS_UNO
        /// <summary>Main canvas element using SKCanvasElement for hardware-accelerated rendering.</summary>
        private MainCanvasElement? _mainCanvasElement;

        /// <summary>Horizontal ruler element.</summary>
        private HorizontalRulerElement? _horizontalRulerElement;

        /// <summary>Vertical ruler element.</summary>
        private VerticalRulerElement? _verticalRulerElement;
#endif

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - SKXAMLCANVAS INSTANCES (WinAppSdk fallback)
        // ════════════════════════════════════════════════════════════════════

        /// <summary>Main canvas using SKXamlCanvas (WinAppSdk fallback).</summary>
        private SKXamlCanvas? _mainCanvasXaml;

        /// <summary>Horizontal ruler using SKXamlCanvas (WinAppSdk fallback).</summary>
        private SKXamlCanvas? _horizontalRulerXaml;

        /// <summary>Vertical ruler using SKXamlCanvas (WinAppSdk fallback).</summary>
        private SKXamlCanvas? _verticalRulerXaml;

        // ════════════════════════════════════════════════════════════════════
        // CANVAS ABSTRACTION HELPERS
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Helper to get the main canvas as a FrameworkElement for shared operations.
        /// </summary>
        private FrameworkElement _mainCanvas =>
#if HAS_UNO
            _mainCanvasElement ?? (FrameworkElement?)_mainCanvasXaml ?? throw new InvalidOperationException("Canvas not initialized");
#else
            _mainCanvasXaml ?? throw new InvalidOperationException("Canvas not initialized");
#endif

        /// <summary>
        /// Invalidates the main canvas.
        /// </summary>
        /// <summary>
        /// Non-destructive canvas flip (Ctrl+F horizontal, Ctrl+Shift+F vertical): pushes an undoable view-only item.
        /// </summary>
        public void ToggleViewFlip(bool horizontal)
        {
            var item = new ViewFlipItem(Document, horizontal);
            item.Redo();
            PushHistoryItem(item);
        }

        /// <summary>Resets the view rotation to 0 as an undoable step (no-op when already 0).</summary>
        public void ResetViewRotation()
        {
            var item = new ViewRotateItem(Document, Document.ViewRotationDeg, 0.0);
            if (!item.HasChange) return;
            item.Redo();
            PushHistoryItem(item);
        }

        /// <summary>
        /// Mirrors and rotates the canvas with a render transform (rulers only mirror along their
        /// own axis; they stay axis-aligned under rotation). The framework applies the same
        /// transform to pointer coordinates, so drawing, hit-testing and every tool stay
        /// consistent without touching the coordinate maths.
        /// </summary>
        private void ApplyViewTransform()
        {
            bool fh = Document.ViewFlipHorizontal, fv = Document.ViewFlipVertical;
            double rot = Document.ViewRotationDeg;
            // While a rotate drag is in progress the transform stays attached even when the
            // angle snaps through exactly 0; dropping it for a frame flashes.
            bool dragging = _viewRotateActive;
            void Apply(FrameworkElement? el, bool x, bool y, double angle)
            {
                if (el == null) return;
                el.RenderTransformOrigin = new Point(0.5, 0.5);
                if (!x && !y && Math.Abs(angle) < 1e-9 && !dragging)
                {
                    el.RenderTransform = null;
                    _viewTransforms.Remove(el);
                    return;
                }
                // Persistent transform objects: updating their properties is committed by the
                // framework straight away, whereas swapping in a new group each pointer move can
                // sit unrendered until the next layout pass (seen as "jumps on release").
                if (!_viewTransforms.TryGetValue(el, out var t) || !ReferenceEquals(el.RenderTransform, t.group))
                {
                    var scale = new ScaleTransform();
                    var rotate = new RotateTransform();
                    var group = new TransformGroup();
                    group.Children.Add(scale);
                    group.Children.Add(rotate);
                    t = (group, scale, rotate);
                    _viewTransforms[el] = t;
                    el.RenderTransform = group;
                }
                t.scale.ScaleX = x ? -1 : 1;
                t.scale.ScaleY = y ? -1 : 1;
                t.rotate.Angle = angle;
                if (dragging) el.InvalidateArrange();
            }
#if HAS_UNO
            Apply(_mainCanvasElement, fh, fv, rot);
            Apply(_horizontalRulerElement, fh, false, 0);
            Apply(_verticalRulerElement, false, fv, 0);
#endif
            Apply(_mainCanvasXaml, fh, fv, rot);
            Apply(_horizontalRulerXaml, fh, false, 0);
            Apply(_verticalRulerXaml, false, fv, 0);
            UpdateCanvasOversize();
            UpdateCanvasClip();
            InvalidateMainCanvas();
            InvalidateRulers();
        }

        private Point _viewOversizeMargin;
        private readonly Dictionary<FrameworkElement, (TransformGroup group, ScaleTransform scale, RotateTransform rotate)> _viewTransforms = new();

        /// <summary>
        /// Removes the view transform, clip and oversize and unhooks their handlers. Called
        /// before the window closes so nothing transformed is left for the compositor to tear
        /// down (an access violation at exit appeared once the canvas carried a transform).
        /// </summary>
        public void ReleaseViewTransformForTeardown()
        {
            try
            {
                if (Document != null) Document.ViewTransformChanged -= ApplyViewTransform;
                CanvasContainer.SizeChanged -= OnCanvasContainerSizeChangedForClip;
                CanvasContainer.Clip = null;
                foreach (var el in new FrameworkElement?[] {
#if HAS_UNO
                    _mainCanvasElement, _horizontalRulerElement, _verticalRulerElement,
#endif
                    _mainCanvasXaml, _horizontalRulerXaml, _verticalRulerXaml })
                {
                    if (el == null) continue;
                    el.RenderTransform = null;
                    _viewTransforms.Remove(el);
                    el.Width = double.NaN; el.Height = double.NaN;
                    el.HorizontalAlignment = HorizontalAlignment.Stretch;
                    el.VerticalAlignment = VerticalAlignment.Stretch;
                }
                _viewOversizeMargin = default;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CanvasViewHost] View transform teardown: {ex.Message}");
            }
        }

        /// <summary>
        /// While rotated, the canvas element is enlarged to the container's diagonal (a square,
        /// centred) so its rotated footprint always covers the visible area: the viewport reads
        /// as infinite instead of showing the element's own corners. The document is shifted by
        /// the same margin so it does not move on screen, and the element shrinks back at 0.
        /// </summary>
        private void UpdateCanvasOversize()
        {
            double w = CanvasContainer.ActualWidth, h = CanvasContainer.ActualHeight;
            if (w <= 0 || h <= 0) return;

            Point margin = default;
            // Stay enlarged for the whole drag so snapping through 0 does not resize the element.
            bool rotated = Math.Abs(Document.ViewRotationDeg) > 1e-9 || _viewRotateActive;
            if (rotated)
            {
                double d = Math.Ceiling(Math.Sqrt(w * w + h * h));
                margin = new Point((d - w) / 2.0, (d - h) / 2.0);
                _mainCanvas.Width = d;
                _mainCanvas.Height = d;
                _mainCanvas.HorizontalAlignment = HorizontalAlignment.Center;
                _mainCanvas.VerticalAlignment = VerticalAlignment.Center;
            }
            else
            {
                _mainCanvas.Width = double.NaN;
                _mainCanvas.Height = double.NaN;
                _mainCanvas.HorizontalAlignment = HorizontalAlignment.Stretch;
                _mainCanvas.VerticalAlignment = VerticalAlignment.Stretch;
            }

            // Keep the document where it was on screen: the element's origin moved by the margin.
            double dx = margin.X - _viewOversizeMargin.X, dy = margin.Y - _viewOversizeMargin.Y;
            if (dx != 0 || dy != 0) _zoom.PanBy(dx, dy);
            _viewOversizeMargin = margin;
        }

        /// <summary>
        /// A rotated canvas element sticks out past its container, and a Grid does not clip its
        /// children, so the container is clipped to its own bounds while a view transform is
        /// active. Kept in sync with resizes; removed again when the view is untransformed.
        /// </summary>
        private void OnCanvasContainerSizeChangedForClip(object sender, SizeChangedEventArgs e)
        {
            UpdateCanvasOversize();
            UpdateCanvasClip();
        }

        private void UpdateCanvasClip()
        {
            // Clip whenever the element is transformed OR oversized: mid-drag the angle can snap
            // through exactly 0 while the element is still enlarged, and dropping the clip for
            // that frame paints the canvas over the toolbars.
            bool transformed = Document.ViewFlipHorizontal || Document.ViewFlipVertical
                || Math.Abs(Document.ViewRotationDeg) > 1e-9
                || _viewRotateActive
                || _viewOversizeMargin.X != 0 || _viewOversizeMargin.Y != 0;
            if (!transformed)
            {
                CanvasContainer.Clip = null;
                return;
            }
            CanvasContainer.Clip = new RectangleGeometry
            {
                Rect = new Rect(0, 0, Math.Max(0, CanvasContainer.ActualWidth), Math.Max(0, CanvasContainer.ActualHeight))
            };
        }

        private void InvalidateMainCanvas()
        {
#if HAS_UNO
            _mainCanvasElement?.Invalidate();
#endif
            _mainCanvasXaml?.Invalidate();
        }

        /// <summary>
        /// Invalidates the rulers.
        /// </summary>
        private void InvalidateRulers()
        {
#if HAS_UNO
            _horizontalRulerElement?.Invalidate();
            _verticalRulerElement?.Invalidate();
#endif
            _horizontalRulerXaml?.Invalidate();
            _verticalRulerXaml?.Invalidate();
        }

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - CORE SYSTEMS
        // ════════════════════════════════════════════════════════════════════

        private readonly ZoomController _zoom = new();
        private StrokeEngine _stroke;
        private PixelSurface? _composite;

        /// <summary>
        /// Symmetry service for live stroke mirroring.
        /// </summary>
        private SymmetryService? _symmetryService;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - EXTERNAL STATE BINDINGS
        // ════════════════════════════════════════════════════════════════════

        private ToolState? _toolState;
        private PaletteService? _palette;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - RENDERING (SKIASHARP)
        // ════════════════════════════════════════════════════════════════════

        private bool _showPixelGrid = false;
        private bool _showTileGrid = true;
        private bool _showTileAnimationMappings = false;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - PAINTING STATE
        // ════════════════════════════════════════════════════════════════════

        private bool _isPainting;
        private uint _fg = 0xFFFF0000;
        private uint _bgColor = 0x00000000;
        private int _brushSize = 1;
        private byte _brushOpacity = 255;
        private byte _brushDensity = 255;
        private bool _hasLastDocPos;
        private int _lastDocX, _lastDocY;
        private bool _pendingStrokeFromOutside;
        private IStrokePainter? _activePainter;

        // Shift-line mode: hold shift after clicking to draw straight lines from origin
        private int _shiftLineOriginX;
        private int _shiftLineOriginY;
        private bool _shiftLineActive;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - NAVIGATION STATE
        // ════════════════════════════════════════════════════════════════════

        private bool _spacePan = false;
        private bool _initialFitDone = false;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - CURSOR OVERLAY
        // ════════════════════════════════════════════════════════════════════

        private bool _hoverValid;
        private int _hoverX, _hoverY;
        private BrushOverlaySnapshot _currentBrushOverlay = BrushOverlaySnapshot.Empty;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - EXTERNAL DROPPER MODE (for color picker windows)
        // ════════════════════════════════════════════════════════════════════

        private bool _externalDropperActive = false;
        private Action<uint>? _externalDropperCallback;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - SHAPE TOOL STATE
        // ════════════════════════════════════════════════════════════════════

        private bool _shapeDrag;
        private bool _shapeIsEllipse;
        private bool _shapeFilled;
        private int _sx, _sy, _ex, _ey;
        private bool _shapeShowStartPoint;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - FILL TOOL STATE
        // ════════════════════════════════════════════════════════════════════

        private bool _fillContiguous = true;
        private int _fillTolerance = 0;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - SELECTION STATE
        // ════════════════════════════════════════════════════════════════════

        /// <summary>The document's selection mask (see <see cref="CanvasDocument.Selection"/>).</summary>
        private SelectionRegion _selRegion => Document.Selection;
        private bool _selPushToTool;
        private bool _selApplyFromTool;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - STAGE (CAMERA) INTERACTION
        // ════════════════════════════════════════════════════════════════════

        private bool _stageSelected;
        private bool _stageDragging;
        private bool _stageResizing;
        private int _stageResizeCorner;
        private int _stageDragStartX, _stageDragStartY;
        private int _stageDragStartW, _stageDragStartH;
        private int _stageDragPointerStartX, _stageDragPointerStartY;
        private Animation.AnimationMode _animationMode = Animation.AnimationMode.Tile;
        private bool _stagePendingEdits;
        private int _stagePendingEditsFrame;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - REFERENCE LAYER INTERACTION
        // ════════════════════════════════════════════════════════════════════

        private ReferenceLayer? _selectedReferenceLayer;
        private bool _refLayerDragging;
        private bool _refLayerResizing;
        private int _refLayerResizeCorner;
        private float _refLayerDragStartX, _refLayerDragStartY;
        private float _refLayerDragStartScale;
        private float _refLayerDragPointerStartX, _refLayerDragPointerStartY;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - SUB-ROUTINE INTERACTION
        // ════════════════════════════════════════════════════════════════════

        private AnimationSubRoutine? _selectedSubRoutine;
        private bool _subRoutineDragging;
        private double _subRoutineDragStartX;
        private double _subRoutineDragStartY;
        private int _subRoutineDragPointerStartX;
        private int _subRoutineDragPointerStartY;
        private float _subRoutineEditProgress;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - CROSSFADE / COMPOSITE SCRATCH
        // ════════════════════════════════════════════════════════════════════

        private PixelSurface? _xfPrev;
        private readonly Stopwatch _xfSw = new();

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - INPUT CURSOR
        // ════════════════════════════════════════════════════════════════════

        private readonly InputCursor? _targetCursor;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - EXTERNAL MODIFICATION TRACKING
        // ════════════════════════════════════════════════════════════════════

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - LOCKED LAYER WARNING
        // ════════════════════════════════════════════════════════════════════

        private DispatcherTimer? _lockedLayerWarningTimer;

        // ════════════════════════════════════════════════════════════════════
        // FIELDS - SKIA RENDERING OPTIMIZATION
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Whether we're actively painting (mouse down + moving).
        /// Used to trigger more aggressive invalidation on Skia platforms.
        /// </summary>
        private bool _isActivePainting;

        /// <summary>
        /// Cached reference to DispatcherQueue for high-priority invalidation.
        /// </summary>
        private DispatcherQueue? _dispatcherQueue;

        // ════════════════════════════════════════════════════════════════════
        // CONSTRUCTION
        // ════════════════════════════════════════════════════════════════════
        /// <summary>
        /// Initializes a new instance of the <see cref="CanvasViewHost"/>.
        /// </summary>
        /// <param name="doc">The canvas document to display and edit.</param>
        public CanvasViewHost(CanvasDocument doc)
        {
            InitializeComponent();

            // Cache dispatcher queue for forced invalidation
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            Document = doc;

            // Use built-in Cross cursor for precise pixel targeting
            _targetCursor = InputSystemCursor.Create(InputSystemCursorShape.Cross);

            // Create and add SKCanvasElement instances
            InitializeCanvasElements();

            // Initialize view and selection bounds
            _zoom.SetDocSize(doc.PixelWidth, doc.PixelHeight);
            _selRegion.EnsureSize(doc.PixelWidth, doc.PixelHeight);

            // Initialize stroke engine (no longer needs history stack - uses unified history)
            _stroke = new StrokeEngine(doc.TargetSurface);
            ResetStrokeForActive();
            _stroke.SetForeground(_fg);

            // Document hooks
            Document.ActiveLayerChanged += () =>
            {
                ResetStrokeForActive();
                InvalidateMainCanvas();
                HistoryStateChanged?.Invoke(); // allow UI to refresh CanUndo/CanRedo
            };
            Document.BeforeStructureChanged += CaptureForCrossfade;
            Document.StructureChanged += OnDocChanged;
            Document.LayersChanged += OnDocChanged;
            Document.DocumentModified += OnExternalDocumentModified;
            Document.SelectionChanged += OnDocumentSelectionChanged;
            Document.FontChanged += InvalidateMainCanvas;
            HookViewTransform();

            // A floating selection is committed before the timeline moves off its frame; the
            // animation panels subscribe later than this, so this runs before frame pixels swap.
            _lastKnownAnimFrame = Document.CanvasAnimationState.CurrentFrameIndex;
            Document.CanvasAnimationState.CurrentFrameChanged += OnFrameChangedForSelection;

            EnsureComposite();

            // Canvas events & selection init
            WireCanvasEvents();
            InitSelection();
            InitRulers();
            RaiseFrame();

            // Cleanup when control is unloaded
            Unloaded += OnControlUnloaded;
            Loaded += OnControlLoaded;
        }

        /// <summary>
        /// Handles control unload to clean up resources like the render hook and timers.
        /// </summary>
        /// <summary>
        /// The host unloads whenever its tab is deselected, and unloading releases the view
        /// transform and its handlers (see <see cref="ReleaseViewTransformForTeardown"/>), so
        /// they must be hooked back up every time the host loads or live flips and rotation
        /// stop reaching the canvas after a tab switch.
        /// </summary>
        private void OnControlLoaded(object sender, RoutedEventArgs e) => HookViewTransform();

        private void HookViewTransform()
        {
            if (Document == null) return;
            Document.ViewTransformChanged -= ApplyViewTransform;
            Document.ViewTransformChanged += ApplyViewTransform;
            CanvasContainer.SizeChanged -= OnCanvasContainerSizeChangedForClip;
            CanvasContainer.SizeChanged += OnCanvasContainerSizeChangedForClip;
            ApplyViewTransform();
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            ReleaseViewTransformForTeardown();

            // Stop the continuous rendering hook and fallback timer to prevent memory leaks
            StopContinuousRendering();
            
            // Dispose transparency pattern paint
            _transparencyPaint?.Dispose();
            _transparencyPaint = null;
        }

        /// <summary>
        /// Creates and initializes the SKCanvasElement instances.
        /// SKCanvasElement provides hardware-accelerated rendering via direct Skia integration.
        /// On WinAppSDK, falls back to SKXamlCanvas.
        /// </summary>
        private void InitializeCanvasElements()
        {
#if HAS_UNO
            // On Uno platforms, verify SKCanvasElement support
            if (!SKCanvasElement.IsSupportedOnCurrentPlatform())
            {
                throw new PlatformNotSupportedException(
                    "SKCanvasElement is not supported on this platform. " +
                    "Ensure you are running on a Skia-rendered target (desktop, android with SkiaRenderer, etc.).");
            }

            // Create main canvas element using SKCanvasElement for hardware-accelerated rendering
            _mainCanvasElement = new MainCanvasElement();
            _mainCanvasElement.DrawCallback = RenderMainCanvas;
            CanvasContainer.Children.Add(_mainCanvasElement);

            // Create horizontal ruler element
            _horizontalRulerElement = new HorizontalRulerElement
            {
                DrawCallback = RenderHorizontalRuler
            };
            HorizontalRulerContainer.Children.Add(_horizontalRulerElement);

            // Create vertical ruler element
            _verticalRulerElement = new VerticalRulerElement
            {
                DrawCallback = RenderVerticalRuler
            };
            VerticalRulerContainer.Children.Add(_verticalRulerElement);
#else
            // On WinAppSDK, use SKXamlCanvas as fallback
            _mainCanvasXaml = new SKXamlCanvas();
            _mainCanvasXaml.PaintSurface += MainCanvasXaml_PaintSurface;
            CanvasContainer.Children.Add(_mainCanvasXaml);

            // Create horizontal ruler using SKXamlCanvas
            _horizontalRulerXaml = new SKXamlCanvas();
            _horizontalRulerXaml.PaintSurface += HorizontalRulerXaml_PaintSurface;
            HorizontalRulerContainer.Children.Add(_horizontalRulerXaml);

            // Create vertical ruler using SKXamlCanvas
            _verticalRulerXaml = new SKXamlCanvas();
            _verticalRulerXaml.PaintSurface += VerticalRulerXaml_PaintSurface;
            VerticalRulerContainer.Children.Add(_verticalRulerXaml);
#endif
        }

#if !HAS_UNO
        /// <summary>
        /// Paint surface handler for main canvas (WinAppSDK fallback).
        /// </summary>
        private void MainCanvasXaml_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
        {
            using var renderer = new SkiaCanvasRenderer(e.Surface.Canvas, e.Info.Width, e.Info.Height);
            RenderMainCanvas(renderer);
        }

        /// <summary>
        /// Paint surface handler for horizontal ruler (WinAppSDK fallback).
        /// </summary>
        private void HorizontalRulerXaml_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
        {
            RenderHorizontalRuler(e.Surface.Canvas, e.Info.Width, e.Info.Height);
        }

        /// <summary>
        /// Paint surface handler for vertical ruler (WinAppSDK fallback).
        /// </summary>
        private void VerticalRulerXaml_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
        {
            RenderVerticalRuler(e.Surface.Canvas, e.Info.Width, e.Info.Height);
        }
#endif

        /// <summary>
        /// Main canvas render callback - receives ICanvasRenderer from MainCanvasElement.
        /// Delegates to CanvasView_Draw in the Rendering partial class.
        /// </summary>
        private void RenderMainCanvas(ICanvasRenderer renderer)
        {
            CanvasView_Draw(renderer);
        }

        /// <summary>
        /// Horizontal ruler render callback.
        /// </summary>
        private void RenderHorizontalRuler(SKCanvas canvas, float width, float height)
        {
            using var renderer = new SkiaCanvasRenderer(canvas, width, height);
            HorizontalRuler_Draw(renderer);
        }

        /// <summary>
        /// Vertical ruler render callback.
        /// </summary>
        private void RenderVerticalRuler(SKCanvas canvas, float width, float height)
        {
            using var renderer = new SkiaCanvasRenderer(canvas, width, height);
            VerticalRuler_Draw(renderer);
        }

        public void UpdateTransparencyPatternForTheme(ElementTheme theme)
        {
            try
            {
                _patternService.ApplyTheme(theme);
                Rendering.TransparencyPatternShader.InvalidateAll();
                _transparencyPaint?.Dispose();
                _transparencyPaint = null;
                InvalidateMainCanvas();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to update transparency pattern theme: {ex.Message}");
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // SHARED UTILITY METHODS
        // ════════════════════════════════════════════════════════════════════

        private bool IsActiveLayerLocked
            => Document.ActiveLayer is RasterLayer rl && CanvasDocument.IsEffectivelyLocked(rl);

        private void ShowLockedLayerWarning()
        {
            if (LockedLayerWarning.IsOpen) return;

            LockedLayerWarning.IsOpen = true;

            _lockedLayerWarningTimer?.Stop();
            _lockedLayerWarningTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _lockedLayerWarningTimer.Tick += (_, __) =>
            {
                LockedLayerWarning.IsOpen = false;
                _lockedLayerWarningTimer.Stop();
            };
            _lockedLayerWarningTimer.Start();
        }

        private void LockedLayerWarning_Closed(InfoBar sender, InfoBarClosedEventArgs args)
        {
            _lockedLayerWarningTimer?.Stop();
        }

        private void EnsureComposite()
        {
            if (_composite != null &&
                _composite.Width == Document.Surface.Width &&
                _composite.Height == Document.Surface.Height)
                return;
            _composite = new PixelSurface(Document.Surface.Width, Document.Surface.Height);
        }

        private uint ReadCompositeBGRA(int x, int y)
        {
            var surf = _composite ?? Document.Surface;
            var w = surf.Width;
            var i = (y * w + x) * 4;
            var p = surf.Pixels;
            return (uint)(p[i] | (p[i + 1] << 8) | (p[i + 2] << 16) | (p[i + 3] << 24));
        }

        public void SetForeground(uint bgra)
        {
            _fg = bgra;
            _stroke.SetForeground(_fg);
            InvalidateMainCanvas();
        }

        public void ApplyBrush(BrushSettings s, uint fg)
        {
            _brushSize = s.Size;
            _stroke.SetBrushSize(_brushSize);
            _stroke.SetBrushShape(s.Shape);
            _brushOpacity = s.Opacity;
            _stroke.SetOpacity(_brushOpacity);
            _stroke.SetDensity(s.Density);
            _brushDensity = s.Density;
            uint merged = (fg & 0x00FFFFFFu) | ((uint)_brushOpacity << 24);
            SetForeground(merged);
            InvalidateMainCanvas();
        }

        public void AdjustBrushSize(int delta)
        {
            _brushSize = _brushSize + delta;
            _stroke.SetBrushSize(_brushSize);
        }

        public void SetBrushSize(int s)
        {
            _brushSize = Math.Clamp(s, MinBrushSize, MaxBrushSize);
            _stroke.SetBrushSize(_brushSize);
            InvalidateMainCanvas();
        }

        public void SetBrushOpacity(int a)
        {
            _brushOpacity = (byte)Math.Clamp(a, 0, 255);
            _stroke.SetOpacity(_brushOpacity);
            _fg = (_fg & 0x00FFFFFFu) | ((uint)_brushOpacity << 24);
            _stroke.SetForeground(_fg);
            InvalidateMainCanvas();
        }

        public void SetBrushShape(BrushShape shape)
        {
            _stroke.SetBrushShape(shape);
            InvalidateMainCanvas();
        }

        // ════════════════════════════════════════════════════════════════════
        // DOCUMENT HOOKS
        // ════════════════════════════════════════════════════════════════════

        private void OnDocChanged()
        {
            _xfSw.Restart();
            _selRegion.EnsureSize(Document.PixelWidth, Document.PixelHeight);
            UpdateActiveLayerPreview();
            UpdateViewport();
            InvalidateMainCanvas();
        }

        private void OnExternalDocumentModified()
        {
            // Skip if we're actively painting (we're the source of changes)
            if (_isPainting) return;

            // Refresh to pick up changes from external sources (e.g., TileFrameEditorCanvas)
            // This also handles mask editing mode toggling which fires StructureChanged
            InvalidateMainCanvas();
            RaiseFrame();
        }

        private void CaptureForCrossfade()
        {
            EnsureComposite();
            Document.CompositeTo(_composite!);

            // Recreate _xfPrev if dimensions changed or it doesn't exist
            if (_xfPrev == null ||
                _xfPrev.Width != _composite!.Width ||
                _xfPrev.Height != _composite!.Height)
            {
                _xfPrev = new PixelSurface(_composite!.Width, _composite!.Height);
            }

            Buffer.BlockCopy(_composite!.Pixels, 0, _xfPrev.Pixels, 0, _xfPrev.Pixels.Length);
        }

        // ════════════════════════════════════════════════════════════════════
        // STROKE / TOOLSTATE SYNCHRONIZATION
        // ════════════════════════════════════════════════════════════════════

        private void ResetStrokeForActive()
        {
            var target = Document.TargetSurface;
            _stroke = new StrokeEngine(target);
            _stroke.SetForeground(_fg);
            _stroke.SetBrushSize(_brushSize);
            _stroke.SetOpacity(_brushOpacity);
            _stroke.SetDensity(_brushDensity);
            _stroke.SetBrushShape(_toolState?.Brush.Shape ?? BrushShape.Square);
            _stroke.SetSymmetryService(_symmetryService);
        }

        private void SyncBrushPreviewFromToolSettings()
        {
            var strokeSettings = GetStrokeSettingsForCurrentTool();
            if (strokeSettings != null)
            {
                _brushSize = strokeSettings.Size;
                _brushDensity = strokeSettings is IDensitySettings ds ? ds.Density : (byte)255;
                _brushOpacity = strokeSettings is IOpacitySettings os ? os.Opacity : (byte)255;
                _stroke.SetBrushSize(strokeSettings.Size);
                _stroke.SetBrushShape(strokeSettings.Shape);
                _stroke.SetDensity(_brushDensity);
                _stroke.SetOpacity(_brushOpacity);
                // Update _fg to include the tool's opacity
                _fg = (_fg & 0x00FFFFFFu) | ((uint)_brushOpacity << 24);
                _stroke.SetForeground(_fg);
            }
            else if (_toolState != null)
            {
                _brushSize = _toolState.Brush.Size;
                _brushDensity = _toolState.Brush.Density;
                _brushOpacity = _toolState.Brush.Opacity;
                _stroke.SetBrushSize(_toolState.Brush.Size);
                _stroke.SetBrushShape(_toolState.Brush.Shape);
                _stroke.SetDensity(_toolState.Brush.Density);
                _stroke.SetOpacity(_toolState.Brush.Opacity);
                // Update _fg to include the tool's opacity
                _fg = (_fg & 0x00FFFFFFu) | ((uint)_brushOpacity << 24);
                _stroke.SetForeground(_fg);
            }
            InvalidateMainCanvas();
        }

        // ════════════════════════════════════════════════════════════════════
        // TOOL STATE BINDING
        // ════════════════════════════════════════════════════════════════════

        public void BindToolState(ToolState toolState, PaletteService palette)
        {
            // Unhook old
            if (_toolState != null)
            {
                _toolState.BrushChanged -= OnBrushChanged;
                _toolState.ToolIdChanged -= OnToolChangedForPreview;
                _toolState.ActiveToolIdChanged -= OnEffectiveToolChangedForPreview;
                _toolState.ActiveToolIdChanged -= FontMetrics_OnActiveToolChanged;
                _toolState.OptionsChanged -= OnOptionsChanged;
                _toolState.SelectionTransformRequested -= OnSelectionTransformRequested;
                _toolState.SelectionCommitRequested -= OnSelectionCommitRequested;
                _toolState.SelectionCancelRequested -= OnSelectionCancelRequested;
                _toolState.SelectionFlipHorizontalRequested -= OnSelectionFlipHorizontalRequested;
                _toolState.SelectionFlipVerticalRequested -= OnSelectionFlipVerticalRequested;
                _toolState.Symmetry.Changed -= OnSymmetryChanged;
            }

            if (_palette != null)
            {
                _palette.ForegroundChanged -= OnFgChanged;
                _palette.BackgroundChanged -= OnBgChanged;
            }

            // Assign new state
            _toolState = toolState;
            _palette = palette;

            // Initialize symmetry service
            _symmetryService = new SymmetryService(_toolState.Symmetry);
            _stroke.SetSymmetryService(_symmetryService);

            // Seed local flags
            _shapeFilled = _toolState.Brush.Filled;
            _shapeIsEllipse = (_toolState.CurrentToolId == ToolIds.ShapeEllipse);

            // Wire up tool-specific callbacks BEFORE hooking events
            // This ensures callbacks are available when options are rendered
            _toolState.GradientFill.OpenCustomGradientEditorCallback = OpenGradientFillCustomEditor;

            // Hook new
            _toolState.BrushChanged += OnBrushChanged;
            _toolState.ToolIdChanged += OnToolChangedForPreview;
            _toolState.ActiveToolIdChanged += OnEffectiveToolChangedForPreview;
            _toolState.ActiveToolIdChanged += FontMetrics_OnActiveToolChanged;
            _toolState.OptionsChanged += OnOptionsChanged;
            _toolState.SelectionTransformRequested += OnSelectionTransformRequested;
            _toolState.SelectionCommitRequested += OnSelectionCommitRequested;
            _toolState.SelectionCancelRequested += OnSelectionCancelRequested;
            _toolState.SelectionFlipHorizontalRequested += OnSelectionFlipHorizontalRequested;
            _toolState.SelectionFlipVerticalRequested += OnSelectionFlipVerticalRequested;
            _toolState.Symmetry.Changed += OnSymmetryChanged;

            _palette.ForegroundChanged += OnFgChanged;
            _palette.BackgroundChanged += OnBgChanged;


            OnBgChanged(_palette.Background);

            ApplyBrush(_toolState.Brush, _palette.Foreground);

            // Initialize utility handlers
            InitUtilityHandlers();

            // Initialize tile handlers
            InitializeTileHandlers();

            // Initial sync of brush preview from current tool's settings
            SyncBrushPreviewFromToolSettings();

            // The selection reports to the Options bar through the subsystem, and this is where
            // the tool state arrives. InitSelection runs from the constructor, before any tool
            // state exists, and used to be the only place this was assigned: it assigned null,
            // and NotifyToolState did nothing for the life of the host.
            // The main window binds on every tab switch, so this also puts the bar on the
            // selection of the canvas that has just come to the front.
            // Binding is also this canvas coming to the front, so it takes the bar: there is one
            // Options bar for every open canvas and it is about one selection at a time.
            if (_selState != null)
            {
                _selState.ToolState = _toolState;
                _selState.BarOwner = this;
                _toolState.ClaimSelectionBar(this);
                _selState.NotifyToolState();
            }
        }

        /// <summary>
        /// True when the Options bar's selection controls are about this canvas: it is the one
        /// in front, or the one last pressed. See <see cref="ToolState.ClaimSelectionBar"/>.
        /// </summary>
        private bool OwnsSelectionBar => _toolState?.OwnsSelectionBar(this) ?? false;

        // The bar's buttons, heard by every open canvas and answered by the one the bar is about.
        // The methods they lead to are also called directly (shortcuts, menus, tool changes) and
        // stay unguarded: those callers have already chosen their canvas.
        private void OnSelectionCommitRequested() { if (OwnsSelectionBar) CommitFloatingWithHistory(); }
        private void OnSelectionCancelRequested() { if (OwnsSelectionBar) CancelSelection(); }
        private void OnSelectionFlipHorizontalRequested(bool useGlobalAxis) { if (OwnsSelectionBar) FlipSelectionHorizontal(useGlobalAxis); }
        private void OnSelectionFlipVerticalRequested(bool useGlobalAxis) { if (OwnsSelectionBar) FlipSelectionVertical(useGlobalAxis); }

        // ════════════════════════════════════════════════════════════════════
        // EVENT HANDLERS - STATE SYNC
        // ════════════════════════════════════════════════════════════════════


        private void OnBrushChanged(BrushSettings s) => ApplyBrush(s, _fg);

        private void OnFgChanged(uint bgra)
        {
            // Preserve current opacity when FG changes
            uint merged = (bgra & 0x00FFFFFFu) | ((uint)_brushOpacity << 24);
            SetForeground(merged);
            _toolState?.SetKnownFg(bgra);
        }

        private void OnBgChanged(uint bgra)
        {
            _bgColor = bgra; // Store for painter-based strokes

            _toolState?.SetKnownBg(bgra);
        }

        private string _lastToolId = ToolIds.Brush;
        private void OnToolChangedForPreview(string toolId)
        {
            bool wasEllipse = _shapeIsEllipse;
            _shapeIsEllipse = (toolId == ToolIds.ShapeEllipse);
            if (!wasEllipse && _shapeIsEllipse) _shapeDrag = false;

            // Commit floating selection when leaving Select tool category
            if (_toolState != null && _toolState.IsCategory(_lastToolId, ToolCategory.Select) &&
                !_toolState.IsCategory(toolId, ToolCategory.Select) && (_selState?.Floating ?? false))
                CommitFloatingWithHistory();

            _lastToolId = toolId;
        }

        /// <summary>
        /// Handles effective tool changes (including temporary overrides).
        /// Syncs brush preview from the new tool's settings.
        /// </summary>
        private void OnEffectiveToolChangedForPreview(string toolId)
        {
            // Commit floating selection when leaving Select tool category
            if (_toolState != null && _toolState.IsCategory(_lastToolId, ToolCategory.Select) &&
                !_toolState.IsCategory(toolId, ToolCategory.Select) && (_selState?.Floating ?? false))
                CommitFloatingWithHistory();

            // Sync brush preview from current tool's IBrushLikeSettings
            SyncBrushPreviewFromToolSettings();
        }

        /// <summary>
        /// Handles symmetry settings changes.
        /// Invalidates the canvas to update the symmetry overlay.
        /// </summary>
        private void OnSymmetryChanged()
        {
            // Update symmetry service with new settings
            if (_symmetryService != null && _toolState?.Symmetry != null)
            {
                _symmetryService = new SymmetryService(_toolState.Symmetry);
                _stroke.SetSymmetryService(_symmetryService);
            }

            // Redraw canvas to update symmetry overlay
            InvalidateMainCanvas();
        }

        /// <summary>
        /// Synchronizes tool options with the stroke engine, and takes the selection's modes
        /// (scale filter, rotation mode, scale link) from the Options bar.
        /// </summary>
        /// <remarks>
        /// This no longer scales or rotates anything. It used to compare the bar's scale and
        /// rotation with the selection on every option change and apply any difference, lifting
        /// the selection to do it; but this event also fires when the canvas is only telling the
        /// bar what the selection is, so a number left over from the last selection was applied
        /// to the next one, and to one an undo had just brought back. Scale and rotation typed in
        /// the bar now arrive in <see cref="OnSelectionTransformRequested"/> and nowhere else.
        /// </remarks>
        private void OnOptionsChanged()
        {
            if (_toolState == null) return;

            // Sync brush preview from current tool's IBrushLikeSettings
            SyncBrushPreviewFromToolSettings();

            _fillContiguous = _toolState.FillContiguous;
            _fillTolerance = _toolState.FillTolerance;

            // Selection modes: the bar is the authority, the selection follows.
            // None of these needs the selection lifted - they are stored for the next transform.
            if (_toolState.ActiveCategory != ToolCategory.Select) return;
            if (_selApplyFromTool) return;
            if (_selState == null) return;

            if (_toolState.RotationMode != _selState.RotMode)
                _selState.RotMode = _toolState.RotationMode;

            if (_toolState.SelScaleMode != _selState.ScaleFilter)
                _selState.ScaleFilter = _toolState.SelScaleMode;

            if (_toolState.SelScaleLink != _selState.ScaleLink)
                _selState.ScaleLink = _toolState.SelScaleLink;

            InvalidateMainCanvas();
        }

        /// <summary>
        /// The user typed a scale or a rotation into the Options bar: apply it to the selection,
        /// lifting it first if it is only a marquee.
        /// </summary>
        /// <remarks>
        /// Only what was asked for is applied. A rotation request does not touch the scale and
        /// the other way round, so the half of the bar the user did not touch is never read back
        /// as an instruction.
        /// </remarks>
        private void OnSelectionTransformRequested(Core.Tools.Settings.SelectionTransformRequest what)
        {
            if (_toolState == null || _selState == null) return;
            if (_toolState.ActiveCategory != ToolCategory.Select) return;
            if (_selApplyFromTool) return;

            // Every open canvas hears this; the one the bar is about answers it.
            if (!OwnsSelectionBar) return;
            if (!_selState.Active) return;

            // Mid-undo the document is between two states and nothing may be lifted or pushed.
            // Nothing in the bar can be typed then; this is here so that stays true.
            if (Document.History.IsApplying) return;

            // Read what was asked for before anything moves. Lifting raises SelectionChanged,
            // and the canvas answers that by showing the bar the new float's numbers (100%, 0°),
            // which are not what the user typed.
            double wantX = _toolState.SelScalePercentX;
            double wantY = _toolState.SelScalePercentY;
            bool link = _toolState.SelScaleLink;
            double angle = _toolState.RotationAngleDeg;
            bool scaling = what == Core.Tools.Settings.SelectionTransformRequest.Scale;

            SelectionTransformItem? step = null;
            try
            {
                _selApplyFromTool = true;

                if (!_selState.Floating)
                    LiftSelectionWithHistory();

                // Still not floating: there was nothing to lift (no raster layer, or an empty region).
                if (_selState.Floating)
                {
                    // With the buffer, as a handle drag records it, though nothing here changes
                    // the pixels: consecutive transforms of a kind fold into one undo step
                    // (ICoalescingHistoryItem), a typed scale may fold into a handle drag's or
                    // the other way round, and the folded item keeps the first one's "before"
                    // and the last one's "after". If only some of them carried pixels, undo and
                    // redo of the folded step would put a transform back on the wrong buffer.
                    var before = _selState.CaptureTransformSnapshot(includeBuffer: true);

                    if (scaling)
                        Selection_SetScale(wantX, wantY, link);
                    else
                        _selState.AngleDeg = angle;

                    SyncRegionFromMask();

                    step = new SelectionTransformItem(Document,
                        scaling ? SelectionTransformItem.TransformKind.Scale : SelectionTransformItem.TransformKind.Rotate,
                        before, _selState.CaptureTransformSnapshot(includeBuffer: true));
                }
            }
            finally
            {
                _selApplyFromTool = false;
            }

            // A step of its own, so undo takes back what was typed and leaves the selection
            // lifted, as it does for a handle. (Before 23 Dec 2026 a typed transform recorded
            // nothing: undo went from the scaled selection straight back to before the lift.)
            if (step is { HasChanges: true })
                PushHistoryItem(step);

            // The bar shows the selection as it now is: what was typed if it could be applied
            // (rounded the way the selection rounds it), and the selection's own numbers if not.
            _selState.NotifyToolState();
            InvalidateMainCanvas();
        }

        /// <summary>
        /// Opens the gradient editor window for the GradientFill tool's custom mode.
        /// </summary>
        private void OpenGradientFillCustomEditor()
        {
            if (_toolState == null) return;

            var settings = _toolState.GradientFill;

            var win = new ColorPick.GradientWindow
            {
                GetStart = () => settings.LastKnownFg ?? 0xFF000000u,
                GetEnd = () => settings.LastKnownBg ?? 0xFFFFFFFFu,
                Commit = colors =>
                {
                    // Set the custom stops from the gradient colors
                    settings.SetCustomStopsFromColors(colors as System.Collections.Generic.IReadOnlyList<uint> ?? new System.Collections.Generic.List<uint>(colors));
                }
            };

            // Wire up external dropper mode for canvas color sampling
            win.DropperModeRequested += active =>
            {
                var mainWindow = App.PixlPunktMainWindow as PixlPunktMainWindow;
                if (active)
                {
                    mainWindow?.BeginExternalDropperMode(bgra => win.SetPickedColor(bgra));
                }
                else
                {
                    mainWindow?.EndExternalDropperMode();
                }
            };

            // Ensure dropper mode is disabled when window closes
            win.Closed += (_, __) => (App.PixlPunktMainWindow as PixlPunktMainWindow)?.EndExternalDropperMode();

            win.Activate();

            var appW = WindowHost.ApplyChrome(
                win,
                resizable: false,
                alwaysOnTop: true,
                minimizable: false,
                title: "Custom Gradient",
                owner: App.PixlPunktMainWindow);

            WindowHost.FitToContentAfterLayout(
                win,
                win.Content,
                maxScreenFraction: 0.90,
                minLogicalWidth: 560,
                minLogicalHeight: 360);

            WindowHost.Place(appW, WindowPlacement.CenterOnScreen, App.PixlPunktMainWindow);
        }

        // --------------------------------------------------------------------
        // PUBLIC API
        // --------------------------------------------------------------------

        public void PreviewPointerMoved(Vector2 worldPos, bool shift) { }
        public void PreviewPointerPressed(Vector2 worldPos, bool shift) { }
        public void PreviewPointerReleased(Vector2 worldPos, bool shift) { }

        public void InvalidateCanvas()
        {
            // Re-sync zoom controller with potentially changed document size
            _zoom.SetDocSize(Document.PixelWidth, Document.PixelHeight);
            _selRegion.EnsureSize(Document.PixelWidth, Document.PixelHeight);

            // Ensure composite buffer matches new size
            EnsureComposite();

            // Reset stroke engine for new surface dimensions
            ResetStrokeForActive();

            // Invalidate and re-render
            InvalidateMainCanvas();
            RaiseFrame();
        }

        public void InvalidateCanvasAfterResize(int contentOffsetX, int contentOffsetY)
        {
            // Re-sync zoom controller with the new document size
            _zoom.SetDocSize(Document.PixelWidth, Document.PixelHeight);
            _selRegion.EnsureSize(Document.PixelWidth, Document.PixelHeight);

            // Ensure composite buffer matches new size
            EnsureComposite();

            // Adjust the viewport pan to compensate for content offset
            // If content shifted right by X pixels, we need to pan left by X*scale to keep it in place
            if (contentOffsetX != 0 || contentOffsetY != 0)
            {
                double panX = -contentOffsetX * _zoom.Scale;
                double panY = -contentOffsetY * _zoom.Scale;
                _zoom.PanBy(panX, panY);
            }

            // Reset stroke engine for new surface dimensions
            ResetStrokeForActive();

            // Update viewport and invalidate
            UpdateViewport();
            InvalidateMainCanvas();
            RaiseFrame();
        }

        // --------------------------------------------------------------------
        // STAGE (CAMERA) SELECTION
        // --------------------------------------------------------------------

        /// <summary>
        /// Gets whether the stage is currently selected.
        /// </summary>
        public bool IsStageSelected => _stageSelected;

        /// <summary>
        /// Sets the stage selection state.
        /// </summary>
        /// <param name="selected">True to select the stage, false to deselect.</param>
        public void SetStageSelected(bool selected)
        {
            if (_stageSelected == selected) return;
            _stageSelected = selected;

            // Cancel any active painting when selecting stage
            if (selected && _isPainting)
            {
                _isPainting = false;
                _hasLastDocPos = false;
            }

            // Clear pending edits when deselecting stage
            if (!selected)
            {
                _stagePendingEdits = false;
            }

            InvalidateMainCanvas();
        }

        /// <summary>
        /// Clears the pending stage edits flag. Call this after adding a keyframe.
        /// </summary>
        public void ClearStagePendingEdits()
        {
            _stagePendingEdits = false;
        }

        /// <summary>
        /// Called when the animation frame changes. Clears pending edits if navigating to a different frame.
        /// </summary>
        public void OnAnimationFrameChanged(int newFrameIndex)
        {
            // If we have pending edits at a different frame, clear them
            // (user navigated away without saving)
            if (_stagePendingEdits && _stagePendingEditsFrame != newFrameIndex)
            {
                _stagePendingEdits = false;
            }

            InvalidateMainCanvas();
        }

        /// <summary>
        /// Sets the current animation mode. Stage overlay is only shown in Canvas mode.
        /// </summary>
        /// <param name="mode">The animation mode.</param>
        public void SetAnimationMode(Animation.AnimationMode mode)
        {
            if (_animationMode == mode) return;
            _animationMode = mode;

            // Deselect stage when switching to Tile mode
            if (mode == Animation.AnimationMode.Tile && _stageSelected)
            {
                _stageSelected = false;
            }

            InvalidateMainCanvas();
        }

        // --------------------------------------------------------------------
        // SUB-ROUTINE SELECTION
        // --------------------------------------------------------------------

        /// <summary>
        /// Gets whether a sub-routine is currently selected.
        /// </summary>
        public bool IsSubRoutineSelected => _selectedSubRoutine != null;

        /// <summary>
        /// Gets the currently selected sub-routine.
        /// </summary>
        public AnimationSubRoutine? SelectedSubRoutine => _selectedSubRoutine;

        /// <summary>
        /// Sets the sub-routine selection state.
        /// </summary>
        /// <param name="subRoutine">The sub-routine to select, or null to deselect.</param>
        public void SetSelectedSubRoutine(AnimationSubRoutine? subRoutine)
        {
            if (_selectedSubRoutine == subRoutine) return;
            _selectedSubRoutine = subRoutine;

            // Cancel any active painting when selecting a sub-routine
            if (subRoutine != null && _isPainting)
            {
                _isPainting = false;
                _hasLastDocPos = false;
            }

            // Clear pending edits when deselecting
            if (subRoutine == null)
            {
                _subRoutineDragging = false;
            }

            InvalidateMainCanvas();
        }

        /// <summary>
        /// Raised when a sub-routine is selected on the canvas.
        /// </summary>
        public event Action<AnimationSubRoutine?>? SubRoutineSelected;

        // --------------------------------------------------------------------
        // EXTERNAL DROPPER MODE (for color picker windows)
        // --------------------------------------------------------------------

        /// <summary>
        /// Gets whether external dropper mode is currently active.
        /// </summary>
        public bool IsExternalDropperActive => _externalDropperActive;

        /// <summary>
        /// Enables external dropper mode. While active, canvas pointer clicks sample colors
        /// and invoke the callback instead of performing normal tool operations.
        /// </summary>
        /// <param name="callback">Callback to invoke with the sampled BGRA color.</param>
        public void BeginExternalDropperMode(Action<uint> callback)
        {
            _externalDropperActive = true;
            _externalDropperCallback = callback;

            // Change cursor to indicate dropper mode
            if (_targetCursor != null)
            {
                // Keep using the target cursor, the eyedropper behavior is visual from the picker window
            }
        }

        /// <summary>
        /// Disables external dropper mode and resumes normal tool operations.
        /// </summary>
        public void EndExternalDropperMode()
        {
            _externalDropperActive = false;
            _externalDropperCallback = null;
        }

        /// <summary>
        /// Samples a color at the given document coordinates for external use.
        /// </summary>
        /// <param name="docX">X coordinate in document space.</param>
        /// <param name="docY">Y coordinate in document space.</param>
        /// <returns>The sampled BGRA color, or null if coordinates are out of bounds.</returns>
        public uint? SampleColorAt(int docX, int docY)
        {
            var w = Document.PixelWidth;
            var h = Document.PixelHeight;

            if (docX < 0 || docX >= w || docY < 0 || docY >= h)
                return null;

            return ReadCompositeBGRA(docX, docY);
        }

        // ════════════════════════════════════════════════════════════════════
        // SKIA RENDER SYNCHRONIZATION
        // ════════════════════════════════════════════════════════════════════
        // 
        // On Skia platforms, SKXamlCanvas.Invalidate() is asynchronous and posts
        // to the dispatcher queue. During rapid painting, pointer events can flood
        // the queue faster than repaints occur, causing visual lag.
        //
        // Unlike Win2D (which has GPU-backed composition running in parallel),
        // Skia rendering competes with input events for dispatcher time.
        //
        // Our strategy: Track pending invalidations and ensure they get processed
        // by using UpdateLayout() to force a synchronous layout pass when needed.
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Whether the paint invalidation system is active.
        /// </summary>
        private bool _isRenderingHooked;

        /// <summary>
        /// Counter to track idle frames for auto-stop.
        /// </summary>

        /// <summary>
        /// Maximum idle ticks before auto-stopping.
        /// </summary>
        private const int MaxIdleFramesBeforeStop = 10;

        /// <summary>
        /// Counter to throttle forced layout passes (every N invalidations).
        /// </summary>
        private int _invalidationCounter;

        /// <summary>
        /// How often to force a synchronous layout pass (every N invalidations).
        /// Lower = more responsive but higher CPU. Higher = smoother but more lag.
        /// </summary>
        private const int ForceLayoutEveryN = 2;

        /// <summary>
        /// Starts active painting mode - enables more aggressive invalidation.
        /// </summary>
        private void StartContinuousRendering()
        {
            if (_isRenderingHooked) return;
            _isRenderingHooked = true;
            _invalidationCounter = 0;
        }

        /// <summary>
        /// Stops active painting mode.
        /// </summary>
        private void StopContinuousRendering()
        {
            _isRenderingHooked = false;
        }

        /// <summary>
        /// Starts the rapid invalidation for Skia platforms during painting.
        /// </summary>
        private void StartPaintInvalidationTimer()
        {
            StartContinuousRendering();
        }

        /// <summary>
        /// Stops the rapid invalidation when painting ends.
        /// </summary>
        private void StopPaintInvalidationTimer()
        {
            // Let it auto-stop after stroke commit
        }

        // ════════════════════════════════════════════════════════════════════
        // SKIA INVALIDATION
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Forces canvas invalidation during active painting.
        /// On Skia platforms, we periodically force a synchronous layout pass
        /// to ensure the repaint actually happens between pointer events.
        /// </summary>
        private void ForceInvalidate()
        {
            // Always queue the invalidation
            InvalidateMainCanvas();

            // During active painting, periodically force synchronous processing
            if (_isActivePainting)
            {
                _invalidationCounter++;

                // Every N invalidations, force a synchronous layout pass
                // This ensures the queued Invalidate() actually gets processed
                if (_invalidationCounter >= ForceLayoutEveryN)
                {
                    _invalidationCounter = 0;
                    
                    // UpdateLayout() forces XAML to process pending layout/render requests
                    // This is the key to getting synchronous-ish rendering on Skia
                    _mainCanvas.UpdateLayout();
                }
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // INTERACTION TRACKING
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Raised when the user interacts with the canvas (clicks, paints, etc.).
        /// Used to track focus for keyboard shortcut routing.
        /// </summary>
        public event Action? CanvasInteracted;

        /// <summary>
        /// Notifies that the user has interacted with the canvas.
        /// </summary>
        private void NotifyCanvasInteracted()
        {
            // Pressing a canvas makes it the one the Options bar's selection controls are about.
            // A tab coming to the front claims the bar when it is bound; this covers a canvas in
            // a torn-off window, which is pressed without ever being re-bound.
            if (_toolState != null && _toolState.ClaimSelectionBar(this))
                _selState?.NotifyToolState();

            CanvasInteracted?.Invoke();
        }
    }
}

