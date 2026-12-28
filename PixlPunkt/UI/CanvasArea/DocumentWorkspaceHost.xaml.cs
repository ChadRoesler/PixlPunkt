using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Palette;
using PixlPunkt.UI.CanvasHost;
using PixlPunkt.UI.Voxel;

namespace PixlPunkt.UI.CanvasArea
{
    /// <summary>
    /// In-tab document workspace host that contains the 2D canvas and optional voxel workspace pane.
    /// </summary>
    public sealed partial class DocumentWorkspaceHost : UserControl
    {
        private enum ActiveWorkspacePane
        {
            Canvas = 0,
            Voxel = 1,
        }

        /// <summary>
        /// With the canvas and the voxel workspace both in the tab: which of them it shows.
        /// Either can be collapsed to give the other the whole tab (24 Dec 2026; until then only
        /// the voxel workspace could be put away). Not saved with the document: a file opens split.
        /// </summary>
        private enum PaneLayout
        {
            Split = 0,
            CanvasOnly = 1,   // the voxel workspace is collapsed
            VoxelOnly = 2,    // the canvas is collapsed
        }

        private const double DefaultVoxelPaneWidth = 560d;
        private const double MinVoxelPaneWidth = 360d;
        private const double MinCanvasPaneWidth = 200d;
        private const double DefaultGlyphPaneWidth = 300d;
        private double _lastVoxelPaneWidth = DefaultVoxelPaneWidth;
        private ActiveWorkspacePane _activePane = ActiveWorkspacePane.Canvas;
        private PaneLayout _layout = PaneLayout.Split;
        private double _dragStartVoxelWidth;

