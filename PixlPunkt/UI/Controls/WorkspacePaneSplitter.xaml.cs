using System;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace PixlPunkt.UI.Controls
{
    /// <summary>What a <see cref="WorkspacePaneSplitter"/> is standing between.</summary>
    public enum WorkspacePaneSplitterMode
    {
        /// <summary>Both panes showing: drag to resize, a chevron each way to give one pane everything.</summary>
        Split,
        /// <summary>The left pane is collapsed: one chevron, to bring it back.</summary>
        LeftCollapsed,
        /// <summary>The right pane is collapsed: one chevron, to bring it back.</summary>
        RightCollapsed
    }

    /// <summary>
    /// The bar between the two panes of a document tab (the pixel canvas and the voxel
    /// workspace). Either pane can be collapsed so the other has the whole tab.
    /// </summary>
    /// <remarks>
    /// <see cref="CollapsibleSplitter"/> stood here before and could only ever collapse the pane
    /// on one side of it, so the voxel workspace could be put away to work on the canvas but the
    /// canvas could not be put away to work on the voxels. This one has a chevron pointing each
    /// way and looks like that one otherwise (the same bar, the same pill). It owns no layout:
    /// it reports a drag and which chevron was pressed, and the host
    /// (<c>DocumentWorkspaceHost</c>) decides the columns, because the host is what knows whether
    /// a pane is hidden, collapsed or out in its own window.
    /// </remarks>
    public sealed partial class WorkspacePaneSplitter : UserControl
    {
        // Half the gap between the two pills plus half a pill: what each is pushed off centre by.
        private const double PillOffset = 54;

        private WorkspacePaneSplitterMode _mode = WorkspacePaneSplitterMode.Split;
        private bool _pressed, _hover, _overPill;
        private double _startX;

        /// <summary>The bar was pressed (not a chevron) with both panes showing.</summary>
        public event Action? DragStarted;
        /// <summary>How far right the pointer now is from where it was pressed, in pixels (negative is left).</summary>
        public event Action<double>? Dragged;
        public event Action? DragCompleted;

        /// <summary>The chevron pointing left was pressed with both panes showing: give the right pane the tab.</summary>
        public event Action? CollapseLeftRequested;
        /// <summary>The chevron pointing right was pressed with both panes showing: give the left pane the tab.</summary>
        public event Action? CollapseRightRequested;
        /// <summary>The one chevron was pressed while a pane is collapsed: show both again.</summary>
        public event Action? RestoreRequested;

        /// <summary>What the pane on the left is called, for the tooltips ("canvas").</summary>
        public string LeftPaneName { get; set; } = "left pane";
        /// <summary>What the pane on the right is called, for the tooltips ("voxel workspace").</summary>
        public string RightPaneName { get; set; } = "right pane";

        public WorkspacePaneSplitterMode Mode
        {
            get => _mode;
            set { _mode = value; UpdatePills(); UpdateCursor(); }
        }

        public WorkspacePaneSplitter()
        {
            InitializeComponent();

            LeftPill.Tapped += (_, e) => { e.Handled = true; OnPill(left: true); };
            RightPill.Tapped += (_, e) => { e.Handled = true; OnPill(left: false); };
            foreach (var pill in new[] { LeftPill, RightPill })
            {
                pill.PointerEntered += (_, _) => { _overPill = true; UpdateCursor(); };
                pill.PointerExited += (_, _) => { _overPill = false; UpdateCursor(); };
            }

            PointerEntered += (_, _) => { _hover = true; UpdateCursor(); };
            PointerExited += (_, _) => { _hover = false; if (!_pressed) UpdateCursor(); };
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += OnPointerReleased;
            PointerCaptureLost += (_, _) => EndDrag();
            Loaded += (_, _) => UpdatePills();     // the pane names are set by XAML after the constructor

            UpdatePills();
        }

        private void OnPill(bool left)
        {
            if (_mode != WorkspacePaneSplitterMode.Split) RestoreRequested?.Invoke();
            else if (left) CollapseLeftRequested?.Invoke();
            else CollapseRightRequested?.Invoke();
        }

        private void UpdatePills()
        {
            // A chevron points at the pane that will lose its space. With one pane already
            // collapsed, the one chevron left points away from it, toward where it will reappear,
            // and sits in the middle of the bar where CollapsibleSplitter's single pill sits.
            bool split = _mode == WorkspacePaneSplitterMode.Split;
            LeftPill.Visibility = _mode != WorkspacePaneSplitterMode.LeftCollapsed ? Visibility.Visible : Visibility.Collapsed;
            RightPill.Visibility = _mode != WorkspacePaneSplitterMode.RightCollapsed ? Visibility.Visible : Visibility.Collapsed;
            LeftPill.Margin = new Thickness(0, 0, 0, split ? PillOffset : 0);
            RightPill.Margin = new Thickness(0, split ? PillOffset : 0, 0, 0);

            ToolTipService.SetToolTip(LeftPill, split
                ? $"Collapse the {LeftPaneName}: the {RightPaneName} takes the whole tab"
                : $"Show the {RightPaneName} again");
            ToolTipService.SetToolTip(RightPill, split
                ? $"Collapse the {RightPaneName}: the {LeftPaneName} takes the whole tab"
                : $"Show the {LeftPaneName} again");
        }

        private void UpdateCursor()
        {
            var shape = _overPill ? InputSystemCursorShape.Hand
                : _mode == WorkspacePaneSplitterMode.Split && (_hover || _pressed) ? InputSystemCursorShape.SizeWestEast
                : InputSystemCursorShape.Arrow;
            ProtectedCursor = InputSystemCursor.Create(shape);
        }

        /// <summary>Measured in the parent: this bar moves as it is dragged.</summary>
        private double PointerX(PointerRoutedEventArgs e) =>
            e.GetCurrentPoint(Parent as UIElement ?? this).Position.X;

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            // A chevron is a button, not a grip; and there is nothing to resize with a pane collapsed.
            if (_overPill || _mode != WorkspacePaneSplitterMode.Split) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

            _pressed = true;
            _startX = PointerX(e);
            CapturePointer(e.Pointer);
            DragStarted?.Invoke();
            e.Handled = true;
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_pressed) return;
            Dragged?.Invoke(PointerX(e) - _startX);
            e.Handled = true;
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_pressed) return;
            ReleasePointerCapture(e.Pointer);
            EndDrag();
            e.Handled = true;
        }

        private void EndDrag()
        {
            if (!_pressed) return;
            _pressed = false;
            UpdateCursor();
            DragCompleted?.Invoke();
        }
    }
}
