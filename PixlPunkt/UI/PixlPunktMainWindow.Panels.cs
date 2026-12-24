using System;
using FluentIcons.Common;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixlPunkt.UI.Controls;
using PixlPunkt.UI.Helpers;
using PixlPunkt.UI.Panels;

namespace PixlPunkt.UI
{
    /// <summary>
    /// Partial class for panel docking/undocking management.
    /// </summary>
    public sealed partial class PixlPunktMainWindow : Window
    {
        private DockingManager? _dockingManager;
        private PanelWindow? _animationPreviewWindow;
        private double _animationPreviewColumnWidth = 200;

        /// <summary>
        /// Initializes the panel docking system.
        /// </summary>
        private void InitializePanelDocking()
        {
            // Create the docking manager with the sidebar grid
            _dockingManager = new DockingManager(RightSidebar, OnPanelLayoutChanged);

            // Register all panels with the docking manager
            // Row indices match the XAML Grid.Row values for each SectionCard
            _dockingManager.RegisterPanel(new PanelInfo
            {
                Id = "Preview",
                Title = "Preview",
                Icon = Icon.PreviewLink,
                DockedContainer = PreviewCard,
                DockedRowIndex = 0
            });

            _dockingManager.RegisterPanel(new PanelInfo
            {
                Id = "Palette",
                Title = "Palette",
                Icon = Icon.Color,
                DockedContainer = PaletteCard,
                DockedRowIndex = 2
            });

            _dockingManager.RegisterPanel(new PanelInfo
            {
                Id = "Tiles",
                Title = "Tiles",
                Icon = Icon.Grid,
                DockedContainer = TilesCard,
                DockedRowIndex = 4
            });

            _dockingManager.RegisterPanel(new PanelInfo
            {
                Id = "Layers",
                Title = "Layers",
                Icon = Icon.LayerDiagonal,
                DockedContainer = LayersCard,
                DockedRowIndex = 6
            });

            _dockingManager.RegisterPanel(new PanelInfo
            {
                Id = "History",
                Title = "History",
                Icon = Icon.Clock,
                DockedContainer = HistoryCard,
                DockedRowIndex = 8
            });

            // Wire up undock events to use the docking manager
            PreviewCard.UndockRequested += OnPanelUndockRequested;
            PaletteCard.UndockRequested += OnPanelUndockRequested;
            TilesCard.UndockRequested += OnPanelUndockRequested;
            LayersCard.UndockRequested += OnPanelUndockRequested;
            HistoryCard.UndockRequested += OnPanelUndockRequested;

            // Wire up minimized changed events for dynamic row height adjustment
            PreviewCard.MinimizedChanged += OnPanelMinimizedChanged;
            PaletteCard.MinimizedChanged += OnPanelMinimizedChanged;
            TilesCard.MinimizedChanged += OnPanelMinimizedChanged;
            LayersCard.MinimizedChanged += OnPanelMinimizedChanged;
            HistoryCard.MinimizedChanged += OnPanelMinimizedChanged;

            // Wire up animation preview undock events
            AnimationPanel.AnimationPreviewUndockRequested += OnAnimationPreviewUndockRequested;
            AnimationPanel.AnimationPreviewDockRequested += OnAnimationPreviewDockRequested;

            // The drag bars between the sections
            WireSidebarSplitters();

            // Initialize row heights based on initial minimized states
            UpdateSidebarRowHeights();
        }

        // ====================================================================
        // PANEL COLLAPSE/EXPAND HANDLING
        // ====================================================================

        /// <summary>
        /// Called when a panel's minimized state changes.
        /// Updates the sidebar row heights to redistribute space.
        /// </summary>
        private void OnPanelMinimizedChanged(SectionCard card, bool isMinimized)
        {
            UpdateSidebarRowHeights();
        }

        /// <summary>
        /// Helper to check if a panel is currently docked.
        /// </summary>
        private bool IsPanelDocked(string panelId)
        {
            if (_dockingManager == null) return true;
            if (_dockingManager.Panels.TryGetValue(panelId, out var panel))
            {
                return panel.IsDocked;
            }
            return true; // Default to docked if not found
        }

