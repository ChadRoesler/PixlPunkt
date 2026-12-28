using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using PixlPunkt.Core.Voxel.Tools;
using PixlPunkt.PluginSdk.Settings.Options;
using PixlPunkt.UI.Tools;

namespace PixlPunkt.UI.Voxel.Tools
{
    /// <summary>
    /// The active voxel tool's options, laid out like the pixel <see cref="ToolOptionsBar"/> it
    /// takes the place of in the strip across the top of the window: the tool's icon in its box,
    /// then its options in a row, built by the shared <see cref="ToolOptionFactory"/>.
    /// </summary>
    /// <remarks>
    /// Until 28 Dec 2026 this was a vertical block with a title that nothing ever put on screen,
    /// so no voxel tool's options could be seen or set. Chad, over a screenshot of the top strip:
    /// "no tool options appear in the tool option bar".
    /// </remarks>
    public sealed class VoxelToolOptionsBar : UserControl
    {
        private readonly Border _iconBox;
        private readonly StackPanel _optionsPanel;
        private readonly Dictionary<string, (Slider slider, NumberBox? numberBox)> _sliderControls = new();
        private readonly Dictionary<string, NumberBox> _numberBoxControls = new();
        private VoxelToolState? _toolState;
        private bool _dynamicEditInProgress;
        private bool _suppressSync;
        private int _lastOptionCount = -1;

        public event Action? EditStarted;
        public event Action? EditEnded;

