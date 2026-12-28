using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using FluentIcons.Common;
using FluentIcons.WinUI;
using PixlPunkt.Core.Palette;
using PixlPunkt.Core.Tools;
using PixlPunkt.Core.Voxel.Tools;
using PixlPunkt.UI.Icons;
using PixlPunkt.UI.Palette;

namespace PixlPunkt.UI.Voxel.Tools
{
    /// <summary>
    /// Voxel tool rail driven by <see cref="VoxelToolState"/>.
    /// </summary>
    /// <remarks>
    /// Two shapes. Vertical, it is the left-hand rail in voxel mode and is laid out like the pixel
    /// rail it stands in for: the colour swatches, then Utility, Selection, Brush and Lighting,
    /// each a labelled block of buttons two to a row, from <see cref="VoxelToolRailLayout"/>.
    /// Horizontal, it is the strip across the top of the voxel viewport: every registered tool
    /// in a row, as it always was.
    /// </remarks>
    public sealed class VoxelToolRail : UserControl
    {
        private readonly record struct ToolVisual(
            string Label,
            Icon FallbackIcon,
            PixlPunktCodicon? CustomGlyph = null,
            double CustomGlyphScale = 1d);

        private const double GlyphSize = 20d;
        private const double CompactButtonSize = 32d;

        // The pixel rail's own numbers (UI/Tools/ToolRail), so the two rails are one rail to the eye.
        private const double SectionButtonHeight = 36d;
        private const double SectionGlyphSize = 22d;
        private const double SectionGap = 6d;

        private const string Xmlns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";

        private readonly StackPanel _panel;
        private readonly ScrollViewer _scrollViewer;
        private VoxelToolState? _toolState;
        private Orientation _orientation = Orientation.Horizontal;
        private bool _showLabels = true;
        private PaletteService? _palette;
        private Border? _swatchCard;
        private QuickSwatches? _swatches;

        public VoxelToolRail()
        {
            _panel = new StackPanel
            {
                Orientation = _orientation,
                Spacing = 4,
            };

            _scrollViewer = new ScrollViewer
            {
                Content = _panel
            };

            UpdateScrollBars();
            Content = _scrollViewer;

            Loaded += (_, __) => Rebuild();
        }

        /// <summary>
        /// Gets or sets the button layout orientation.
        /// </summary>
        public Orientation Orientation
        {
            get => _orientation;
            set
            {
                if (_orientation == value)
                    return;

                _orientation = value;
                _panel.Orientation = value;
                UpdateScrollBars();
                Rebuild();
            }
        }

