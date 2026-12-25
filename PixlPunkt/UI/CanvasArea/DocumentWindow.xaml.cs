using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Palette;
using PixlPunkt.Core.Tools;
using PixlPunkt.UI.CanvasHost;
using PixlPunkt.UI.Helpers;

namespace PixlPunkt.UI.CanvasArea
{
    public sealed partial class DocumentWindow : Window
    {
        public CanvasViewHost Host { get; }

        /// <summary>
        /// The whole document workspace (canvas, voxel workspace, glyph pane), when this window
        /// was given the document to itself; null when it shows the canvas alone.
        /// </summary>
        public DocumentWorkspaceHost? Workspace { get; }

        private readonly PaletteService _palette;
        private readonly ToolState _toolState;

        /// <param name="doc">The document this window shows.</param>
        /// <param name="palette">The app's palette, shared with the main window.</param>
        /// <param name="toolState">The app's tool state, shared with the main window.</param>
        /// <param name="wholeWorkspace">
        /// True when the document's tab has been moved out into this window ("Open in New
        /// Window"): the window then holds everything the tab held, the voxel workspace
        /// included. It used to hold a bare canvas whatever the document was, so a volumetric
        /// document lost its voxel half the moment its tab was popped out. False for a second
        /// view of a document that still has its tab ("Duplicate in New Window"): that stays the
        /// canvas alone, because two voxel workspaces on one model do not keep each other's
        /// picture up to date.
        /// </param>
        public DocumentWindow(CanvasDocument doc, PaletteService palette, ToolState toolState, bool wholeWorkspace = false)
        {
            InitializeComponent();
            _palette = palette;
            _toolState = toolState;
            WindowHost.ApplyChrome(this, resizable: true, alwaysOnTop: false, title: doc.Name ?? "New Canvas", owner: App.PixlPunktMainWindow);

            if (wholeWorkspace)
            {
                Workspace = new DocumentWorkspaceHost(doc, palette);
                Host = Workspace.CanvasHost;
                HostPlaceholder.Child = Workspace;
                // Anything this workspace later pulls out into a window of its own goes when this one does.
                Closed += (_, __) => { Workspace.DockCanvasPane(); Workspace.DockVoxelPane(); };
            }
            else
            {
                Host = new CanvasViewHost(doc);
                HostPlaceholder.Child = Host;
            }
            VoxelMenu.Visibility = Workspace != null ? Visibility.Visible : Visibility.Collapsed;


            Host.BindToolState(_toolState, _palette);

            var fgMerged = MergeFgWithOpacity(_palette.Foreground);
            Host.ApplyBrush(_toolState.Brush, fgMerged);


            WireEventHandlers();
            AddAccelerators();
        }

        private void WireEventHandlers()
        {
            _palette.ForegroundChanged += Palette_ForegroundChanged;
            Closed += (_, __) => _palette.ForegroundChanged -= Palette_ForegroundChanged;

            Host.ForegroundSampledLive += Host_ForegroundSampledLive;
            Host.BackgroundSampledLive += Host_BackgroundSampledLive;
            Closed += (_, __) =>
            {
                Host.ForegroundSampledLive -= Host_ForegroundSampledLive;
                Host.BackgroundSampledLive -= Host_BackgroundSampledLive;
            };

            Host.HistoryStateChanged += Host_HistoryStateChanged;
            Closed += (_, __) => Host.HistoryStateChanged -= Host_HistoryStateChanged;
            UpdateHistoryUI();

            _toolState.BrushChanged += ToolState_BrushChanged;
            Closed += (_, __) =>
            {
                _toolState.BrushChanged -= ToolState_BrushChanged;
            };
        }

        private void Palette_ForegroundChanged(uint c)
        {
            Host.SetForeground(MergeFgWithOpacity(c));
        }

        private void Host_ForegroundSampledLive(uint bgra)
        {
            _palette.SetForeground(bgra);
        }

        private void Host_BackgroundSampledLive(uint bgra)
        {
            _palette.SetBackground(bgra);
        }



        private void ToolState_BrushChanged(BrushSettings s)
        {
            Host.ApplyBrush(s, MergeFgWithOpacity(_palette.Foreground));
        }