        // ====================================================================
        // SIDEBAR ROWS: who gets how much height, and the bars that change it
        // ====================================================================
        // The five sections, top to bottom, with the gap under each of the first four. A gap
        // holds a SidebarRowSplitter: drag it and the section above trades height with the next
        // expanded section below.

        private static readonly string[] SidebarPanelIds = { "Preview", "Palette", "Tiles", "Layers", "History" };

        private const double SidebarPanelMinHeight = 60;
        private const double SidebarGapHeight = 6;

        /// <summary>
        /// Each section's share of the sidebar while it is expanded, as a star weight. All 1 until
        /// a bar is dragged; a drag turns them into the heights the sections then have, in pixels,
        /// so they still scale together when the window is resized. Kept here, not on the rows,
        /// because minimizing a section makes its row Auto and expanding it must bring its share back.
        /// Not saved between sessions.
        /// </summary>
        private readonly System.Collections.Generic.Dictionary<string, double> _sidebarWeights = new()
        {
            ["Preview"] = 1, ["Palette"] = 1, ["Tiles"] = 1, ["Layers"] = 1, ["History"] = 1
        };

        private RowDefinition? SidebarPanelRow(int i) => i switch
        {
            0 => PreviewRow, 1 => PaletteRow, 2 => TilesRow, 3 => LayersRow, 4 => HistoryRow, _ => null
        };

        private SectionCard? SidebarPanelCard(int i) => i switch
        {
            0 => PreviewCard, 1 => PaletteCard, 2 => TilesCard, 3 => LayersCard, 4 => HistoryCard, _ => null
        };

        private RowDefinition? SidebarGapRow(int i) => i switch
        {
            0 => PreviewSpacerRow, 1 => PaletteSpacerRow, 2 => TilesSpacerRow, 3 => LayersSpacerRow, _ => null
        };

        private SidebarRowSplitter? SidebarGapBar(int i) => i switch
        {
            0 => PreviewSpacer, 1 => PaletteSpacer, 2 => TilesSpacer, 3 => LayersSpacer, _ => null
        };

        /// <summary>Docked in the sidebar and not minimized: the section has a body, and a share of the height.</summary>
        private bool IsSidebarPanelExpanded(int i) =>
            IsPanelDocked(SidebarPanelIds[i]) && !(SidebarPanelCard(i)?.IsMinimized ?? false);

        /// <summary>The first expanded section below <paramref name="i"/>, or -1.</summary>
        private int NextExpandedSidebarPanel(int i)
        {
            for (int j = i + 1; j < SidebarPanelIds.Length; j++)
                if (IsSidebarPanelExpanded(j)) return j;
            return -1;
        }

        /// <summary>
        /// Updates the sidebar row heights based on each panel's docked and minimized state.
        /// Undocked panels get 0 height, minimized panels get Auto height,
        /// expanded panels share the remaining space with star sizing.
        /// </summary>
        /// <remarks>
        /// History is sized like the other four. It used to get an Auto row whenever it was
        /// docked, expanded or not, and an Auto row lets its content be any height: the list
        /// inside had no limit, never scrolled, ran off the bottom of the window, and built a
        /// row for every step in history instead of the dozen on screen, again on every change.
        /// That was the lag with the panel open, and why it grew with the length of the session.
        /// </remarks>
        private void UpdateSidebarRowHeights()
        {
            for (int i = 0; i < SidebarPanelIds.Length; i++)
            {
                var row = SidebarPanelRow(i);
                if (row == null) continue;

                if (!IsPanelDocked(SidebarPanelIds[i]))
                {
                    row.Height = new GridLength(0);
                    row.MinHeight = 0;
                }
                else if (SidebarPanelCard(i)?.IsMinimized ?? false)
                {
                    row.Height = GridLength.Auto;
                    row.MinHeight = 0;
                }
                else
                {
                    row.Height = new GridLength(_sidebarWeights[SidebarPanelIds[i]], GridUnitType.Star);
                    row.MinHeight = SidebarPanelMinHeight;
                }
            }

            // The gap under a section is there while that section is expanded, and it is a
            // working drag bar when there is an expanded section somewhere below to trade with.
            for (int i = 0; i < SidebarPanelIds.Length - 1; i++)
            {
                bool shown = IsSidebarPanelExpanded(i);

                var gapRow = SidebarGapRow(i);
                if (gapRow != null)
                    gapRow.Height = new GridLength(shown ? SidebarGapHeight : 0);

                var bar = SidebarGapBar(i);
                if (bar != null)
                {
                    bar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                    bar.IsActive = shown && NextExpandedSidebarPanel(i) >= 0;
                }
            }

            // Force the sidebar grid to recalculate layout
            if (RightSidebar != null)
            {
                RightSidebar.InvalidateMeasure();
                RightSidebar.InvalidateArrange();
                RightSidebar.UpdateLayout();
            }
        }

