using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FluentIcons.Common;
using FluentIcons.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Settings;
using PixlPunkt.UI.CanvasArea;
using PixlPunkt.UI.CanvasHost;
using static PixlPunkt.Core.Helpers.GraphicsStructHelper;
using PixlPunkt.UI.CanvasHost.Selection;
using PixlPunkt.UI.Dialogs;
using PixlPunkt.UI.Helpers;
using Windows.Graphics;
using Windows.Storage;

namespace PixlPunkt.UI
{
    /// <summary>
    /// Partial class for tab and document management:
    /// - Tab creation and headers
    /// - Document window detachment
    /// - Host attachment/detachment
    /// - Tab event handlers
    /// </summary>
    public sealed partial class PixlPunktMainWindow : Window
    {
        //////////////////////////////////////////////////////////////////
        // DETACHED DOCUMENT WINDOWS
        //////////////////////////////////////////////////////////////////

        private readonly Dictionary<CanvasDocument, DocumentWindow> _docWindows = [];

        //////////////////////////////////////////////////////////////////
        // TAB CREATION
        //////////////////////////////////////////////////////////////////

        /// <param name="doc">The document the tab is for.</param>
        /// <param name="existing">
        /// The workspace to put in the tab when the document already has one: a popped-out tab
        /// coming back (<see cref="DockWorkspaceAsTab"/>). Null builds a new workspace.
        /// </param>
        private TabViewItem MakeTab(CanvasDocument doc, DocumentWorkspaceHost? existing = null)
        {
            var workspaceHost = existing ?? new DocumentWorkspaceHost(doc, _palette);
            if (existing == null)
            {
                // Hooked once per workspace, and it keeps them wherever it goes (tab or window).
                workspaceHost.VoxelPaneVisibilityChanged += _ => UpdateGlobalToolRailMode();
                workspaceHost.VoxelPaneActiveChanged += active =>
                {
                    if (active) MakeDocumentCurrent(workspaceHost);
                    UpdateGlobalToolRailMode();
                };
                // Click into a canvas and its document is the current one.
                workspaceHost.CanvasHost.CanvasInteracted += () => MakeDocumentCurrent(workspaceHost);
            }
            var host = workspaceHost.CanvasHost;
            // Determine effective theme: prefer runtime-forced value, fall back to persisted setting, then to system
            var effectiveTheme = _stripeForcedTheme ?? (AppSettings.Instance.StripeTheme != StripeThemeChoice.System
                ? (AppSettings.Instance.StripeTheme == StripeThemeChoice.Light ? ElementTheme.Light : ElementTheme.Dark)
                : Root.ActualTheme);
            host.UpdateTransparencyPatternForTheme(effectiveTheme);
            var tab = new TabViewItem { Content = workspaceHost };
            tab.Header = MakeTabHeader(doc, tab);

            var flyout = new MenuFlyout();
            var miDetach = new MenuFlyoutItem { Text = "Open in New Window" };
            miDetach.Click += (_, __) => DetachTabToWindow(tab, doc);
            var miDuplicate = new MenuFlyoutItem { Text = "Duplicate in New Window" };
            miDuplicate.Click += (_, __) => OpenDocInWindow(doc);
            var miVoxel = new MenuFlyoutItem { Text = "Toggle Voxel Workspace" };
            miVoxel.Click += (_, __) => GetDocumentWorkspaceHost(tab)?.ToggleVoxelPane();
            var miVoxelPopOut = new MenuFlyoutItem { Text = "Pop Out Voxel Workspace" };
            miVoxelPopOut.Click += (_, __) => GetDocumentWorkspaceHost(tab)?.PopOutVoxelPane(this);
            // The canvas half of the tab, the mirror of the two voxel entries: collapse it so the
            // voxel workspace has the whole tab, or pull it out into its own window. Both need the
            // voxel workspace open, so they say what state they are in when the menu opens.
            var miCanvasCollapse = new MenuFlyoutItem { Text = "Collapse Canvas (Voxel Only)" };
            miCanvasCollapse.Click += (_, __) => GetDocumentWorkspaceHost(tab)?.ToggleCanvasPaneCollapsed();
            var miCanvasPopOut = new MenuFlyoutItem { Text = "Pop Out Canvas" };
            miCanvasPopOut.Click += (_, __) =>
            {
                var ws = GetDocumentWorkspaceHost(tab);
                if (ws == null) return;
                if (ws.IsCanvasPanePoppedOut) ws.DockCanvasPane();
                else ws.PopOutCanvasPane(this);
            };
            flyout.Opening += (_, __) =>
            {
                var ws = GetDocumentWorkspaceHost(tab);
                bool voxelOpen = ws?.IsVoxelPaneVisible == true;
                bool canvasOut = ws?.IsCanvasPanePoppedOut == true;
                miCanvasCollapse.IsEnabled = voxelOpen && !canvasOut;
                miCanvasCollapse.Text = ws?.IsCanvasPaneCollapsed == true ? "Show Canvas Again" : "Collapse Canvas (Voxel Only)";
                miCanvasPopOut.Text = canvasOut ? "Dock Canvas Back" : "Pop Out Canvas";
            };
            flyout.Items.Add(miDetach);
            flyout.Items.Add(miDuplicate);
            flyout.Items.Add(new MenuFlyoutSeparator());
            flyout.Items.Add(miVoxel);
            flyout.Items.Add(miVoxelPopOut);
            flyout.Items.Add(new MenuFlyoutSeparator());
            flyout.Items.Add(miCanvasCollapse);
            flyout.Items.Add(miCanvasPopOut);
            tab.ContextFlyout = flyout;
            return tab;
        }