        /// <summary>
        /// Gets or sets whether labels are shown next to icons.
        /// </summary>
        public bool ShowLabels
        {
            get => _showLabels;
            set
            {
                if (_showLabels == value)
                    return;

                _showLabels = value;
                Rebuild();
            }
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

        /// <summary>
        /// The app's palette. With it, the vertical rail carries the same foreground / background
        /// swatches the pixel rail does, at the top.
        /// </summary>
        public PaletteService? Palette
        {
            get => _palette;
            set
            {
                if (ReferenceEquals(_palette, value))
                    return;

                _palette = value;
                if (_swatches != null)
                    _swatches.Service = value;
                Rebuild();
            }
        }

        /// <summary>
        /// The pixel rail, which the swatches ask about brush opacity so a colour picked here
        /// behaves as one picked there.
        /// </summary>
        public PixlPunkt.UI.Tools.ToolRail? HostRail { get; set; }

        private void Wire(VoxelToolState? state)
        {
            if (state == null) return;
            state.ActiveToolChanged += OnActiveToolChanged;
            state.OptionsChanged += OnOptionsChanged;
            state.Registry.ToolsChanged += OnRegistryToolsChanged;
        }

        private void Unwire(VoxelToolState? state)
        {
            if (state == null) return;
            state.ActiveToolChanged -= OnActiveToolChanged;
            state.OptionsChanged -= OnOptionsChanged;
            state.Registry.ToolsChanged -= OnRegistryToolsChanged;
        }

        private void OnActiveToolChanged(string? _) => Rebuild();
        private void OnOptionsChanged() { /* no-op for rail */ }
        private void OnRegistryToolsChanged() => Rebuild();

        private void Rebuild()
        {
            _panel.Children.Clear();

            if (_orientation == Orientation.Vertical)
                BuildSections();
            else
                BuildStrip();
        }

        // ════════════════════════════════════════════════════════════════════
        // THE STRIP (horizontal: every registered tool in a row)
        // ════════════════════════════════════════════════════════════════════

        private void BuildStrip()
        {
            _panel.Spacing = 4;
            _panel.Padding = new Thickness(0);
            MinWidth = 0;

            var state = _toolState;
            if (state == null)
            {
                _panel.Children.Add(new TextBlock { Text = "No voxel tool state", Opacity = 0.7 });
                return;
            }

            var tools = state.Registry.GetAll();
            bool any = false;
            foreach (var tool in tools)
            {
                any = true;
                var visual = GetToolVisual(tool.Id, tool.DisplayName);
                var btn = new ToggleButton
                {
                    Content = CreateButtonContent(visual),
                    MinWidth = _showLabels ? 0 : CompactButtonSize,
                    MinHeight = CompactButtonSize,
                    Padding = _showLabels ? new Thickness(6, 2, 6, 2) : new Thickness(0),
                    FontSize = 11,
                    IsChecked = tool.Id == state.ActiveToolId,
                    Tag = tool.Id,
                    CornerRadius = new CornerRadius(8),
                };

                if (!_showLabels)
                {
                    btn.Width = CompactButtonSize;
                    btn.Height = CompactButtonSize;
                }

                btn.Click += (_, __) => Activate(state, btn);

                ToolTipService.SetToolTip(btn, GetToolTip(tool.Id, tool.DisplayName));
                _panel.Children.Add(btn);
            }

            if (!any)
            {
                _panel.Children.Add(new TextBlock
                {
                    Text = "No voxel tools registered",
                    Opacity = 0.7
                });
            }
        }

        /// <summary>
        /// Makes the button's tool the active one. Clicking the tool that is already active
        /// leaves it active and lit: a toggle button would otherwise switch itself off.
        /// </summary>
        private static void Activate(VoxelToolState state, ToggleButton btn)
        {
            if (btn.Tag is string id && !string.IsNullOrWhiteSpace(id))
            {
                state.SetActiveTool(id);
                btn.IsChecked = string.Equals(state.ActiveToolId, id, StringComparison.Ordinal);
            }
        }

        // ════════════════════════════════════════════════════════════════════
        // THE SECTIONS (vertical: laid out like the pixel rail)
        // ════════════════════════════════════════════════════════════════════

        /// <summary>One button to lay out: a place from the table, or a plug-in's tool.</summary>
        private readonly record struct Entry(string Label, string? ToolId, string? PixelTwinId, string? Hint);

        private void BuildSections()
        {
            // The pixel rail's box exactly: 10 of padding all round, at least 102 wide, 8 between
            // the swatch card and the tools. It was 8 of margin here until 28 Dec 2026, which in
            // the same column made every button 2 wider and put everything 2 up and to the left
            // of where the pixel rail has it, so the rail twitched when it swapped.
            _panel.Spacing = 0;
            _panel.Padding = new Thickness(10);
            MinWidth = 102;

            if (_palette != null)
                _panel.Children.Add(GetSwatchCard());

            var state = _toolState;
            if (state == null)
                return;

            var registered = state.Registry.GetAll().ToList();
            var slotted = new HashSet<string>(
                VoxelToolRailLayout.Slots.Where(s => s.ToolId != null).Select(s => s.ToolId!),
                StringComparer.Ordinal);

            bool first = true;
            foreach (var (section, label) in VoxelToolRailLayout.Sections)
            {
                var entries = new List<Entry>();
                foreach (var slot in VoxelToolRailLayout.Slots)
                {
                    if (slot.Section == section)
                        entries.Add(new Entry(slot.Label, slot.ToolId, slot.PixelTwinId, slot.Hint));
                }

                // A plug-in's tools go after the built-in ones of the section they belong in.
                foreach (var tool in registered)
                {
                    if (slotted.Contains(tool.Id) || VoxelToolRailLayout.LeftOff.Contains(tool.Id))
                        continue;
                    if (VoxelToolRailLayout.SectionFor(tool.Category) == section)
                        entries.Add(new Entry(tool.DisplayName, tool.Id, null, null));
                }

                if (entries.Count == 0)
                    continue;

                if (!first)
                    _panel.Children.Add(FromXaml($"<Border {Xmlns} Height='1' Margin='0,8,0,4' HorizontalAlignment='Stretch' Background='{{ThemeResource DividerStrokeColorDefaultBrush}}'/>"));
                else if (_palette != null)
                    _panel.Children.Add(new Border { Height = 8 });
                first = false;

                _panel.Children.Add(new TextBlock
                {
                    Text = label,
                    FontSize = 11,
                    Opacity = 0.6,
                    Margin = new Thickness(2, 0, 0, 4),
                });

                var grid = new Grid { ColumnSpacing = SectionGap, RowSpacing = SectionGap };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (int r = 0; r < (entries.Count + 1) / 2; r++)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                for (int i = 0; i < entries.Count; i++)
                {
                    var cell = CreateSectionButton(state, entries[i]);
                    Grid.SetColumn(cell, i % 2);
                    Grid.SetRow(cell, i / 2);
                    grid.Children.Add(cell);
                }

                _panel.Children.Add(grid);
            }
        }

        /// <summary>The swatches in their card, as on the pixel rail. Made once and kept across rebuilds.</summary>
        private Border GetSwatchCard()
        {
            if (_swatchCard == null)
            {
                _swatches = new QuickSwatches { HorizontalAlignment = HorizontalAlignment.Stretch };
                _swatchCard = (Border)FromXaml(
                    $"<Border {Xmlns} BorderThickness='1' CornerRadius='8' Padding='8' " +
                    "Background='{ThemeResource CardBackgroundFillColorDefaultBrush}' " +
                    "BorderBrush='{ThemeResource CardStrokeColorDefaultBrush}'/>");
                _swatchCard.Child = _swatches;
            }

            _swatches!.Service = _palette;
            _swatches.HostRail = HostRail;
            return _swatchCard;
        }

        /// <summary>
        /// Loads a scrap of XAML. Used for the pieces that take a theme brush: one fetched in
        /// code is fixed at whatever the theme was, and one named in XAML follows the theme.
        /// </summary>
        private static FrameworkElement FromXaml(string xaml) => (FrameworkElement)XamlReader.Load(xaml);

        private FrameworkElement CreateSectionButton(VoxelToolState state, Entry entry)
        {
            bool built = entry.ToolId != null;
            var button = new ToggleButton
            {
                Height = SectionButtonHeight,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(2),
                Tag = entry.ToolId,
                Content = CreateSectionGlyph(entry),
                IsEnabled = built,
                IsChecked = built && entry.ToolId == state.ActiveToolId,
            };

            string tooltip = string.IsNullOrWhiteSpace(entry.Hint) ? entry.Label : entry.Label + "\n" + entry.Hint;

            if (built)
            {
                button.Click += (_, __) => Activate(state, button);
                ToolTipService.SetToolTip(button, tooltip);
                return button;
            }

            // A tool that is in the plan and not built yet. A disabled button shows no tooltip of
            // its own, so the cell around it carries the one that says what it will be.
            var cell = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
            cell.Children.Add(button);
            ToolTipService.SetToolTip(cell, tooltip);
            return cell;
        }

        /// <summary>
        /// The icon a voxel tool wears on the rail, for anything else that shows the active tool
        /// (the options bar): its pixel twin's icon where it has one, its own otherwise.
        /// </summary>
        internal static UIElement CreateToolIcon(string toolId, string? displayName)
        {
            string? twin = null;
            foreach (var slot in VoxelToolRailLayout.Slots)
            {
                if (slot.ToolId == toolId)
                {
                    twin = slot.PixelTwinId;
                    break;
                }
            }
            return CreateSectionGlyph(new Entry(displayName ?? "Tool", toolId, twin, null));
        }

        private static UIElement CreateSectionGlyph(Entry entry)
        {
            // The voxel counterpart of a pixel tool wears that tool's icon, whatever it is today.
            if (entry.PixelTwinId != null &&
                ToolRegistry.Shared.GetById(entry.PixelTwinId)?.Settings is { } twin)
            {
                return CreateRailIcon(twin.Icon);
            }

            ToolVisual visual = entry.ToolId != null
                ? GetToolVisual(entry.ToolId, entry.Label)
                : GetPlannedVisual(entry.Label);

            if (visual.CustomGlyph is PixlPunktCodicon glyph &&
                PixlPunktIconFont.TryCreateGlyph(glyph, SectionGlyphSize, out var customGlyph, visual.CustomGlyphScale))
            {
                return customGlyph;
            }

            return CreateRailIcon(visual.FallbackIcon);
        }

        private static FluentIcon CreateRailIcon(Icon icon)
        {
            var element = new FluentIcon { Icon = icon, FontSize = SectionGlyphSize };
            if (Application.Current.Resources.TryGetValue("ToolRailIcon", out var style) && style is Style railIcon)
                element.Style = railIcon;
            return element;
        }

        /// <summary>Stand-in icons for the tools still to come that have no pixel counterpart.</summary>
        private static ToolVisual GetPlannedVisual(string label)
            => label switch
            {
                // Chad, 27 Dec 2026: fluenticons.co/icon/circle-highlight and /circle-shadow.
                "Highlight Mask" => new ToolVisual(label, Icon.CircleHighlight),
                "Shadow Mask" => new ToolVisual(label, Icon.CircleShadow),
                _ => new ToolVisual(label, Icon.Apps),
            };

        // ════════════════════════════════════════════════════════════════════
        // SHARED
        // ════════════════════════════════════════════════════════════════════

        private object CreateButtonContent(in ToolVisual visual)
        {
            if (_showLabels)
            {
                var stack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                };

                stack.Children.Add(CreateGlyph(visual));
                stack.Children.Add(new TextBlock
                {
                    Text = visual.Label,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                });

                return stack;
            }

            return CreateGlyph(visual);
        }