        // ── dragging a bar ─────────────────────────────────────────────────

        private int _sidebarDragAbove = -1, _sidebarDragBelow = -1;
        private double _sidebarDragAboveStart, _sidebarDragBelowStart;

        private void WireSidebarSplitters()
        {
            for (int i = 0; i < SidebarPanelIds.Length - 1; i++)
            {
                var bar = SidebarGapBar(i);
                if (bar == null) continue;
                bar.DragStarted += OnSidebarSplitterDragStarted;
                bar.Dragged += OnSidebarSplitterDragged;
                bar.DragCompleted += OnSidebarSplitterDragCompleted;
            }
        }

        private void OnSidebarSplitterDragStarted(SidebarRowSplitter bar)
        {
            _sidebarDragAbove = _sidebarDragBelow = -1;

            int gap = -1;
            for (int i = 0; i < SidebarPanelIds.Length - 1; i++)
                if (ReferenceEquals(SidebarGapBar(i), bar)) { gap = i; break; }
            if (gap < 0 || !IsSidebarPanelExpanded(gap)) return;

            int below = NextExpandedSidebarPanel(gap);
            if (below < 0) return;

            // From here the weights ARE the heights: every expanded section's weight becomes
            // the height it has now, so the layout does not move, and a pixel of drag is a pixel
            // taken from one row and given to the other.
            for (int i = 0; i < SidebarPanelIds.Length; i++)
            {
                if (!IsSidebarPanelExpanded(i)) continue;
                var row = SidebarPanelRow(i);
                if (row == null || row.ActualHeight <= 0) continue;
                _sidebarWeights[SidebarPanelIds[i]] = row.ActualHeight;
                row.Height = new GridLength(row.ActualHeight, GridUnitType.Star);
            }

            _sidebarDragAbove = gap;
            _sidebarDragBelow = below;
            _sidebarDragAboveStart = SidebarPanelRow(gap)?.ActualHeight ?? 0;
            _sidebarDragBelowStart = SidebarPanelRow(below)?.ActualHeight ?? 0;
        }

        private void OnSidebarSplitterDragged(SidebarRowSplitter bar, double dy)
        {
            if (_sidebarDragAbove < 0 || _sidebarDragBelow < 0) return;

            var above = SidebarPanelRow(_sidebarDragAbove);
            var below = SidebarPanelRow(_sidebarDragBelow);
            if (above == null || below == null) return;

            // The two rows keep their combined height; neither goes under the minimum.
            double total = _sidebarDragAboveStart + _sidebarDragBelowStart;
            if (total < SidebarPanelMinHeight * 2) return;

            double a = Math.Clamp(_sidebarDragAboveStart + dy, SidebarPanelMinHeight, total - SidebarPanelMinHeight);
            double b = total - a;

            _sidebarWeights[SidebarPanelIds[_sidebarDragAbove]] = a;
            _sidebarWeights[SidebarPanelIds[_sidebarDragBelow]] = b;
            above.Height = new GridLength(a, GridUnitType.Star);
            below.Height = new GridLength(b, GridUnitType.Star);
        }

        private void OnSidebarSplitterDragCompleted(SidebarRowSplitter bar)
        {
            _sidebarDragAbove = _sidebarDragBelow = -1;
        }

        // ====================================================================
        // ANIMATION PREVIEW DOCKING
        // ====================================================================

