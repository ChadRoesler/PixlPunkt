using System;
using Microsoft.UI.Xaml;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Logging;
using PixlPunkt.UI.Helpers;

namespace PixlPunkt.UI.CanvasArea
{
    /// <summary>
    /// A document tab, out of the tab strip and in a window of its own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tab's <see cref="DocumentWorkspaceHost"/> is MOVED here, not rebuilt: the canvas, the
    /// voxel workspace, the zoom, the camera, the pane layout and the history are the ones the
    /// tab had. Closing the window does not close the document. It hands the workspace back and
    /// the main window puts it in the tab strip again, which is also why there is no save prompt
    /// here: nothing is being closed.
    /// </para>
    /// <para>
    /// Until 26 Dec 2026 a popped-out tab went into a <see cref="DocumentWindow"/> with a canvas
    /// host of its own, a menu bar and an undo strip. Closing that window dropped the document
    /// without asking, and none of the main window's shortcuts reached it. The window is bare
    /// now, like the popped-out voxel workspace, and the main window treats the document in it
    /// as the current one while it is being worked in.
    /// </para>
    /// </remarks>
    public sealed partial class DocumentTabWindow : Window
    {
        private readonly Action<DocumentTabWindow> _onClosed;

        /// <summary>The tab's workspace, living here for now.</summary>
        public DocumentWorkspaceHost Workspace { get; }

        /// <summary>The element key events are read from, for the main window's shortcut handling.</summary>
        public FrameworkElement KeyRoot => Root;

        /// <summary>Raised when the window is clicked into or otherwise brought forward.</summary>
        public event Action<DocumentTabWindow>? Entered;

        /// <param name="workspace">The workspace to hold. It must already be out of its tab.</param>
        /// <param name="title">The window title: the document's name.</param>
        /// <param name="onClosed">Called after the workspace has been released, to dock it again.</param>
        public DocumentTabWindow(DocumentWorkspaceHost workspace, string title, Action<DocumentTabWindow> onClosed)
        {
            Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
            _onClosed = onClosed ?? throw new ArgumentNullException(nameof(onClosed));

            InitializeComponent();
            Title = title;
            Root.Children.Add(Workspace);
            Closed += OnClosed;
            Activated += OnActivated;
        }

        private void OnActivated(object sender, WindowActivatedEventArgs args)
        {
            if (IsComingForward(args))
                Entered?.Invoke(this);
        }

        /// <summary>
        /// True for an activation, false for a deactivation. Read by name because the enum is a
        /// different type on each target (Microsoft.UI.Xaml's on Windows, Windows.UI.Core's
        /// under Uno Skia) and both call the member Deactivated.
        /// </summary>
        internal static bool IsComingForward(WindowActivatedEventArgs args)
            => args.WindowActivationState.ToString() != "Deactivated";

        private void OnClosed(object sender, WindowEventArgs args)
        {
            Closed -= OnClosed;
            Activated -= OnActivated;
            try
            {
                Root.Children.Remove(Workspace);
                _onClosed(this);
            }
            catch (Exception ex)
            {
                LoggingService.Error("Failed to dock a popped-out tab back into the tab strip", ex);
            }
        }

        public void Show(Window? owner)
        {
            try
            {
                // Same chrome as the popped-out voxel workspace and the pulled-out canvas.
                WindowHost.ApplyChrome(this, resizable: true, alwaysOnTop: false, minimizable: true, maximizable: true, title: Title, owner: owner);
                WindowHost.Place(this, WindowPlacement.CenterOnScreen, owner);
            }
            catch (Exception ex)
            {
                LoggingService.Debug("Document tab window placement: {Error}", ex.Message);
            }
            Activate();
        }
    }
}