        public VoxelToolOptionsBar()
        {
            // The pixel bar's icon box, with its theme brushes named in XAML so they follow the theme.
            _iconBox = (Border)XamlReader.Load(
                "<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "Width='36' Height='36' CornerRadius='8' BorderThickness='1' VerticalAlignment='Center' " +
                "Background='{ThemeResource CardBackgroundFillColorDefaultBrush}' " +
                "BorderBrush='{ThemeResource CardStrokeColorDefaultBrush}'/>");

            _optionsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };

            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    _iconBox,
                    _optionsPanel,
                },
            };

            Loaded += (_, __) => Rebuild();
        }

        public VoxelToolState? ToolState
        {
            get => _toolState;
            set
            {
                if (ReferenceEquals(_toolState, value))
                    return;

                Unwire(_toolState);
                _toolState = value;
                Wire(_toolState);
                Rebuild();
            }
        }

        private void Wire(VoxelToolState? state)
        {
            if (state == null) return;
            state.ActiveToolChanged += OnToolStateChanged;
            state.OptionsChanged += OnOptionsChanged;
            state.Registry.ToolsChanged += OnRegistryToolsChanged;
        }

        private void Unwire(VoxelToolState? state)
        {
            if (state == null) return;
            state.ActiveToolChanged -= OnToolStateChanged;
            state.OptionsChanged -= OnOptionsChanged;
            state.Registry.ToolsChanged -= OnRegistryToolsChanged;
        }

        private void OnToolStateChanged(string? _) => Rebuild();

        private void OnOptionsChanged()
        {
            if (_dynamicEditInProgress || _suppressSync || _toolState == null)
                return;

            var settings = _toolState.ActiveSettings;
            var options = settings?.GetOptions()?.OrderBy(o => o.Order).ToList();
            if (options == null)
            {
                Rebuild();
                return;
            }

            if (options.Count != _lastOptionCount)
            {
                Rebuild();
                return;
            }

            // Sliders and number boxes are nudged in place (rebuilding would take the box out
            // from under whoever is typing in it). A toggle or a colour that changed somewhere
            // else has no such control to nudge: rebuild for those.
            string others = OtherOptionsSignature(options);
            if (!string.Equals(others, _lastOtherOptions, StringComparison.Ordinal))
            {
                Rebuild();
                return;
            }

            _suppressSync = true;
            try
            {
                foreach (var option in options)
                {
                    if (option is SliderOption slider &&
                        _sliderControls.TryGetValue(slider.Id, out var sliderControls))
                    {
                        if (!NearlyEqual(sliderControls.slider.Value, slider.Value))
                            sliderControls.slider.Value = slider.Value;

                        if (sliderControls.numberBox != null &&
                            !NearlyEqual(sliderControls.numberBox.Value, slider.Value))
                        {
                            sliderControls.numberBox.Value = slider.Value;
                        }
                    }

                    if (option is NumberBoxOption numberBox &&
                        _numberBoxControls.TryGetValue(numberBox.Id, out var numberBoxControl))
                    {
                        if (!NearlyEqual(numberBoxControl.Value, numberBox.Value))
                            numberBoxControl.Value = numberBox.Value;
                    }
                }
            }
            finally
            {
                _suppressSync = false;
            }
        }

        private void OnRegistryToolsChanged() => Rebuild();

        private void Rebuild()
        {
            _sliderControls.Clear();
            _numberBoxControls.Clear();
            _optionsPanel.Children.Clear();
            _iconBox.Child = null;

            var state = _toolState;
            var active = state?.ActiveRegistration;
            if (state == null || active == null)
            {
                _lastOptionCount = 0;
                ToolTipService.SetToolTip(_iconBox, null);
                return;
            }

            _iconBox.Child = VoxelToolRail.CreateToolIcon(active.Id, active.DisplayName);
            ToolTipService.SetToolTip(_iconBox, active.DisplayName);

            var options = state.ActiveSettings?.GetOptions()?.OrderBy(o => o.Order).ToList();
            _lastOptionCount = options?.Count ?? 0;
            _lastOtherOptions = options == null ? string.Empty : OtherOptionsSignature(options);
            if (options == null || options.Count == 0)
                return;                 // a tool with nothing to set shows its icon and nothing else, as on the pixel bar

            foreach (var option in options)
            {
                var control = ToolOptionFactory.CreateControl(
                    option,
                    onEditStart: HandleEditStarted,
                    onEditEnd: HandleEditEnded);
                if (control == null)
                    continue;

                _optionsPanel.Children.Add(control);

                if (option is SliderOption sliderOpt && control is StackPanel sliderPanel)
                {
                    Slider? slider = null;
                    NumberBox? numberBox = null;
                    foreach (var child in sliderPanel.Children)
                    {
                        if (child is Slider s) slider = s;
                        if (child is NumberBox nb) numberBox = nb;
                    }

                    if (slider != null)
                        _sliderControls[sliderOpt.Id] = (slider, numberBox);
                }

                if (option is NumberBoxOption numberBoxOpt && control is StackPanel numberPanel)
                {
                    foreach (var child in numberPanel.Children)
                    {
                        if (child is NumberBox nb)
                        {
                            _numberBoxControls[numberBoxOpt.Id] = nb;
                            break;
                        }
                    }
                }
            }
        }

        private void HandleEditStarted()
        {
            _dynamicEditInProgress = true;
            EditStarted?.Invoke();
        }

        private void HandleEditEnded()
        {
            _dynamicEditInProgress = false;
            EditEnded?.Invoke();
        }

        private string _lastOtherOptions = string.Empty;

        /// <summary>The values of the options that are not sliders or number boxes, as one string to compare.</summary>
        private static string OtherOptionsSignature(List<IToolOption> options)
        {
            var parts = new List<string>();
            foreach (var option in options)
            {
                switch (option)
                {
                    case SliderOption:
                    case NumberBoxOption:
                        break;
                    case ToggleOption toggle:
                        parts.Add(toggle.Id + "=" + toggle.Value);
                        break;
                    case ColorOption color:
                        parts.Add(color.Id + "=" + color.Color);
                        break;
                    default:
                        parts.Add(option.Id);
                        break;
                }
            }
            return string.Join("|", parts);
        }

        private static bool NearlyEqual(double a, double b)
            => Math.Abs(a - b) <= 0.0001;
    }
}