        private static UIElement CreateGlyph(in ToolVisual visual)
        {
            if (visual.CustomGlyph is PixlPunktCodicon glyph &&
                PixlPunktIconFont.TryCreateGlyph(glyph, GlyphSize, out var customGlyph, visual.CustomGlyphScale))
            {
                return customGlyph;
            }

            return new FluentIcon
            {
                Icon = visual.FallbackIcon,
                FontSize = GlyphSize,
            };
        }

        /// <summary>The tool's name, and under it what its modifiers do, for the ones that have any.</summary>
        private static string GetToolTip(string id, string? displayName)
        {
            string name = string.IsNullOrWhiteSpace(displayName) ? "Tool" : displayName!;
            foreach (var slot in VoxelToolRailLayout.Slots)
            {
                if (slot.ToolId == id && !string.IsNullOrWhiteSpace(slot.Hint))
                    return name + "\n" + slot.Hint;
            }
            return name;
        }

        private static ToolVisual GetToolVisual(string id, string? displayName)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return new ToolVisual(GetCompactLabel(displayName), Icon.Apps);
            }

            return id switch
            {
                VoxelToolIds.FaceFill => new ToolVisual("Fill", TwinIcon(ToolIds.Fill, Icon.PaintBucket)),
                VoxelToolIds.FaceReplace => new ToolVisual("Replacer", TwinIcon(ToolIds.Replacer, Icon.PaintBrush)),
                VoxelToolIds.FacePaint => new ToolVisual("Paint", Icon.PaintBrush),
                VoxelToolIds.FaceDropper => new ToolVisual("Dropper", Icon.Syringe),
                VoxelToolIds.FaceEraseOverride => new ToolVisual("Erase", Icon.Eraser),
                VoxelToolIds.VoxelCreate => new ToolVisual("Add", Icon.CubeAdd),
                VoxelToolIds.VoxelDelete => new ToolVisual("Remove", Icon.Delete, CustomGlyph: PixlPunktCodicon.CubeSubtract),
                VoxelToolIds.VoxelMove => new ToolVisual("Move", Icon.ArrowMove, CustomGlyph: PixlPunktCodicon.CubeMove),
                VoxelToolIds.VoxelSelect => new ToolVisual("Select", Icon.CubeMultiple),
                VoxelToolIds.Lighting => new ToolVisual("Lighting", Icon.Lightbulb),
                VoxelToolIds.Pan => new ToolVisual("Pan", Icon.HandLeft),
                VoxelToolIds.Zoom => new ToolVisual("Zoom", Icon.ZoomIn),
                _ => new ToolVisual(GetCompactLabel(displayName), Icon.Apps),
            };
        }

        /// <summary>The icon of the pixel tool a voxel tool is the counterpart of, on the strip as on the rail.</summary>
        private static Icon TwinIcon(string pixelToolId, Icon fallback)
            => ToolRegistry.Shared.GetById(pixelToolId)?.Settings?.Icon ?? fallback;

        private static string GetCompactLabel(string? displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                return "Tool";

            return displayName switch
            {
                "Face Paint" => "Paint",
                "Face Dropper" => "Dropper",
                "Face Erase" => "Erase",
                "Face Override Erase" => "Erase",
                "Voxel Add" => "Add",
                "Voxel Remove" => "Remove",
                "Voxel Create" => "Add",
                "Voxel Delete" => "Remove",
                "Voxel Select" => "Select",
                "Voxel Move" => "Move",
                _ => displayName.StartsWith("Voxel ", StringComparison.OrdinalIgnoreCase) ? displayName[6..] :
                     displayName.StartsWith("Face ", StringComparison.OrdinalIgnoreCase) ? displayName[5..] :
                     displayName
            };
        }

        private void UpdateScrollBars()
        {
            if (_orientation == Orientation.Vertical)
            {
                _scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                _scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            else
            {
                _scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                _scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            }
        }
    }
}
