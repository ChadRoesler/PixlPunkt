using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Logging;
using PixlPunkt.UI.CanvasHost;
using PixlPunkt.UI.Helpers;

namespace PixlPunkt.UI.CanvasArea
{
    /// <summary>
    /// A floating window that holds a document tab's pixel canvas after it has been pulled out
    /// of the tab, leaving the voxel workspace the tab to itself. The mirror of
    /// <see cref="Voxel.VoxelPaneWindow"/>: the <see cref="CanvasViewHost"/> instance is moved,
    /// not copied, so its zoom, selection and history are exactly as they were, and the main
    /// window's panels and tools go on working on it. Closing the window hands it back.
    /// </summary>
    /// <remarks>
    /// Not <see cref="DocumentWindow"/>: that one takes a whole document out of the tab strip and
    /// gives it a canvas host of its own. This takes half a tab out and leaves the other half.
    /// </remarks>
    public sealed partial class CanvasPaneWindow : Window
    {
        private static readonly List<CanvasPaneWindow> _open = new();

        private readonly CanvasViewHost _host;
        private readonly Action _onClosed;

        public CanvasPaneWindow(CanvasViewHost host, string title, Action onClosed)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _onClosed = onClosed ?? throw new ArgumentNullException(nameof(onClosed));

            InitializeComponent();
            Title = title;
            Closed += OnClosed;
            Root.Children.Add(_host);
            AddAccelerators();
            _open.Add(this);
        }

        /// <summary>
        /// Undo and redo, which in the tab come from the main window's accelerators and would not
        /// reach a canvas sitting in a window of its own. The same three
        /// <see cref="DocumentWindow"/> gives a detached document.
        /// </summary>
        private void AddAccelerators()
        {
            void Add(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers mods, Func<bool> can, Action act)
            {
                var acc = new KeyboardAccelerator { Key = key, Modifiers = mods };
                acc.Invoked += (_, a) =>
                {
                    if (!can()) return;
                    act();
                    a.Handled = true;
                };
                Root.KeyboardAccelerators.Add(acc);
            }

            const Windows.System.VirtualKeyModifiers Ctrl = Windows.System.VirtualKeyModifiers.Control;
            const Windows.System.VirtualKeyModifiers Shift = Windows.System.VirtualKeyModifiers.Shift;
            Add(Windows.System.VirtualKey.Z, Ctrl, () => _host.CanUndo, _host.Undo);
            Add(Windows.System.VirtualKey.Y, Ctrl, () => _host.CanRedo, _host.Redo);
            Add(Windows.System.VirtualKey.Z, Ctrl | Shift, () => _host.CanRedo, _host.Redo);
        }

        private void OnClosed(object sender, WindowEventArgs args)
        {
            Closed -= OnClosed;
            _open.Remove(this);
            try
            {
                Root.Children.Remove(_host);
                _onClosed();
            }
            catch (Exception ex)
            {
                LoggingService.Error("Failed to dock the canvas back into its tab", ex);
            }
        }

        public void Show(Window? owner)
        {
            try
            {
                // Same chrome as the popped-out voxel workspace and the detached document windows.
                WindowHost.ApplyChrome(this, resizable: true, alwaysOnTop: false, minimizable: true, maximizable: true, title: Title, owner: owner);
                WindowHost.Place(this, WindowPlacement.CenterOnScreen, owner);
            }
            catch (Exception ex)
            {
                LoggingService.Debug("Canvas pane window placement: {Error}", ex.Message);
            }
            Activate();
        }

        /// <summary>Closes every pulled-out canvas window (app exit).</summary>
        public static void CloseAll()
        {
            foreach (var w in _open.ToArray())
            {
                try { w.Close(); } catch { }
            }
        }
    }
}