        private void OnAnimationPreviewUndockRequested()
        {
            // Prevent double-undocking
            if (_animationPreviewWindow != null) return;

            try
            {
                // Get the container from AnimationPanel
                var container = AnimationPanel.GetStagePreviewContainer();
                if (container == null) return;

                // Save the current column width
                var col = AnimationPanel.GetStagePreviewColumn();
                if (col.ActualWidth > 0)
                {
                    _animationPreviewColumnWidth = col.ActualWidth;
                }

                // Remove from parent
                var parent = container.Parent as Grid;
                if (parent != null)
                {
                    parent.Children.Remove(container);
                }

                // Hide the column and splitter in the animation panel
                AnimationPanel.GetStagePreviewColumn().Width = new GridLength(0);
                AnimationPanel.GetStagePreviewSplitterColumn().Width = new GridLength(0);

                // Also hide the splitter element if accessible
                if (AnimationPanel.FindName("StagePreviewSplitter") is UIElement splitter)
                {
                    splitter.Visibility = Visibility.Collapsed;
                }

                // Create floating window
                _animationPreviewWindow = new PanelWindow("AnimationPreview", "Animation Preview", container);
                _animationPreviewWindow.WindowClosing += OnAnimationPreviewWindowClosing;

                // Update state
                AnimationPanel.IsAnimationPreviewFloating = true;

                // Show window
                _animationPreviewWindow.Activate();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainWindow] ERROR undocking animation preview: {ex.Message}");
            }
        }

        private void OnAnimationPreviewDockRequested()
        {
            DockAnimationPreview();
        }

        private void OnAnimationPreviewWindowClosing(PanelWindow window)
        {
            // Only dock if this is our window (prevents issues with stale references)
            if (window == _animationPreviewWindow)
            {
                DockAnimationPreview();
            }
        }

        private void DockAnimationPreview()
        {
            if (_animationPreviewWindow == null) return;

            try
            {
                // Get the container back
                var container = _animationPreviewWindow.DetachContent() as Grid;
                
                // Unhook events first
                _animationPreviewWindow.WindowClosing -= OnAnimationPreviewWindowClosing;

                // Close the window
                try { _animationPreviewWindow.Close(); } catch { }
                _animationPreviewWindow = null;

                if (container == null) return;

                // Re-add to animation panel's canvas content grid
                // The container goes into row 1, column 2 of CanvasAnimationContent
                var canvasContent = AnimationPanel.FindName("CanvasAnimationContent") as Grid;
                if (canvasContent != null)
                {
                    Grid.SetRow(container, 1);
                    Grid.SetColumn(container, 2);
                    canvasContent.Children.Add(container);
                }

                // Show the splitter element
                if (AnimationPanel.FindName("StagePreviewSplitter") is UIElement splitter)
                {
                    splitter.Visibility = Visibility.Visible;
                }

                // Restore column widths
                AnimationPanel.GetStagePreviewColumn().Width = new GridLength(_animationPreviewColumnWidth);
                AnimationPanel.GetStagePreviewSplitterColumn().Width = new GridLength(6);

                // Update state
                AnimationPanel.IsAnimationPreviewFloating = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainWindow] ERROR docking animation preview: {ex.Message}");
            }
        }

        // ====================================================================
        // SIDEBAR PANEL DOCKING
        // ====================================================================

        private void OnPanelUndockRequested(SectionCard card)
        {
            if (_dockingManager == null)
            {
                System.Diagnostics.Debug.WriteLine($"[MainWindow] Undock requested but DockingManager is null for panel: {card.PanelId}");
                return;
            }

            System.Diagnostics.Debug.WriteLine($"[MainWindow] Undocking panel: {card.PanelId}");
            _dockingManager.UndockPanel(card.PanelId);
        }

        /// <summary>
        /// Called when the panel layout changes (dock/undock events).
        /// Updates sidebar row heights to redistribute space when panels are docked/undocked.
        /// </summary>
        private void OnPanelLayoutChanged()
        {
            if (_dockingManager == null) return;

            // Update row heights - this will collapse undocked panels and redistribute space
            UpdateSidebarRowHeights();

            System.Diagnostics.Debug.WriteLine($"[MainWindow] Panel layout changed. Docked count: {_dockingManager.DockedCount}");
        }

        /// <summary>
        /// Docks all floating panels back to the sidebar.
        /// </summary>
        private void DockAllPanels()
        {
            _dockingManager?.DockAll();
        }
    }
}
