using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Logging;
using PixlPunkt.UI.CanvasArea;
using PixlPunkt.UI.CanvasHost;

namespace PixlPunkt.UI
{
    /// <summary>
    /// Document tabs that have been popped out into windows of their own, and the one rule that
    /// makes them (and the pane pop-outs) full citizens: the document last clicked into is the
    /// current one, wherever it is sitting.
    /// </summary>
    /// <remarks>
    /// 26 Dec 2026, Chad: "closing a popped out tab closes the document, doesnt ask to save and
    /// cant take keyboard shortcuts for tool swaps ... popped out tabs should look more like the
    /// way the voxel standalone one is, and closing a undocked(popped out tab) redocks it. and
    /// then a way to figure out the getting shortcuts in the popped window."
    /// <list type="bullet">
    /// <item>A tab moves out WHOLE (<see cref="DocumentTabWindow"/>): the same workspace object,
    /// so nothing about the view is lost, into a window with nothing else in it.</item>
    /// <item>Closing that window docks the tab again. The document is never closed from there,
    /// so there is nothing to ask about saving.</item>
    /// <item>Keys pressed in any pop-out are handed to the main window's own key handler
    /// (<see cref="ForwardKeysFrom"/>), and the document in the pop-out is made the current one
    /// when it is clicked into (<see cref="MakeDocumentCurrent"/>), so tool shortcuts, undo,
    /// save, the menus and the Layers / History / Tiles panels all work on it.</item>
    /// </list>
    /// </remarks>
    public sealed partial class PixlPunktMainWindow : Window
    {
        private readonly Dictionary<CanvasDocument, DocumentTabWindow> _tabWindows = [];

        /// <summary>
        /// The XamlRoot a forwarded key came from, while it is being handled: "is a text box
        /// focused?" has to be asked of the window the key was typed in, not of this one.
        /// </summary>
        private XamlRoot? _forwardedKeyRoot;

        // ─────────────────────────────────────────────────────────────
        // WHERE THE DOCUMENTS ARE
        // ─────────────────────────────────────────────────────────────

        /// <summary>Every open document's canvas host: the tabs, then the popped-out tabs.</summary>
        private IEnumerable<CanvasViewHost> AllOpenDocumentHosts()
        {
            foreach (var item in DocsTab.TabItems)
                if (item is TabViewItem tab && GetCanvasHostFromTab(tab) is { } host)
                    yield return host;
            foreach (var win in _tabWindows.Values)
                yield return win.Workspace.CanvasHost;
        }

        /// <summary>Every open document's workspace: the tabs, then the popped-out tabs.</summary>
        private IEnumerable<DocumentWorkspaceHost> AllOpenDocumentWorkspaces()
        {
            foreach (var item in DocsTab.TabItems)
                if (item is TabViewItem tab && GetDocumentWorkspaceHost(tab) is { } workspace)
                    yield return workspace;
            foreach (var win in _tabWindows.Values)
                yield return win.Workspace;
        }

        private TabViewItem? FindTab(DocumentWorkspaceHost workspace)
        {
            foreach (var item in DocsTab.TabItems)
                if (item is TabViewItem tab && ReferenceEquals(tab.Content, workspace))
                    return tab;
            return null;
        }

        private DocumentTabWindow? FindTabWindow(CanvasViewHost? host)
        {
            if (host == null) return null;
            foreach (var win in _tabWindows.Values)
                if (ReferenceEquals(win.Workspace.CanvasHost, host))
                    return win;
            return null;
        }

        // ─────────────────────────────────────────────────────────────
        // OUT AND BACK
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Puts a workspace that has just left its tab into a window of its own. If the window
        /// cannot take it, the workspace goes straight back into the tab strip: a document is
        /// never left with nowhere to be.
        /// </summary>
        private void OpenTabWindow(CanvasDocument doc, DocumentWorkspaceHost workspace)
        {
            if (_closingHandled) return;

            DocumentTabWindow win;
            try
            {
                win = new DocumentTabWindow(workspace, doc.Name ?? "Untitled", OnTabWindowClosed);
            }
            catch (Exception ex)
            {
                LoggingService.Error("Could not move the tab into a window; putting it back", ex);
                DockWorkspaceAsTab(doc, workspace);
                return;
            }

            _tabWindows[doc] = win;
            win.Entered += w => MakeDocumentCurrent(w.Workspace);
            ForwardKeysFrom(win.KeyRoot);
            win.Show(this);
            MakeDocumentCurrent(workspace);
            UpdateSessionState();
        }

