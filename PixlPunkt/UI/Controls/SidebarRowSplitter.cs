using System;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace PixlPunkt.UI.Controls
{
    /// <summary>
    /// The bar between two sections of the right sidebar (Preview, Palette, Tiles, Layers,
    /// History): drag it and the section above grows as the one below shrinks.
    /// </summary>
    /// <remarks>
    /// It only reports the drag. The sections share the sidebar's height by star weights, some
    /// of them may be minimized or undocked, and the main window is what knows that, so the
    /// window decides which two rows a drag moves (see <c>PixlPunktMainWindow.Panels.cs</c>).
    /// <see cref="CollapsibleSplitterHorizontal"/> is no use here: it owns one row with a pixel
    /// height and collapses it on a click.
    /// </remarks>
    public sealed partial class SidebarRowSplitter : Grid
    {
        private readonly Rectangle _grip;
        private bool _pressed;
        private bool _hover;
        private double _startY;
        private bool _isActive = true;

        /// <summary>The drag began (pointer down on the bar).</summary>
        public event Action<SidebarRowSplitter>? DragStarted;

        /// <summary>The pointer moved: how far down it now is from where it was pressed, in pixels (negative is up).</summary>
        public event Action<SidebarRowSplitter, double>? Dragged;

        /// <summary>The drag ended, by release or by losing the pointer.</summary>
        public event Action<SidebarRowSplitter>? DragCompleted;

        /// <summary>
        /// False when there is nothing to resize against (no expanded section below): the bar is
        /// then just the gap it has always been, with no grip and no resize cursor.
        /// </summary>
        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive == value) return;
                _isActive = value;
                UpdateGrip();
            }
        }

        public SidebarRowSplitter()
        {
            // Transparent, not null: a panel with no background does not take pointer input.
            Background = new SolidColorBrush(Colors.Transparent);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;

            _grip = new Rectangle
            {
                Width = 36,
                Height = 2,
                RadiusX = 1,
                RadiusY = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            if (Application.Current.Resources.TryGetValue("TextFillColorSecondaryBrush", out var brush) && brush is Brush b)
                _grip.Fill = b;
            else
                _grip.Fill = new SolidColorBrush(Colors.Gray);
            Children.Add(_grip);
            UpdateGrip();

            PointerEntered += (_, _) => { _hover = true; UpdateCursor(); UpdateGrip(); };
            PointerExited += (_, _) => { _hover = false; if (!_pressed) UpdateCursor(); UpdateGrip(); };
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += OnPointerReleased;
            PointerCaptureLost += (_, _) => EndDrag();
        }

        private void UpdateGrip() =>
            _grip.Opacity = !_isActive ? 0.0 : (_hover || _pressed) ? 0.9 : 0.3;

        private void UpdateCursor() =>
            ProtectedCursor = InputSystemCursor.Create(
                _isActive && (_hover || _pressed) ? InputSystemCursorShape.SizeNorthSouth : InputSystemCursorShape.Arrow);

        /// <summary>
        /// Where the pointer is, measured in the parent: this bar moves as it is dragged, so its
        /// own coordinates would chase themselves.
        /// </summary>
        private double PointerY(PointerRoutedEventArgs e) =>
            e.GetCurrentPoint(Parent as UIElement ?? this).Position.Y;

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!_isActive) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

            _pressed = true;
            _startY = PointerY(e);
            CapturePointer(e.Pointer);
            UpdateGrip();
            DragStarted?.Invoke(this);
            e.Handled = true;
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_pressed) return;
            Dragged?.Invoke(this, PointerY(e) - _startY);
            e.Handled = true;
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_pressed) return;
            ReleasePointerCapture(e.Pointer);   // raises PointerCaptureLost, which ends the drag
            EndDrag();
            e.Handled = true;
        }

        private void EndDrag()
        {
            if (!_pressed) return;
            _pressed = false;
            UpdateCursor();
            UpdateGrip();
            DragCompleted?.Invoke(this);
        }
    }
}