        private void Host_HistoryStateChanged()
        {
            UpdateHistoryUI();
        }

        private void UpdateHistoryUI()
        {
            UndoBtn.IsEnabled = Host.CanUndo;
            RedoBtn.IsEnabled = Host.CanRedo;
        }

        private void UndoBtn_Click(object sender, RoutedEventArgs e)
        {
            Host.Undo();
            UpdateHistoryUI();
        }

        private void RedoBtn_Click(object sender, RoutedEventArgs e)
        {
            Host.Redo();
            UpdateHistoryUI();
        }

        private void File_Close_Click(object sender, RoutedEventArgs e) => Close();

        private void View_Fit_Click(object sender, RoutedEventArgs e) => Host.Fit();

        private void View_Actual_Click(object sender, RoutedEventArgs e) => Host.CanvasActualSize();

        private void View_FlipVertical_Click(object sender, RoutedEventArgs e) { Host.ToggleViewFlip(horizontal: false); UpdateHistoryUI(); }

        private void View_FlipHorizontal_Click(object sender, RoutedEventArgs e) { Host.ToggleViewFlip(horizontal: true); UpdateHistoryUI(); }

        private void View_ResetRotation_Click(object sender, RoutedEventArgs e) { Host.ResetViewRotation(); UpdateHistoryUI(); }

        private void View_TogglePixelGrid_Click(object sender, RoutedEventArgs e) => Host.TogglePixelGrid();

        private void View_ToggleTileGrid_Click(object sender, RoutedEventArgs e) => Host.ToggleTileGrid();

        // The voxel half, for a window that has the whole workspace. The main window offers
        // these on the tab's menu; a window has no tab to right-click.
        private void Voxel_Toggle_Click(object sender, RoutedEventArgs e) => Workspace?.ToggleVoxelPane();

        private void Voxel_CollapseCanvas_Click(object sender, RoutedEventArgs e) => Workspace?.ToggleCanvasPaneCollapsed();

        private void Voxel_PopOut_Click(object sender, RoutedEventArgs e)
        {
            if (Workspace == null) return;
            if (Workspace.IsVoxelPanePoppedOut) Workspace.DockVoxelPane();
            else Workspace.PopOutVoxelPane(this);
        }

        private void AddAccelerators()
        {
            var undo = new KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.Z,
                Modifiers = Windows.System.VirtualKeyModifiers.Control
            };
            undo.Invoked += (_, a) =>
            {
                if (Host.CanUndo)
                {
                    Host.Undo();
                    UpdateHistoryUI();
                    a.Handled = true;
                }
            };

            var redo = new KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.Y,
                Modifiers = Windows.System.VirtualKeyModifiers.Control
            };
            redo.Invoked += (_, a) =>
            {
                if (Host.CanRedo)
                {
                    Host.Redo();
                    UpdateHistoryUI();
                    a.Handled = true;
                }
            };

            var redoAlt = new KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.Z,
                Modifiers = Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift
            };
            redoAlt.Invoked += (_, a) =>
            {
                if (Host.CanRedo)
                {
                    Host.Redo();
                    UpdateHistoryUI();
                    a.Handled = true;
                }
            };

            var fit = new KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.Number0,
                Modifiers = Windows.System.VirtualKeyModifiers.Control
            };
            fit.Invoked += (_, a) =>
            {
                Host.Fit();
                a.Handled = true;
            };

            var actual = new KeyboardAccelerator
            {
                Key = Windows.System.VirtualKey.Number1,
                Modifiers = Windows.System.VirtualKeyModifiers.Control
            };
            actual.Invoked += (_, a) =>
            {
                Host.CanvasActualSize();
                a.Handled = true;
            };

            Root.KeyboardAccelerators.Add(undo);
            Root.KeyboardAccelerators.Add(redo);
            Root.KeyboardAccelerators.Add(redoAlt);
            Root.KeyboardAccelerators.Add(fit);
            Root.KeyboardAccelerators.Add(actual);
        }

        private uint MergeFgWithOpacity(uint paletteFg)
            => (paletteFg & 0x00FFFFFFu) | ((uint)_toolState.Brush.Opacity << 24);
    }
}