        private void OnTabWindowClosed(DocumentTabWindow win)
        {
            var workspace = win.Workspace;
            var doc = workspace.Document;
            _tabWindows.Remove(doc);

            // Let go of it as the current document before it is attached again as a tab.
            if (ReferenceEquals(CurrentHost, workspace.CanvasHost))
                DetachHost(workspace.CanvasHost);

            if (_closingHandled) return;        // the app is going: nothing to dock into
            DockWorkspaceAsTab(doc, workspace);
        }

        private void DockWorkspaceAsTab(CanvasDocument doc, DocumentWorkspaceHost workspace)
        {
            var tab = MakeTab(doc, workspace);
            DocsTab.TabItems.Add(tab);
            // Deferred for the same reason every other new tab is: it has to be in the tree first.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_closingHandled) return;
                DocsTab.SelectedItem = tab;
            });
            UpdateSessionState();
        }

        // ─────────────────────────────────────────────────────────────
        // THE CURRENT DOCUMENT
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Makes a document the current one: the one the panels show and the menus and shortcuts
        /// act on. Called when its canvas or voxel workspace is clicked into, or the window it is
        /// in comes forward. A document in a tab is made current by selecting its tab.
        /// </summary>
        internal void MakeDocumentCurrent(DocumentWorkspaceHost workspace)
        {
            if (_closingHandled || workspace == null) return;

            var host = workspace.CanvasHost;
            var tab = FindTab(workspace);
            if (tab != null)
            {
                if (!ReferenceEquals(DocsTab.SelectedItem, tab))
                {
                    DocsTab.SelectedItem = tab;     // DocsTab_SelectionChanged does the rest
                    return;
                }
            }
            else if (!ReferenceEquals(FindTabWindow(host)?.Workspace, workspace))
            {
                return;                             // neither a tab nor a popped-out tab: not ours to show
            }

            if (ReferenceEquals(CurrentHost, host)) return;

            if (CurrentHost is { } previous)
                DetachHost(previous);
            AttachHost(host);
            UpdateHistoryUI();
            UpdateGlobalToolRailMode();
        }

        /// <summary>
        /// A pane pulled out of a tab (the canvas alone, or the voxel workspace alone) is still
        /// that tab's document: keys typed in its window are this window's shortcuts, and
        /// bringing it forward makes its document the current one.
        /// </summary>
        internal void AdoptPaneWindow(Window paneWindow, DocumentWorkspaceHost workspace)
        {
            if (paneWindow?.Content is FrameworkElement root)
                ForwardKeysFrom(root);
            if (paneWindow != null)
            {
                paneWindow.Activated += (_, args) =>
                {
                    if (DocumentTabWindow.IsComingForward(args))
                        MakeDocumentCurrent(workspace);
                };
            }
        }

        // ─────────────────────────────────────────────────────────────
        // KEYS FROM OTHER WINDOWS
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Hands the keys that reach <paramref name="root"/> unhandled to this window's own key
        /// handling, so a pop-out has every shortcut the main window has (tool swaps, undo and
        /// redo, save, space to pan, the selection keys). Whatever the pop-out's own controls
        /// handle first stays theirs, exactly as it does inside a tab.
        /// </summary>
        internal void ForwardKeysFrom(FrameworkElement root)
        {
            if (root == null) return;
            root.KeyDown += (_, e) => HandleForwardedKey(root, e, down: true);
            root.KeyUp += (_, e) => HandleForwardedKey(root, e, down: false);
        }

        private void HandleForwardedKey(FrameworkElement root, KeyRoutedEventArgs e, bool down)
        {
            if (e.Handled || _closingHandled) return;

            var before = _forwardedKeyRoot;
            _forwardedKeyRoot = root.XamlRoot;
            try
            {
                if (down) Root_KeyDown(root, e);
                else Root_KeyUp(root, e);
            }
            catch (Exception ex)
            {
                LoggingService.Error("A shortcut forwarded from a pop-out window failed", ex);
            }
            finally
            {
                _forwardedKeyRoot = before;
            }
        }
    }
}