        private Grid MakeTabHeader(CanvasDocument doc, TabViewItem ownerTab)
        {
            var grid = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = doc.Name ?? "Canvas",
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 0);

            var tearBtn = new Button
            {
                Content = "?",
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)Application.Current.Resources["ButtonRevealStyle"]
            };
            ToolTipService.SetToolTip(tearBtn, "Open in new window");
            tearBtn.Click += (_, __) => DetachTabToWindow(ownerTab, doc);
            tearBtn.Content = new FluentIcon { Icon = Icon.Open };
            Grid.SetColumn(tearBtn, 1);

            grid.Children.Add(title);
            grid.Children.Add(tearBtn);
            return grid;
        }

        //////////////////////////////////////////////////////////////////
        // DOCUMENT WINDOW MANAGEMENT
        //////////////////////////////////////////////////////////////////

        /// <summary>
        /// Opens a second view of a document that keeps its tab (the canvas alone), or brings
        /// that window forward. Moving the tab itself out is <see cref="DetachTabToWindow"/>.
        /// </summary>
        private void OpenDocInWindow(CanvasDocument doc)
        {
            if (_docWindows.TryGetValue(doc, out var existing))
            {
                existing.Activate();
                return;
            }

            var win = new DocumentWindow(doc, _palette, _toolState);
            // Apply current forced/system stripe theme to detached document window host
            try
            {
                var effective = _stripeForcedTheme ?? Root.ActualTheme;
                win.Host.UpdateTransparencyPatternForTheme(effective);
                if (_stripeForcedTheme != null)
                {
                    // if forced, also set the host control theme so controls match
                    win.Host.RequestedTheme = _stripeForcedTheme.Value;
                }
            }
            catch { }
            _docWindows[doc] = win;
            void OnWindowClosed(object s, WindowEventArgs args)
            {
                _docWindows.Remove(doc);
                win.Closed -= OnWindowClosed;
            }
            win.Closed += OnWindowClosed;
            win.Activate();
        }

        /// <summary>
        /// Moves a tab out of the strip into a window of its own, taking the tab's own workspace
        /// with it. Closing that window brings it back (see PixlPunktMainWindow.PoppedTabs.cs).
        /// </summary>
        private void DetachTabToWindow(TabViewItem tab, CanvasDocument doc)
        {
            var leaving = GetDocumentWorkspaceHost(tab);
            if (leaving == null) return;

            // Let go of it as the current document here, while it is certain which host that is:
            // the tab strip may report the selection change before or after the tab is emptied.
            if (ReferenceEquals(CurrentHost, leaving.CanvasHost))
            {
                leaving.CanvasHost.CommitSelection();
                DetachHost(leaving.CanvasHost);
            }

            DocsTab.TabItems.Remove(tab);
            tab.Content = null;                 // the workspace is about to have another parent
            tab.ContextFlyout = null;
            // One turn of the dispatcher, so the tab strip has let go of the workspace before a
            // window takes it.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => OpenTabWindow(doc, leaving));
            if (DocsTab.TabItems.Count == 0)
            {
                LayersPanel.Bind(null);
                TilePanel.Bind(null, null);
                UpdateBottomPaneForDocument(null);
                AnimationPanel.Bind(null);
            }
        }

        //////////////////////////////////////////////////////////////////
        // TAB EVENT HANDLERS
        //////////////////////////////////////////////////////////////////

        private async void DocsTab_AddTabButtonClick(TabView sender, object args)
        {
            await ShowNewCanvasDialogAsync();
            UpdateAddButtonOffset(DocsTab);
        }

        /// <summary>
        /// The one New Canvas flow (Ctrl+N, File menu, tab "+"). Create makes the canvas the
        /// dialog describes; From Clipboard makes one the size of the clipboard image with the
        /// dialog's name.
        /// </summary>
        private async Task ShowNewCanvasDialogAsync()
        {
            var dlg = new NewCanvasDialog { XamlRoot = MainXamlRoot };
            var res = await ShowDialogGuardedAsync(dlg);
            if (res == ContentDialogResult.Primary)
            {
                CreateAndOpenCanvas(dlg.GetResult());
                UpdateSessionState();
            }
            else if (res == ContentDialogResult.Secondary)
            {
                await CreateCanvasFromClipboardAsync(dlg.GetResult().Name);
            }
        }

        /// <summary>
        /// Creates and opens a canvas from a NewCanvasResult.
        /// Handles special templates like BrushCanvasTemplate.
        /// </summary>
        private CanvasViewHost? CreateAndOpenCanvas(NewCanvasResult result)
        {
            // Ensure the app-wide stripe/theme choice is applied before creating a new host
            try
            {
                SetStripeTheme(AppSettings.Instance.StripeTheme);
            }
            catch { }

            // Generate unique name if using default "NewCanvas" name
            string canvasName = result.Name;
            if (string.IsNullOrWhiteSpace(canvasName) || canvasName == "NewCanvas")
            {
                canvasName = $"NewCanvas{_newCanvasCounter++}";
            }

            int pxW = result.TileSize.Width * result.TileCounts.Width;
            int pxH = result.TileSize.Height * result.TileCounts.Height;
            var doc = new CanvasDocument(canvasName, pxW, pxH, result.TileSize, result.TileCounts);

            // For brush templates, we use a single layer (16x16 canvas)
            // No special layer setup needed - default layer works

            return OpenPreparedDocument(doc);
        }

        /// <summary>
        /// Applies the defaults every new document gets, registers it and opens it in a tab.
        /// Shared by New Canvas and New Font so the two cannot drift apart.
        /// </summary>
        private CanvasViewHost? OpenPreparedDocument(CanvasDocument doc)
        {
            doc.CanvasAnimationState.ApplyDefaults();
            doc.TileAnimationState.ApplyDefaults();

            _workspace.Add(doc);
            _documentPaths[doc] = null;
            _autoSave.RegisterDocument(doc);

            var tab = MakeTab(doc);
            DocsTab.TabItems.Add(tab);

            // Defer selection to ensure tab is fully in visual tree (fixes Release build timing issue)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                DocsTab.SelectedItem = tab;
            });

            return GetCanvasHostFromTab(tab);
        }

        /// <summary>
        /// Builds a glyph sheet from the New Font dialog: the em box becomes the tile size, the
        /// characters are laid into cells in order, and the baseline and cap-height guides start
        /// at sensible rows.
        /// </summary>
        private CanvasViewHost? CreateAndOpenFont(PixlPunkt.UI.Dialogs.NewFontResult result)
        {
            try { SetStripeTheme(AppSettings.Instance.StripeTheme); } catch { }

            string chars = result.Characters ?? string.Empty;
            if (chars.Length == 0) return null;

            int emW = Math.Max(1, result.EmSize.Width);
            int emH = Math.Max(1, result.EmSize.Height);
            int cellW = Math.Max(emW, result.CellSize.Width);
            int cellH = Math.Max(emH, result.CellSize.Height);
            int cols = Math.Max(1, result.Columns);
            int rows = Math.Max(1, (chars.Length + cols - 1) / cols);

            string name = string.IsNullOrWhiteSpace(result.Name) ? $"NewFont{_newCanvasCounter++}" : result.Name;
            var doc = new CanvasDocument(name, cols * cellW, rows * cellH, CreateSize(cellW, cellH), CreateSize(cols, rows));

            var font = doc.FontState;
            font.HasState = true;
            font.FamilyName = name;
            font.Monospace = result.Monospace;
            font.SetEmBox(emW, emH, cellW, cellH);
            font.SetDefaultGuides(cellH);
            for (int i = 0; i < chars.Length; i++)
                font.GetOrAdd(chars[i]).CellIndex = i;

            return OpenPreparedDocument(doc);
        }

        /// <summary>
        /// Creates a volumetric project: a sheet of face tiles and nothing built yet.
        /// </summary>
        /// <remarks>
        /// No model is created. The workspace builds one from the faces once they are painted,
        /// which is how the voxel workspace already behaves and avoids handing over a solid cube
        /// nobody asked for.
        /// </remarks>
        private CanvasViewHost? CreateAndOpenVolumetric(PixlPunkt.UI.Dialogs.NewVolumetricResult result)
        {
            try { SetStripeTheme(AppSettings.Instance.StripeTheme); } catch { }

            int tileW = Math.Max(2, result.TileSize.Width);
            int tileH = Math.Max(2, result.TileSize.Height);

            int sets = Math.Max(1, result.SetCount);
            var cells = FaceCells(result.SixFaces, result.CrossLayout);

            int cols = result.CrossLayout ? 4 : 3;
            int rowsPerSet = result.SixFaces ? (result.CrossLayout ? 3 : 2) : 1;
            int rows = rowsPerSet * sets;

            string name = string.IsNullOrWhiteSpace(result.Name) ? $"Volumetric{_newCanvasCounter++}" : result.Name;
            var doc = new CanvasDocument(name, cols * tileW, rows * tileH, CreateSize(tileW, tileH), CreateSize(cols, rows));

            var volumetric = doc.VolumetricState;
            volumetric.HasState = true;
            volumetric.ProjectName = name;
            volumetric.Kind = result.Kind;

            var faceTiles = CreateVolumetricFaceTiles(doc, cells, sets, rowsPerSet, cols, rows);
            ApplyVolumetricFaceMapping(doc, faceTiles, result.SixFaces);

            return OpenPreparedDocument(doc);
        }

        /// <summary>
        /// Where each face sits on the sheet, as a column and row inside one set, in face order.
        /// </summary>
        /// <remarks>
        /// The cross is the cube unfolded: left, front, right and back across the middle with top
        /// above the front and bottom below it. It costs a wider sheet with four empty cells, and
        /// buys faces that touch along the seam they actually share, so a line can be drawn from
        /// one face onto its neighbour without guessing where it comes out.
        /// </remarks>
        private static (int Col, int Row)[] FaceCells(bool sixFaces, bool cross)
        {
            // Face order throughout: front, back, left, right, top, bottom.
            if (!sixFaces)
                return [(0, 0), (1, 0), (2, 0)];   // front, side, top

            if (!cross)
                return [(0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (2, 1)];

            return [(1, 1), (3, 1), (0, 1), (2, 1), (1, 0), (1, 2)];
        }

        /// <summary>
        /// Creates one blank tile per face and lays them out on the canvas in sheet order.
        /// </summary>
        /// <remarks>
        /// A volumetric project is useless without tiles, since the faces are chosen from the tile
        /// set rather than from the canvas, so an empty set means empty face pickers and nothing to
        /// build from.
        /// </remarks>
        private static List<int> CreateVolumetricFaceTiles(
            CanvasDocument doc, (int Col, int Row)[] cells, int sets, int rowsPerSet, int columns, int rows)
        {
            var ids = new List<int>(cells.Length * sets);
            if (doc.TileSet is null) return ids;

            int stride = doc.TileSize.Width * doc.TileSize.Height * 4;

            // The mapping is made on demand, so a fresh document has none. Reading the property
            // instead of asking for one left every placement silently doing nothing, which is why
            // the tiles turned up in the panel but never on the canvas.
            var mapping = doc.ActiveLayer?.GetOrCreateTileMapping(columns, rows);

            for (int set = 0; set < sets; set++)
            {
                foreach (var (col, row) in cells)
                {
                    int id = doc.TileSet.AddTile(new byte[stride]);
                    ids.Add(id);

                    // Placed where that face belongs on the sheet, so the layout means something
                    // rather than the tiles sitting in the panel out of sight.
                    mapping?.SetTileId(col, (set * rowsPerSet) + row, id);
                }
            }

            return ids;
        }

        /// <summary>
        /// Points the face pickers at the tiles that were just made, and puts the workspace into the
        /// face mode that was asked for.
        /// </summary>
        /// <remarks>
        /// Written to the preview state as well as the workspace state, because the workspace UI
        /// still restores its face mode and tile choices from the preview state. Setting only the
        /// newer one leaves the pickers empty and the mode on whatever it was.
        /// </remarks>
        private static void ApplyVolumetricFaceMapping(CanvasDocument doc, List<int> faceTiles, bool sixFaces)
        {
            int faceMode = sixFaces ? 1 : 0;

            var workspace = doc.VoxelWorkspace;
            workspace.HasState = true;
            workspace.FaceModeIndex = faceMode;
            workspace.VoxelPaneVisible = true;

            var preview = doc.VoxelPreviewState;
            preview.HasState = true;
            preview.FaceModeIndex = faceMode;

            int At(int index) => index < faceTiles.Count ? faceTiles[index] : -1;

            if (sixFaces)
            {
                // Sheet order: front, back, left on the first row, right, top, bottom on the second.
                workspace.FrontTileId6 = preview.FrontTileId6 = At(0);
                workspace.BackTileId6 = preview.BackTileId6 = At(1);
                workspace.LeftTileId6 = preview.LeftTileId6 = At(2);
                workspace.RightTileId6 = preview.RightTileId6 = At(3);
                workspace.TopTileId6 = preview.TopTileId6 = At(4);
                workspace.BottomTileId6 = preview.BottomTileId6 = At(5);
            }
            else
            {
                workspace.FrontTileId3 = preview.FrontTileId3 = At(0);
                workspace.SideTileId3 = preview.SideTileId3 = At(1);
                workspace.TopTileId3 = preview.TopTileId3 = At(2);
            }
        }

        /// <summary>
        /// Creates a canvas exactly the size of the clipboard image, as one tile of that size,
        /// and pastes the clipboard into it at the origin, so copy → new → paste needs no
        /// positioning.
        /// </summary>
        private async void File_NewFromClipboard_Click(object sender, RoutedEventArgs e)
            => await CreateCanvasFromClipboardAsync("NewCanvas");

        private async Task CreateCanvasFromClipboardAsync(string name)
        {
            if (SelectionClipboard.ClipboardSize is not { } size)
            {
                await ShowDialogGuardedAsync(new ContentDialog
                {
                    XamlRoot = MainXamlRoot,
                    Title = "Clipboard Empty",
                    Content = "Copy or cut a selection first.",
                    CloseButtonText = "OK"
                });
                return;
            }

            var host = CreateAndOpenCanvas(new NewCanvasResult(name, CreateSize(size.w, size.h), CreateSize(1, 1), null));
            if (host == null) return;

            // Runs after the deferred tab selection above has attached the host (same priority, FIFO).
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                host.PasteClipboardAt(0, 0);
                UpdateHistoryUI();
            });
            UpdateSessionState();
        }

        /// <summary>
        /// Legacy overload for backward compatibility.
        /// </summary>
        private void CreateAndOpenCanvas(string name, SizeInt32 tileSize, SizeInt32 tileCounts)
        {
            CreateAndOpenCanvas(new NewCanvasResult(name, tileSize, tileCounts, null));

            // Update session state when new document is created
            UpdateSessionState();
        }

        private void DocsTab_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.RemovedItems.Count > 0 &&
                e.RemovedItems[0] is TabViewItem oldTab &&
                GetCanvasHostFromTab(oldTab) is CanvasViewHost oldHost)
            {
                oldHost.CommitSelection();
                // Only if it is the current one: with a popped-out tab current, the tab that was
                // selected here is not what the panels are bound to, and detaching it would
                // unbind them from the document that is.
                if (ReferenceEquals(CurrentHost, oldHost))
                    DetachHost(oldHost);
            }

            if (DocsTab.SelectedItem is TabViewItem newTab &&
                GetCanvasHostFromTab(newTab) is CanvasViewHost newHost)
            {
                // Picking a tab makes it the current document, whatever was (a popped-out tab).
                if (CurrentHost is { } current && !ReferenceEquals(current, newHost))
                    DetachHost(current);
                AttachHost(newHost);
            }
            else if (FindTabWindow(CurrentHost) != null)
            {
                // No tab is selected, and the current document is in a window of its own: it stays.
            }
            else
            {
                CurrentHost = null;
                LayersPanel.Bind(null);
                TilePanel.Bind(null, null);
                UpdateBottomPaneForDocument(null);
                AnimationPanel.Bind(null);
            }
            UpdateHistoryUI();
            UpdateGlobalToolRailMode();

            // Update session state when active document changes
            UpdateSessionState();
        }

        private async void DocsTab_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
        {
            if (args.Item is not TabViewItem tab || GetCanvasHostFromTab(tab) is not CanvasViewHost host)
                return;

            var doc = host.Document;

            // Check for unsaved changes
            if (doc.IsDirty)
            {
                var result = await PromptSaveChangesAsync(doc);

                if (result == SaveChangesResult.Cancel)
                {
                    // User cancelled - don't close the tab
                    return;
                }

                if (result == SaveChangesResult.Save)
                {
                    // Try to save the document
                    var saved = await TrySaveDocumentAsync(doc);
                    if (!saved)
                    {
                        // Save failed or cancelled - don't close the tab
                        return;
                    }
                }
                // SaveChangesResult.DontSave - proceed with closing without saving
            }

            // Proceed with closing the tab
            _autoSave.UnregisterDocument(doc);
            _documentPaths.Remove(doc);
            _workspace.Close(doc);

            GetDocumentWorkspaceHost(tab)?.DockVoxelPane();   // closes a popped-out voxel window
            GetDocumentWorkspaceHost(tab)?.DockCanvasPane();  // and a pulled-out canvas window
            // Clean up auto-save tracking for session state
            OnDocumentClosed(doc);

            sender.TabItems.Remove(args.Item);

            if (DocsTab.TabItems.Count == 0)
            {
                LayersPanel.Bind(null);
                TilePanel.Bind(null, null);
                UpdateBottomPaneForDocument(null);
                AnimationPanel.Bind(null);
            }
            UpdateGlobalToolRailMode();
            UpdateAddButtonOffset(DocsTab);

            // Update session state when document is closed
            UpdateSessionState();
        }

        //////////////////////////////////////////////////////////////////
        // UNSAVED CHANGES PROMPTS
        //////////////////////////////////////////////////////////////////

        private enum SaveChangesResult
        {
            Save,
            DontSave,
            Cancel
        }

        /// <summary>
        /// Prompts the user to save changes for a single document.
        /// </summary>
        private async Task<SaveChangesResult> PromptSaveChangesAsync(CanvasDocument doc)
        {
            var dlg = new ContentDialog
            {
                XamlRoot = MainXamlRoot,
                Title = "Unsaved Changes",
                Content = $"\"{doc.Name ?? "Untitled"}\" has unsaved changes.\n\nDo you want to save before closing?",
                PrimaryButtonText = "Save",
                SecondaryButtonText = "Don't Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            var result = await ShowDialogGuardedAsync(dlg);

            return result switch
            {
                ContentDialogResult.Primary => SaveChangesResult.Save,
                ContentDialogResult.Secondary => SaveChangesResult.DontSave,
                _ => SaveChangesResult.Cancel
            };
        }

        /// <summary>
        /// Attempts to save a document, using Save As if no path exists.
        /// Returns true if save succeeded, false if cancelled or failed.
        /// </summary>
        private async Task<bool> TrySaveDocumentAsync(CanvasDocument doc)
        {
            var existingPath = _documentPaths.TryGetValue(doc, out var p) ? p : null;

            if (string.IsNullOrEmpty(existingPath))
            {
                // No existing path - need Save As dialog
                return await TrySaveDocumentAsAsync(doc);
            }

            // Save to existing path
            try
            {
                DocumentIO.Save(doc, existingPath);
                doc.MarkSaved();
                TrackRecent(existingPath);  // Track in recent documents
                return true;
            }
            catch
            {
                // Save failed
                return false;
            }
        }

        /// <summary>
        /// Shows Save As dialog for a document.
        /// Returns true if save succeeded, false if cancelled or failed.
        /// </summary>
        private async Task<bool> TrySaveDocumentAsAsync(CanvasDocument doc)
        {
            var savePicker = WindowHost.CreateFileSavePicker(this, doc.Name ?? "Untitled", DocumentIO.ExtensionFor(doc));

            var file = await savePicker.PickSaveFileAsync();
            if (file is null)
                return false;

            try
            {
                using var stream = await file.OpenStreamForWriteAsync();
                stream.SetLength(0);
                DocumentIO.Save(doc, stream);
                await stream.FlushAsync();

                _documentPaths[doc] = file.Path;
                doc.MarkSaved();
                doc.Name = System.IO.Path.GetFileNameWithoutExtension(file.Path);
                UpdateTabHeaderForDocument(doc);
                TrackRecent(file.Path);  // Track in recent documents
                return true;
            }
            catch
            {
                return false;
            }
        }

        //////////////////////////////////////////////////////////////////
        // CANVAS HOST ATTACH / DETACH
        //////////////////////////////////////////////////////////////////

        private void AttachHost(CanvasViewHost host)
        {
            if (CurrentHost != null)
                CurrentHost.ForegroundSampledLive -= OnHostForegroundSampledLive;

            CurrentHost = host;
            CurrentHost.BindToolState(_toolState, _palette);
            CurrentHost.ForegroundSampledLive += OnHostForegroundSampledLive;
            CurrentHost.BackgroundSampledLive += OnHostBackgroundSampledLive;
            CurrentHost.HistoryStateChanged += Host_HistoryStateChanged;

            PreviewControl?.Attach(CurrentHost);
            HistoryPanel.Bind(CurrentHost);
            LayersPanel.Bind(host.Document);
            TilePanel.Bind(host.Document, _toolState, _palette);
            GlyphStrip.PreviewRequested -= OpenFontPreview;
            GlyphStrip.PreviewRequested += OpenFontPreview;
            UpdateBottomPaneForDocument(host);
            AnimationPanel.Bind(host.Document);
            AnimationPanel.BindToolState(_toolState, _palette);
            AnimationPanel.BindCanvasHost(host);

            // Wire up text input focus events for shortcut suppression
            AnimationPanel.TextInputFocused -= OnAnimationPanelTextInputFocused;
            AnimationPanel.TextInputUnfocused -= OnAnimationPanelTextInputUnfocused;
            AnimationPanel.TextInputFocused += OnAnimationPanelTextInputFocused;
            AnimationPanel.TextInputUnfocused += OnAnimationPanelTextInputUnfocused;

            // Wire up animation panel interaction tracking (for keyboard shortcut routing)
            AnimationPanel.Interacted -= OnAnimationPanelInteracted;
            AnimationPanel.Interacted += OnAnimationPanelInteracted;

            // Wire up canvas host interaction tracking (clears animation panel focus)
            host.CanvasInteracted -= OnCanvasInteracted;
            host.CanvasInteracted += OnCanvasInteracted;

            // Wire up canvas animation frame change to refresh the main canvas
            AnimationPanel.CanvasAnimationFrameChanged -= OnCanvasAnimationFrameChanged;
            AnimationPanel.CanvasAnimationFrameChanged += OnCanvasAnimationFrameChanged;

            // Wire up canvas animation layer selection (bidirectional sync with LayersPanel)
            AnimationPanel.CanvasLayerSelected -= OnCanvasAnimationLayerSelected;
            AnimationPanel.CanvasLayerSelected += OnCanvasAnimationLayerSelected;

            // Wire up animation mode changes (to show/hide stage overlay)
            AnimationPanel.ModeChanged -= OnAnimationModeChanged;
            AnimationPanel.ModeChanged += OnAnimationModeChanged;

            // Wire up stage selection (for stage dragging on canvas)
            AnimationPanel.StageSelectionChanged -= OnStageSelectionChanged;
            AnimationPanel.StageSelectionChanged += OnStageSelectionChanged;

            // Set initial animation mode on host
            host.SetAnimationMode(AnimationPanel.CurrentMode);

            // Provide access to all open documents for tile import feature
            TilePanel.OpenDocumentsProvider = () => _workspace.Documents;

            // Unsubscribe previous handler to prevent accumulation
            if (_layersPanelSelectionHandler != null)
            {
                LayersPanel.SelectionChangedUiIndex -= _layersPanelSelectionHandler;
            }

            // Create and store new handler for this host
            _layersPanelSelectionHandler = internalIndex =>
            {
                host.Document.SetActiveLayer(internalIndex);
                // Sync selection to AnimationPanel
                AnimationPanel.OnActiveLayerChanged();
            };
            LayersPanel.SelectionChangedUiIndex += _layersPanelSelectionHandler;

            // Also sync when document's active layer changes (from any source)
            host.Document.ActiveLayerChanged -= OnDocumentActiveLayerChanged;
            host.Document.ActiveLayerChanged += OnDocumentActiveLayerChanged;

            UpdateHistoryUI();
        }

        private void DetachHost(CanvasViewHost host)
        {
            host.ForegroundSampledLive -= OnHostForegroundSampledLive;
            host.BackgroundSampledLive -= OnHostBackgroundSampledLive;
            host.HistoryStateChanged -= Host_HistoryStateChanged;
            host.Document.ActiveLayerChanged -= OnDocumentActiveLayerChanged;
            host.CanvasInteracted -= OnCanvasInteracted;

            // Unsubscribe layer selection handler to prevent memory leak
            if (_layersPanelSelectionHandler != null)
            {
                LayersPanel.SelectionChangedUiIndex -= _layersPanelSelectionHandler;
                _layersPanelSelectionHandler = null;
            }

            // Unsubscribe animation panel text input focus events
            AnimationPanel.TextInputFocused -= OnAnimationPanelTextInputFocused;
            AnimationPanel.TextInputUnfocused -= OnAnimationPanelTextInputUnfocused;

            // Unsubscribe animation panel interaction tracking
            AnimationPanel.Interacted -= OnAnimationPanelInteracted;

            // Unsubscribe canvas animation frame change event
            AnimationPanel.CanvasAnimationFrameChanged -= OnCanvasAnimationFrameChanged;

            // Unsubscribe canvas animation layer selection
            AnimationPanel.CanvasLayerSelected -= OnCanvasAnimationLayerSelected;

            // Unsubscribe animation mode and stage selection events
            AnimationPanel.ModeChanged -= OnAnimationModeChanged;
            AnimationPanel.StageSelectionChanged -= OnStageSelectionChanged;

            if (CurrentHost == host)
                CurrentHost = null;

            PreviewControl?.Detach();
            LayersPanel.Bind(null);
            TilePanel.Bind(null, null, null);
            UpdateBottomPaneForDocument(null);
            AnimationPanel.Bind(null);
        }

        private void OnHostForegroundSampledLive(uint bgra) => PalettePanel.Service?.SetForeground(bgra);
        private void OnHostBackgroundSampledLive(uint bgra) => PalettePanel.Service?.SetBackground(bgra);

        /// <summary>
        /// Called when canvas animation frame changes - refreshes the main canvas to show the new frame.
        /// </summary>
        private void OnCanvasAnimationFrameChanged(int frameIndex)
        {
            // Recomposite and invalidate the canvas to show the updated layer states
            CurrentHost?.Document?.CompositeTo(CurrentHost.Document.Surface);
            CurrentHost?.InvalidateCanvas();
        }

        /// <summary>
        /// Called when a layer is selected in the canvas animation timeline.
        /// Syncs the selection to the document and LayersPanel.
        /// </summary>
        private void OnCanvasAnimationLayerSelected(Guid layerId)
        {
            if (CurrentHost?.Document == null) return;

            var doc = CurrentHost.Document;

            // Find the layer by ID and set it as active
            var flattenedLayers = doc.GetFlattenedLayers();
            for (int i = 0; i < flattenedLayers.Count; i++)
            {
                if (flattenedLayers[i].Id == layerId)
                {
                    // Use internal index (GetFlattenedLayers returns bottom-to-top order)
                    doc.SetActiveLayer(i);
                    break;
                }
            }
        }

        /// <summary>
        /// Called when the document's active layer changes from any source.
        /// Syncs the selection to the AnimationPanel.
        /// </summary>
        private void OnDocumentActiveLayerChanged()
        {
            AnimationPanel.OnActiveLayerChanged();
        }

        /// <summary>
        /// Called when animation mode changes (Tile vs Canvas).
        /// Updates the canvas host to show/hide stage overlay.
        /// </summary>
        private void OnAnimationModeChanged(Animation.AnimationMode mode)
        {
            CurrentHost?.SetAnimationMode(mode);
        }

        /// <summary>
        /// Called when stage selection changes in the animation timeline.
        /// Updates the canvas host to enable/disable stage interaction.
        /// </summary>
        private void OnStageSelectionChanged(bool selected)
        {
            CurrentHost?.SetStageSelected(selected);
        }

        /// <summary>
        /// Suspends tool shortcuts when text input in animation panel gets focus.
        /// </summary>
        private void OnAnimationPanelTextInputFocused() => SuspendToolAccelerators(true);

        /// <summary>
        /// Restores tool shortcuts when text input in animation panel loses focus.
        /// </summary>
        private void OnAnimationPanelTextInputUnfocused() => SuspendToolAccelerators(false);

        /// <summary>
        /// Called when the user interacts with the animation panel.
        /// Sets focus mode so keyboard shortcuts control animation.
        /// </summary>
        private void OnAnimationPanelInteracted()
        {
            SetAnimationPanelFocus(true);
        }

        /// <summary>
        /// Called when the user interacts with the canvas.
        /// Clears animation panel focus so keyboard shortcuts control pan/selection.
        /// </summary>
        private void OnCanvasInteracted()
        {
            SetAnimationPanelFocus(false);
        }

        private static DocumentWorkspaceHost? GetDocumentWorkspaceHost(TabViewItem? tab)
            => tab?.Content as DocumentWorkspaceHost;

        private static CanvasViewHost? GetCanvasHostFromTab(TabViewItem? tab)
        {
            if (tab == null) return null;

            if (tab.Content is DocumentWorkspaceHost workspaceHost)
                return workspaceHost.CanvasHost;

            return tab.Content as CanvasViewHost;
        }

        /// <summary>The current document's workspace: a popped-out tab's when that is the one being worked in.</summary>
        private DocumentWorkspaceHost? GetActiveDocumentWorkspaceHost()
            => FindTabWindow(CurrentHost)?.Workspace
               ?? (DocsTab.SelectedItem is TabViewItem tab ? GetDocumentWorkspaceHost(tab) : null);
    }
}