        public DocumentWorkspaceHost(CanvasDocument document, PaletteService? palette = null)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));

            InitializeComponent();

            CanvasHost = new CanvasViewHost(Document);
            VoxelWorkspace = new VoxelWorkspaceControl(Document, palette);

            CanvasHostPresenter.Content = CanvasHost;
            VoxelWorkspacePresenter.Content = VoxelWorkspace;
            var ws = Document.VoxelWorkspace;
            if (ws != null && ws.HasState && ws.VoxelPaneWidth >= MinVoxelPaneWidth)
            {
                _lastVoxelPaneWidth = ws.VoxelPaneWidth;
            }

            HookWorkspaceActivationHandlers();
            HookPaneSplitter();

            if (VoxelPaneBorder != null)
            {
                VoxelPaneBorder.SizeChanged += (_, __) =>
                {
                    // Only a width the user chose beside the canvas is worth remembering: with
                    // the canvas collapsed or out in its own window the voxel pane is as wide as
                    // the tab, and that must not become the width it splits back to.
                    if (!IsSplitShowing)
                        return;

                    if (VoxelColumn.ActualWidth >= MinVoxelPaneWidth)
                    {
                        _lastVoxelPaneWidth = VoxelColumn.ActualWidth;
                        PersistVoxelPaneState();
                    }
                };
            }

            SetVoxelPaneVisible(ws?.HasState == true && ws.VoxelPaneVisible);
            SetupGlyphPane();
            SetActivePane(ActiveWorkspacePane.Canvas);
        }

        /// <summary>
        /// Puts the glyph list beside the canvas for a font document. It belongs here rather than in
        /// the right sidebar because it is part of editing this document, like the voxel pane, and
        /// because a font needs it open the whole time it is being drawn.
        /// </summary>
        private void SetupGlyphPane()
        {
            GlyphPane.Bind(Document);

            // Picking a glyph brings its cell into view and makes its spacing posts the solid ones;
            // the reset command is the same undoable step as dragging those posts back.
            GlyphPane.GlyphSelected += CanvasHost.FontFocusGlyph;
            GlyphPane.ResetSpacingRequested += CanvasHost.FontSpacing_ResetToAuto;
            GlyphPane.MetricsEditingChanged += CanvasHost.SetFontMetricsEditing;
            CanvasHost.FontMetricsEditingChanged += GlyphPane.SetMetricsEditing;

            SetGlyphPaneVisible(Document.FontState.HasState);
            CanvasHost.FontFocusDefaultGlyph();

            // A document only becomes a font once, but it can do so after the host exists.
            Document.FontChanged += () => DispatcherQueue.TryEnqueue(
                () => SetGlyphPaneVisible(Document.FontState.HasState));
        }

        /// <summary>Whether the glyph list is showing beside the canvas.</summary>
        public bool IsGlyphPaneVisible { get; private set; }

        /// <summary>Shows or hides the glyph pane, collapsing its column and splitter with it.</summary>
        public void SetGlyphPaneVisible(bool visible)
        {
            if (IsGlyphPaneVisible == visible) return;
            IsGlyphPaneVisible = visible;

            GlyphPaneBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            GlyphSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            GlyphSplitterColumn.Width = new GridLength(visible ? 6 : 0);
            GlyphColumn.Width = new GridLength(visible ? DefaultGlyphPaneWidth : 0);
        }

        /// <summary>Opens the glyph pane if it is closed, closes it if it is open.</summary>
        public void ToggleGlyphPane() => SetGlyphPaneVisible(!IsGlyphPaneVisible);

        public CanvasDocument Document { get; }

        public CanvasViewHost CanvasHost { get; }

        public VoxelWorkspaceControl VoxelWorkspace { get; }

        public bool IsVoxelPaneVisible { get; private set; }

        public bool IsVoxelPaneActive => IsVoxelPaneVisible && _activePane == ActiveWorkspacePane.Voxel;

        public event Action<bool>? VoxelPaneVisibilityChanged;

        public event Action<bool>? VoxelPaneActiveChanged;

        public void ToggleVoxelPane() => SetVoxelPaneVisible(!IsVoxelPaneVisible);

        public void SetVoxelPaneVisible(bool visible)
        {
            if (IsVoxelPaneVisible == visible)
                return;

            // Putting the voxel workspace away while it is beside the canvas: keep the width it had.
            if (!visible && IsSplitShowing && VoxelColumn.ActualWidth >= MinVoxelPaneWidth)
                _lastVoxelPaneWidth = VoxelColumn.ActualWidth;

            IsVoxelPaneVisible = visible;

            // Opening it is asking to see it. A collapse left over from last time would open
            // the pane and show nothing.
            if (visible && _layout == PaneLayout.CanvasOnly)
                _layout = PaneLayout.Split;

            ApplyPaneLayout();
            PersistVoxelPaneState();
            VoxelPaneVisibilityChanged?.Invoke(IsVoxelPaneVisible);
        }

        public void ShowVoxelPane() => SetVoxelPaneVisible(true);

        // ════════════════════════════════════════════════════════════════════
        // WHAT THE TAB SHOWS
        // ════════════════════════════════════════════════════════════════════
        // Two panes, and four things that can be true of each: it is in the tab, it is collapsed
        // to give the other the tab, it is hidden (the voxel workspace only), or it is out in a
        // window of its own. ApplyPaneLayout is the one place that turns those into columns.

        /// <summary>True when the canvas and the voxel workspace are both in the tab and both showing.</summary>
        private bool IsSplitShowing =>
            IsVoxelPaneVisible && _canvasPopOut == null && _layout == PaneLayout.Split;

        /// <summary>The canvas is collapsed and the voxel workspace has the whole tab.</summary>
        public bool IsCanvasPaneCollapsed =>
            IsVoxelPaneVisible && _canvasPopOut == null && _layout == PaneLayout.VoxelOnly;

        /// <summary>
        /// Collapses the canvas so the voxel workspace takes the whole tab, or brings it back.
        /// Needs the voxel workspace open in the tab: with nothing beside it there is nothing to
        /// give the space to, and the canvas stays.
        /// </summary>
        public void SetCanvasPaneCollapsed(bool collapsed)
        {
            if (collapsed && (!IsVoxelPaneVisible || _canvasPopOut != null))
                return;
            _layout = collapsed ? PaneLayout.VoxelOnly : PaneLayout.Split;
            ApplyPaneLayout();
        }

        public void ToggleCanvasPaneCollapsed() => SetCanvasPaneCollapsed(!IsCanvasPaneCollapsed);

        private void ApplyPaneLayout()
        {
            bool canvasHere = _canvasPopOut == null;
            bool voxelHere = IsVoxelPaneVisible;            // false while hidden, and while popped out
            bool both = canvasHere && voxelHere;

            // A collapse only means something while both panes are in the tab.
            var layout = both ? _layout : PaneLayout.Split;
            bool showCanvas = canvasHere && layout != PaneLayout.VoxelOnly;
            bool showVoxel = voxelHere && layout != PaneLayout.CanvasOnly;

            CanvasPaneBorder.Visibility = showCanvas ? Visibility.Visible : Visibility.Collapsed;
            VoxelPaneBorder.Visibility = showVoxel ? Visibility.Visible : Visibility.Collapsed;
            EmptyTabNote.Visibility = showCanvas || showVoxel ? Visibility.Collapsed : Visibility.Visible;

            PaneSplitter.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
            SplitterColumn.Width = new GridLength(both ? 6 : 0);
            PaneSplitter.Mode = layout switch
            {
                PaneLayout.VoxelOnly => PixlPunkt.UI.Controls.WorkspacePaneSplitterMode.LeftCollapsed,
                PaneLayout.CanvasOnly => PixlPunkt.UI.Controls.WorkspacePaneSplitterMode.RightCollapsed,
                _ => PixlPunkt.UI.Controls.WorkspacePaneSplitterMode.Split,
            };

            // Whichever pane is showing alone takes the star; side by side the canvas takes the
            // star and the voxel workspace the width it was last given.
            if (showCanvas && showVoxel)
            {
                CanvasColumn.Width = new GridLength(1, GridUnitType.Star);
                VoxelColumn.MinWidth = MinVoxelPaneWidth;
                // Whole pixels: a fractional column puts the bar and both panes on half pixels,
                // and the seams between them blur into what looks like a gap.
                VoxelColumn.Width = new GridLength(Math.Round(_lastVoxelPaneWidth));
            }
            else if (showVoxel)
            {
                CanvasColumn.Width = new GridLength(0);
                VoxelColumn.MinWidth = 0;
                VoxelColumn.Width = new GridLength(1, GridUnitType.Star);
            }
            else
            {
                // The canvas alone, or neither (the note about both being out sits in its place).
                CanvasColumn.Width = new GridLength(1, GridUnitType.Star);
                VoxelColumn.MinWidth = 0;
                VoxelColumn.Width = new GridLength(0);
            }

            // The active pane is one that can be seen. Nothing else about which pane is active,
            // or what the tool rail does with it, is changed here.
            if (!showVoxel)
                SetActivePane(ActiveWorkspacePane.Canvas);
            else if (!showCanvas && canvasHere)
                SetActivePane(ActiveWorkspacePane.Voxel);
            UpdateActivePaneVisuals();

            RootGrid.InvalidateMeasure();
            RootGrid.InvalidateArrange();
        }

        private void HookPaneSplitter()
        {
            PaneSplitter.CollapseLeftRequested += () => SetCanvasPaneCollapsed(true);
            PaneSplitter.CollapseRightRequested += () => { _layout = PaneLayout.CanvasOnly; ApplyPaneLayout(); };
            PaneSplitter.RestoreRequested += () => { _layout = PaneLayout.Split; ApplyPaneLayout(); };

            PaneSplitter.DragStarted += () => _dragStartVoxelWidth = VoxelColumn.ActualWidth;
            PaneSplitter.Dragged += dx =>
            {
                if (!IsSplitShowing) return;
                // Dragging left makes the voxel workspace wider. It keeps its minimum, and the
                // canvas keeps enough to be a canvas.
                double room = RootGrid.ActualWidth - SplitterColumn.ActualWidth
                              - GlyphSplitterColumn.ActualWidth - GlyphColumn.ActualWidth;
                double max = Math.Max(MinVoxelPaneWidth, room - MinCanvasPaneWidth);
                VoxelColumn.Width = new GridLength(Math.Round(Math.Clamp(_dragStartVoxelWidth - dx, MinVoxelPaneWidth, max)));
            };
        }

        // ════════════════════════════════════════════════════════════════════
        // PULLING THE CANVAS OUT
        // ════════════════════════════════════════════════════════════════════

        private CanvasPaneWindow? _canvasPopOut;

        public bool IsCanvasPanePoppedOut => _canvasPopOut != null;

        /// <summary>Raised when the canvas leaves the tab for its own window, or comes back.</summary>
        public event Action<bool>? CanvasPanePoppedOutChanged;

        /// <summary>
        /// Moves the canvas into its own window (or brings that window forward), leaving the
        /// voxel workspace the tab. The mirror of <see cref="PopOutVoxelPane"/>; closing the
        /// window docks the canvas again.
        /// </summary>
        public void PopOutCanvasPane(Window? owner = null)
        {
            if (_canvasPopOut != null)
            {
                _canvasPopOut.Activate();
                return;
            }

            CanvasHostPresenter.Content = null;
            _canvasPopOut = new CanvasPaneWindow(CanvasHost, $"{Document.Name} - Canvas", onClosed: () =>
            {
                _canvasPopOut = null;
                CanvasHostPresenter.Content = CanvasHost;
                ApplyPaneLayout();
                CanvasPanePoppedOutChanged?.Invoke(false);
            });
            ApplyPaneLayout();
            AdoptedByMainWindow(_canvasPopOut);
            _canvasPopOut.Show(owner);
            CanvasPanePoppedOutChanged?.Invoke(true);
        }

        /// <summary>
        /// A pane in a window of its own is still this document: the main window gives its window
        /// the app's shortcuts and makes the document current when the window comes forward.
        /// </summary>
        private void AdoptedByMainWindow(Window paneWindow)
            => (App.PixlPunktMainWindow as PixlPunktMainWindow)?.AdoptPaneWindow(paneWindow, this);

        /// <summary>Docks a pulled-out canvas back into the tab (closes its window).</summary>
        public void DockCanvasPane()
        {
            _canvasPopOut?.Close();   // the Closed handler re-parents and lays the tab out again
        }

        private void EmptyTabNote_DockCanvas_Click(object sender, RoutedEventArgs e) => DockCanvasPane();

        private void EmptyTabNote_DockVoxel_Click(object sender, RoutedEventArgs e) => DockVoxelPane();

        // ════════════════════════════════════════════════════════════════════
        // POP-OUT
        // ════════════════════════════════════════════════════════════════════

        private VoxelPaneWindow? _popOut;

        public bool IsVoxelPanePoppedOut => _popOut != null;

        /// <summary>
        /// Moves the voxel workspace into its own window (or brings that window forward). The
        /// pane collapses while it is out; closing the window docks it again.
        /// </summary>
        public void PopOutVoxelPane(Window? owner = null)
        {
            if (_popOut != null)
            {
                _popOut.Activate();
                return;
            }

            VoxelWorkspacePresenter.Content = null;
            SetVoxelPaneVisible(false);

            _popOut = new VoxelPaneWindow(VoxelWorkspace, $"{Document.Name} - Voxel Workspace", onClosed: () =>
            {
                _popOut = null;
                VoxelWorkspacePresenter.Content = VoxelWorkspace;
                SetVoxelPaneVisible(true);
            });
            AdoptedByMainWindow(_popOut);
            _popOut.Show(owner);
        }

        /// <summary>Docks a popped-out workspace back into the pane (closes its window).</summary>
        public void DockVoxelPane()
        {
            _popOut?.Close();   // the Closed handler re-parents and shows the pane
        }

        public void HideVoxelPane() => SetVoxelPaneVisible(false);

        private void PersistVoxelPaneState()
        {
            var ws = Document.VoxelWorkspace;
            ws.HasState = true;
            ws.VoxelPaneVisible = IsVoxelPaneVisible;
            ws.VoxelPaneWidth = Math.Max(MinVoxelPaneWidth, _lastVoxelPaneWidth);
        }

        private void HookWorkspaceActivationHandlers()
        {
            if (CanvasPaneBorder != null)
            {
                CanvasPaneBorder.AddHandler(
                    UIElement.PointerPressedEvent,
                    new PointerEventHandler(CanvasPane_PointerPressed),
                    handledEventsToo: true);
            }

            if (VoxelPaneBorder != null)
            {
                VoxelPaneBorder.AddHandler(
                    UIElement.PointerPressedEvent,
                    new PointerEventHandler(VoxelPane_PointerPressed),
                    handledEventsToo: true);
            }

            CanvasHost.GotFocus += (_, __) => SetActivePane(ActiveWorkspacePane.Canvas);
            VoxelWorkspace.GotFocus += (_, __) =>
            {
                if (IsVoxelPaneVisible)
                    SetActivePane(ActiveWorkspacePane.Voxel);
            };
        }

        private void CanvasPane_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            SetActivePane(ActiveWorkspacePane.Canvas);
        }

        private void VoxelPane_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!IsVoxelPaneVisible)
                return;
            SetActivePane(ActiveWorkspacePane.Voxel);
        }

        private void SetActivePane(ActiveWorkspacePane pane)
        {
            if (!IsVoxelPaneVisible && pane == ActiveWorkspacePane.Voxel)
                pane = ActiveWorkspacePane.Canvas;

            if (_activePane == pane)
            {
                UpdateActivePaneVisuals();
                return;
            }

            _activePane = pane;
            UpdateActivePaneVisuals();
            VoxelPaneActiveChanged?.Invoke(IsVoxelPaneActive);
        }

        private void UpdateActivePaneVisuals()
        {
            if (CanvasActiveIndicator != null)
            {
                CanvasActiveIndicator.Visibility =
                    _activePane == ActiveWorkspacePane.Canvas ? Visibility.Visible : Visibility.Collapsed;
            }

            if (VoxelActiveIndicator != null)
            {
                VoxelActiveIndicator.Visibility =
                    IsVoxelPaneVisible && _activePane == ActiveWorkspacePane.Voxel
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }
        }
    }
}
