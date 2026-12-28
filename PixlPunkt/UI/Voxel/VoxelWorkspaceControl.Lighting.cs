using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Document.Layer;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Imaging;
using PixlPunkt.Core.Logging;
using PixlPunkt.Core.Palette;
using PixlPunkt.Core.Tile;
using PixlPunkt.Core.Voxel;
using PixlPunkt.Core.Voxel.Editing;
using PixlPunkt.Core.Voxel.Tools;
using PixlPunkt.PluginSdk.Voxel;
using PixlPunkt.UI.Controls;
using PixlPunkt.UI.Helpers;
using PixlPunkt.UI.Voxel.Tools;
using Windows.System;
using Windows.Storage.Pickers;
using Windows.UI.Core;

namespace PixlPunkt.UI.Voxel
{
    public sealed partial class VoxelWorkspaceControl
    {
        // ════════════════════════════════════════════════════════════════════
        // LIGHTING CONTROLS
        // ════════════════════════════════════════════════════════════════════

        private void LightingControls_Changed(object sender, RoutedEventArgs e)
            => ApplyLightingFromControls();

        private void LightingColor_Changed(object sender, uint e)
            => ApplyLightingFromControls();

        private void LightingShadowColor_Changed(object sender, uint e)
            => ApplyLightingFromControls();

        private void LightingShadowStrengthSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_suppressLightingUiSync) return;
            if (LightingShadowStrengthBox != null && !NearlyEqual(LightingShadowStrengthBox.Value, e.NewValue))
            {
                _suppressLightingUiSync = true;
                LightingShadowStrengthBox.Value = e.NewValue;
                _suppressLightingUiSync = false;
            }
            ApplyLightingFromControls();
        }

        private void LightingShadowStrengthBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_suppressLightingUiSync) return;
            if (LightingShadowStrengthSlider != null && !NearlyEqual(LightingShadowStrengthSlider.Value, sender.Value))
            {
                _suppressLightingUiSync = true;
                LightingShadowStrengthSlider.Value = sender.Value;
                _suppressLightingUiSync = false;
            }
            ApplyLightingFromControls();
        }

        private void LightingIntensitySlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_suppressLightingUiSync) return;
            if (LightingIntensityBox != null && !NearlyEqual(LightingIntensityBox.Value, e.NewValue))
            {
                _suppressLightingUiSync = true;
                LightingIntensityBox.Value = e.NewValue;
                _suppressLightingUiSync = false;
            }
            ApplyLightingFromControls();
        }

        private void LightingIntensityBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_suppressLightingUiSync) return;
            if (LightingIntensitySlider != null && !NearlyEqual(LightingIntensitySlider.Value, sender.Value))
            {
                _suppressLightingUiSync = true;
                LightingIntensitySlider.Value = sender.Value;
                _suppressLightingUiSync = false;
            }
            ApplyLightingFromControls();
        }

        /// <summary>The smallest end radius a light with radii may have, in voxels (0 would mean "none").</summary>
        private const float MinFalloffEnd = 0.5f;

        private void LightingFalloffStartSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
            => FalloffSliderMoved(LightingFalloffStartBox, e.NewValue);

        private void LightingFalloffStartBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
            => FalloffBoxTyped(LightingFalloffStartSlider, sender.Value);

        private void LightingFalloffEndSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
            => FalloffSliderMoved(LightingFalloffEndBox, e.NewValue);

        private void LightingFalloffEndBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
            => FalloffBoxTyped(LightingFalloffEndSlider, sender.Value);

        private void FalloffSliderMoved(NumberBox? box, double value)
        {
            if (_suppressLightingUiSync) return;
            if (box != null && !NearlyEqual(box.Value, value))
            {
                _suppressLightingUiSync = true;
                box.Value = value;
                _suppressLightingUiSync = false;
            }
            ApplyLightingFromControls();
        }

        /// <summary>
        /// A radius typed into the box. The box goes further than the slider does (a big model
        /// wants a big radius, and a slider that long could not be set finely), so the slider is
        /// stretched to hold the number instead of clipping it.
        /// </summary>
        private void FalloffBoxTyped(Slider? slider, double value)
        {
            if (_suppressLightingUiSync || double.IsNaN(value)) return;
            if (slider != null && !NearlyEqual(slider.Value, value))
            {
                _suppressLightingUiSync = true;
                if (value > slider.Maximum) slider.Maximum = value;
                slider.Value = value;
                _suppressLightingUiSync = false;
            }
            ApplyLightingFromControls();
        }

        private void LightingPosition_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
            => ApplyLightingFromControls();

        private void UpdateVoxelSelectionStatusText(string? custom = null)
        {
            if (VoxelSelectionStatusText == null)
                return;

            if (!string.IsNullOrWhiteSpace(custom))
            {
                VoxelSelectionStatusText.Text = custom!;
                return;
            }

            int count = _editEngine.Selection.Count;
            string activeTool = _voxelToolState.ActiveRegistration?.DisplayName ?? "None";
            VoxelSelectionStatusText.Text =
                $"Selection: {count} voxel{(count == 1 ? "" : "s")}. Active Tool: {activeTool}. " +
                "RMB drag orbits. Use move buttons for nudges.";
        }

        private void ClearVoxelSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_editEngine.ClearSelection())
            {
                UpdateVoxelSelectionStatusText("Cleared voxel selection.");
            }
            else
            {
                UpdateVoxelSelectionStatusText();
            }
        }

        private void ExpandVoxelSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_editEngine.ExpandSelectionConnected())
            {
                UpdateVoxelSelectionStatusText("Expanded selection to connected voxels.");
            }
            else
            {
                UpdateVoxelSelectionStatusText("Expand selection: no connected voxels to expand.");
            }
        }

        private void MoveSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string tag })
                return;

            var parts = tag.Split(',');
            if (parts.Length != 3 ||
                !int.TryParse(parts[0], out int dx) ||
                !int.TryParse(parts[1], out int dy) ||
                !int.TryParse(parts[2], out int dz))
            {
                return;
            }

            if (_editEngine.MoveSelection(new Int3(dx, dy, dz)))
            {
                UpdateVoxelSelectionStatusText($"Moved selection by ({dx},{dy},{dz}).");
            }
            else
            {
                UpdateVoxelSelectionStatusText($"Move blocked for delta ({dx},{dy},{dz}).");
            }
        }

        /// <summary>True when the next undo step on the document's history is a voxel edit.</summary>
        public bool CanUndoVoxelEdits => _editEngine.History.CanUndoVoxel;

        /// <summary>True when the next redo step on the document's history is a voxel edit.</summary>
        public bool CanRedoVoxelEdits => _editEngine.History.CanRedoVoxel;

        /// <summary>
        /// Undoes the top history item if it is a voxel edit. Returns false when it is a canvas
        /// item, which the caller should route to the canvas host instead.
        /// </summary>
        public bool TryUndoVoxelEdit()
        {
            FlushPendingLightingHistory();
            if (!_editEngine.Undo())
                return false;

            UpdateVoxelSelectionStatusText("Undo voxel edit.");
            return true;
        }

        public bool TryRedoVoxelEdit()
        {
            FlushPendingLightingHistory();
            if (!_editEngine.Redo())
                return false;

            UpdateVoxelSelectionStatusText("Redo voxel edit.");
            return true;
        }

        public bool IsWorkspaceFocused()
        {
            if (XamlRoot == null)
                return false;

            var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            if (focused == null)
                return false;

            return IsDescendantOf(this, focused);
        }

        private bool IsViewportFocused()
        {
            if (ViewportHost == null || XamlRoot == null)
                return false;

            var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            if (focused == null)
                return false;

            return IsDescendantOf(ViewportHost, focused);
        }

        private static bool IsDescendantOf(DependencyObject ancestor, DependencyObject? element)
        {
            var cur = element;
            while (cur != null)
            {
                if (ReferenceEquals(cur, ancestor))
                    return true;
                cur = VisualTreeHelper.GetParent(cur);
            }

            return false;
        }

        private bool TryPickFaceFromScreen(float screenX, float screenY, out VoxelFaceHit hit)
        {
            hit = default;
            if (!TryPickVoxelFaceAtHostPoint(new Windows.Foundation.Point(screenX, screenY), out var picked) || _lastVolume == null)
                return false;

            float half = _lastVolume.Size * 0.5f;
            var center = new Vector3(
                picked.X + 0.5f - half,
                picked.Y + 0.5f - half,
                picked.Z + 0.5f - half);
            var pose = _camera.GetCameraPose();
            float distance = Vector3.Distance(pose.Position, center);
            uint color = PackedBgraFromRgba(_lastVolume.GetFaceColor(picked.X, picked.Y, picked.Z, picked.Face));

            hit = new VoxelFaceHit(
                new Int3(picked.X, picked.Y, picked.Z),
                ToVoxelFace(picked.Face),
                distance,
                color);
            return true;
        }

        private bool TryPickVoxelFromScreen(float screenX, float screenY, out VoxelVoxelHit hit)
        {
            hit = default;
            if (!TryPickVoxelFaceAtHostPoint(new Windows.Foundation.Point(screenX, screenY), out var picked) || _lastVolume == null)
                return false;

            float half = _lastVolume.Size * 0.5f;
            var center = new Vector3(
                picked.X + 0.5f - half,
                picked.Y + 0.5f - half,
                picked.Z + 0.5f - half);
            var pose = _camera.GetCameraPose();
            float distance = Vector3.Distance(pose.Position, center);

            hit = new VoxelVoxelHit(
                new Int3(picked.X, picked.Y, picked.Z),
                distance,
                ToVoxelFace(picked.Face));
            return true;
        }

        private void SetFaceColorFromTool(int x, int y, int z, VoxelFace face, uint bgra)
        {
            var coreFace = ToCoreFace(face);
            var state = _document.VoxelPreviewState;
            bool hadOverrideBefore = state.TryGetFaceColorOverride(x, y, z, coreFace, out uint beforeOverrideColor);
            bool openedTransaction = !_editEngine.History.IsTransactionOpen;

            if (openedTransaction)
                _editEngine.BeginHistoryTransaction("Voxel Face Color");

            try
            {
                if (!_editEngine.SetFaceColor(x, y, z, coreFace, bgra))
                {
                    if (openedTransaction)
                        _editEngine.CancelHistoryTransaction();
                    return;
                }

                state.HasState = true;
                state.SetFaceColorOverride(x, y, z, coreFace, bgra);

                _editEngine.History.Push(new VoxelCommandHistory.DelegateCommand(
                    "Voxel Face Override",
                    undo: () =>
                    {
                        if (hadOverrideBefore)
                            state.SetFaceColorOverride(x, y, z, coreFace, beforeOverrideColor);
                        else
                            state.RemoveFaceColorOverride(x, y, z, coreFace);

                        PersistVoxelPreviewStateToDocument();
                    },
                    redo: () =>
                    {
                        state.SetFaceColorOverride(x, y, z, coreFace, bgra);
                        PersistVoxelPreviewStateToDocument();
                    }));

                _document.VoxelModel.SourceKind = VoxelModelSourceKind.Hybrid;
                PersistVoxelPreviewStateToDocument();
                if (openedTransaction)
                    _editEngine.CommitHistoryTransaction();
            }
            catch
            {
                if (openedTransaction)
                    _editEngine.CancelHistoryTransaction();
                throw;
            }
        }

        /// <summary>
        /// Paints all six faces of one voxel (the face-paint brush with Shift held), as one undo
        /// step. Faces already that colour are left alone; a voxel already that colour all over
        /// leaves nothing in the history.
        /// </summary>
        private void PaintWholeVoxelFromTool(int x, int y, int z, uint bgra)
        {
            bool openedTransaction = !_editEngine.History.IsTransactionOpen;
            if (openedTransaction)
                _editEngine.BeginHistoryTransaction("Paint Voxel");

            try
            {
                foreach (VoxelFace face in WholeVoxel)
                    SetFaceColorFromTool(x, y, z, face, bgra);

                if (openedTransaction)
                    _editEngine.CommitHistoryTransaction();
            }
            catch
            {
                if (openedTransaction)
                    _editEngine.CancelHistoryTransaction();
                throw;
            }
        }

        /// <summary>
        /// Sets many faces to one colour as one undo step (the bucket). The model is written in
        /// one go by the edit engine and redrawn once; the per-face overrides that survive a
        /// rebuild from the tiles are written in one pass beside it.
        /// </summary>
        /// <returns>How many faces changed.</returns>
        private int FillFacesFromTool(IReadOnlyList<VoxelFaceRef> faces, uint bgra)
        {
            if (faces == null || faces.Count == 0)
                return 0;

            var state = _document.VoxelPreviewState;
            bool openedTransaction = !_editEngine.History.IsTransactionOpen;
            if (openedTransaction)
                _editEngine.BeginHistoryTransaction("Fill Faces");

            try
            {
                var changed = _editEngine.SetFaceColors(faces, bgra, "Fill Faces");
                if (changed.Count == 0)
                {
                    if (openedTransaction)
                        _editEngine.CancelHistoryTransaction();
                    return 0;
                }

                // What each face's override was, so undo can put exactly that back.
                var existing = IndexFaceOverrides(state);
                var before = new (VoxelFaceRef Face, bool Present, uint Color)[changed.Count];
                var after = new (VoxelFaceRef Face, bool Present, uint Color)[changed.Count];
                for (int i = 0; i < changed.Count; i++)
                {
                    var f = changed[i].Face;
                    bool had = existing.TryGetValue((f.X, f.Y, f.Z, f.Face), out int at);
                    before[i] = (f, had, had ? state.FaceColorOverrides[at].ColorBgra : 0u);
                    after[i] = (f, true, bgra);
                }

                state.HasState = true;
                WriteFaceOverrides(state, after);

                _editEngine.History.Push(new VoxelCommandHistory.DelegateCommand(
                    "Fill Face Overrides",
                    undo: () =>
                    {
                        WriteFaceOverrides(state, before);
                        PersistVoxelPreviewStateToDocument();
                    },
                    redo: () =>
                    {
                        WriteFaceOverrides(state, after);
                        PersistVoxelPreviewStateToDocument();
                    }));

                _document.VoxelModel.SourceKind = VoxelModelSourceKind.Hybrid;
                PersistVoxelPreviewStateToDocument();
                if (openedTransaction)
                    _editEngine.CommitHistoryTransaction();
                return changed.Count;
            }
            catch
            {
                if (openedTransaction)
                    _editEngine.CancelHistoryTransaction();
                throw;
            }
        }

        private static Dictionary<(int, int, int, Face), int> IndexFaceOverrides(VoxelPreviewDocumentState state)
        {
            var list = state.FaceColorOverrides;
            var index = new Dictionary<(int, int, int, Face), int>(list.Count);
            for (int i = 0; i < list.Count; i++)
                index[(list[i].X, list[i].Y, list[i].Z, list[i].Face)] = i;
            return index;
        }

        /// <summary>
        /// Writes a batch of face overrides (set to a colour, or removed) in one pass. The
        /// override list is searched end to end for every single write otherwise, which a fill
        /// of a few thousand faces turns into millions of comparisons.
        /// </summary>
        private static void WriteFaceOverrides(
            VoxelPreviewDocumentState state,
            IReadOnlyList<(VoxelFaceRef Face, bool Present, uint Color)> entries)
        {
            var list = state.FaceColorOverrides;
            var index = IndexFaceOverrides(state);
            HashSet<int>? removed = null;

            for (int i = 0; i < entries.Count; i++)
            {
                var (f, present, color) = entries[i];
                var key = (f.X, f.Y, f.Z, f.Face);
                if (present)
                {
                    if (index.TryGetValue(key, out int at))
                    {
                        list[at].ColorBgra = color;
                    }
                    else
                    {
                        list.Add(new VoxelFaceColorOverride(f.X, f.Y, f.Z, f.Face, color));
                        index[key] = list.Count - 1;
                    }
                }
                else if (index.TryGetValue(key, out int at))
                {
                    (removed ??= []).Add(at);
                }
            }

            if (removed == null)
                return;

            var kept = new List<VoxelFaceColorOverride>(list.Count - removed.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (!removed.Contains(i))
                    kept.Add(list[i]);
            }
            list.Clear();
            list.AddRange(kept);
        }

        private static readonly VoxelFace[] WholeVoxel =
        [
            VoxelFace.Front, VoxelFace.Back, VoxelFace.Left, VoxelFace.Right, VoxelFace.Top, VoxelFace.Bottom,
        ];

        private void ClearFaceColorOverrideFromTool(int x, int y, int z, VoxelFace face)
        {
            var coreFace = ToCoreFace(face);
            var state = _document.VoxelPreviewState;
            if (!state.TryGetFaceColorOverride(x, y, z, coreFace, out _))
                return;

            var before = CaptureWorkspaceHistorySnapshot();
            ClearManualFaceColorOverride(x, y, z, coreFace);
            var after = CaptureWorkspaceHistorySnapshot();

            _editEngine.History.Push(new VoxelCommandHistory.DelegateCommand(
                "Erase Face Override",
                undo: () => RestoreWorkspaceHistorySnapshot(before),
                redo: () => RestoreWorkspaceHistorySnapshot(after)));
        }

        private void SetVoxelFromTool(int x, int y, int z, uint colorBgra)
        {
            if (_editEngine.CreateVoxel(x, y, z, colorBgra))
            {
                _document.VoxelModel.SourceKind = VoxelModelSourceKind.Hybrid;
            }
        }

        private void ClearVoxelFromTool(int x, int y, int z)
        {
            if (_editEngine.DeleteVoxel(x, y, z))
            {
                _document.VoxelModel.SourceKind = VoxelModelSourceKind.Hybrid;
            }
        }

        private void MoveSelectionFromTool(Int3 delta, VoxelMoveMode mode)
        {
            if (_editEngine.MoveSelection(delta, mode))
            {
                _document.VoxelModel.SourceKind = VoxelModelSourceKind.Hybrid;
            }
        }

        private void ClearSelectionFromTool()
            => _editEngine.ClearSelection();

        private void SetSelectionFromTool(IEnumerable<Int3> voxels, VoxelSelectionMode mode)
            => _editEngine.SetSelection(voxels, mode);

        private void ExpandSelectionFromTool()
            => _editEngine.ExpandSelectionConnected();

        private VoxelViewportState BuildViewportState()
            => new(
                (int)MathF.Round(MathF.Max(1f, _camera.ViewportWidth)),
                (int)MathF.Round(MathF.Max(1f, _camera.ViewportHeight)),
                _camera.Pitch,
                _camera.Yaw,
                _camera.ZoomPercent,
                _camera.CurrentSnapName,
                PixelPreviewCheckBox?.IsChecked == true);

        private VoxelLightingSettings GetLightingSettingsSnapshot()
        {
            var ws = _document.VoxelWorkspace;
            return new VoxelLightingSettings
            {
                Enabled = ws.LightingEnabled,
                Position = new Vector3(ws.LightPosX, ws.LightPosY, ws.LightPosZ),
                LightColorBgra = ws.LightColorBgra,
                ShadowColorBgra = ws.ShadowColorBgra,
                ShadowStrength = ws.LightShadowStrength,
                Intensity = ws.LightIntensity,
                Falloff = ws.LightFalloff,
                FalloffStart = ws.LightFalloffStart,
                FalloffEnd = ws.LightFalloffEnd,
                CastShadows = ws.LightCastShadows,
            };
        }

        private void EnsureRecommendedLightingDefaultsForCurrentVolume()
        {
            if (_lastVolume == null || _lastVolume.OccupiedCount <= 0)
                return;

            int size = Math.Max(1, _lastVolume.Size);
            if (_lastAutoLightingPresetVolumeSize == size)
                return;

            var ws = _document.VoxelWorkspace;
            if (!IsLegacyLightingDefaults(ws))
            {
                _lastAutoLightingPresetVolumeSize = size;
                GiveLegacyLightItsRadii();
                return;
            }

            float scale = MathF.Max(1f, size);
            ws.LightPosX = scale * 1.15f;
            ws.LightPosY = scale * 1.55f;
            ws.LightPosZ = scale * 1.15f;
            ws.LightIntensity = 1.1f;
            ws.LightFalloff = 0.75f / scale;
            ws.LightColorBgra = 0xFFFFFFFF;
            ws.ShadowColorBgra = 0xC0000000;
            ws.LightShadowStrength = 1f;

            // A light nobody has set up yet gets rings that frame the model: the near side inside
            // full strength, the far side well into the fade.
            GetModelSphere(out var centre, out float radius);
            var radii = VoxelLightFalloff.Recommended(
                Vector3.Distance(new Vector3(ws.LightPosX, ws.LightPosY, ws.LightPosZ), centre), radius);
            ws.LightFalloffStart = radii.Start;
            ws.LightFalloffEnd = radii.End;

            _lastAutoLightingPresetVolumeSize = size;
            SyncLightingControlsFromDocument();
        }

        /// <summary>The model as a ball: the middle of what is occupied, and how far its corners reach.</summary>
        private void GetModelSphere(out Vector3 centre, out float radius)
        {
            if (_hasOccupiedBounds)
            {
                centre = (_occupiedBoundsMin + _occupiedBoundsMax) * 0.5f;
                // The bounds are of voxel centres: add the half voxel to its corner.
                radius = Vector3.Distance(_occupiedBoundsMin, _occupiedBoundsMax) * 0.5f + 0.87f;
                return;
            }

            centre = Vector3.Zero;
            radius = MathF.Max(1f, (_lastVolume?.Size ?? 1) * 0.87f);
        }

        /// <summary>
        /// A light saved before it had radii (<c>LightFalloffEnd == 0</c>) is given the pair that
        /// lights THIS model the way its old falloff number did, with its intensity scaled to
        /// match where needed, so the file looks as it did and has rings to show for it.
        /// </summary>
        private void GiveLegacyLightItsRadii()
        {
            var ws = _document.VoxelWorkspace;
            if (VoxelLightFalloff.HasRadii(ws.LightFalloffEnd) || _lastVolume == null || _lastVolume.OccupiedCount <= 0)
                return;

            GetModelSphere(out var centre, out float radius);
            float toCentre = Vector3.Distance(new Vector3(ws.LightPosX, ws.LightPosY, ws.LightPosZ), centre);
            var radii = VoxelLightFalloff.FromLegacy(ws.LightFalloff, MathF.Max(0f, toCentre - radius), toCentre + radius);

            ws.LightFalloffStart = MathF.Min(radii.Start, VoxelLightingToolSettings.MaxFalloffRadius);
            ws.LightFalloffEnd = Math.Clamp(radii.End, MinFalloffEnd, VoxelLightingToolSettings.MaxFalloffRadius);
            ws.LightIntensity = Math.Clamp(ws.LightIntensity * radii.IntensityScale, 0f, 8f);
            _pixelPreviewSpriteCache = null;
            SyncLightingControlsFromDocument();
        }

        // ════════════════════════════════════════════════════════════════════
        // THE FALLOFF RINGS
        // ════════════════════════════════════════════════════════════════════

        private const int FalloffRingSegments = 64;
        private Canvas? _lightRingCanvas;
        private readonly Polyline[] _lightRings = new Polyline[6];

        /// <summary>
        /// Set when a lighting control or the light handle was the last thing touched, so the
        /// rings are up while the light is being worked on and out of the way while painting.
        /// </summary>
        private bool _showFalloffRings;

        /// <summary>
        /// Draws where the light's fade starts and stops: for each of the two radii, three
        /// circles round the light, one in each of the XY, YZ and XZ planes, which together read
        /// as a ball from any angle. The start rings are solid, the end rings dashed.
        /// </summary>
        /// <remarks>
        /// Chad, 27 Dec 2026, with a sketch of three rings making a sphere: "being able to see
        /// where the falloff starts and stops (this was a thing i loved in maya that made lighting
        /// soooo much easier)."
        /// </remarks>
        private void UpdateLightFalloffRings()
        {
            if (LightHandleLayer == null)
                return;

            var ws = _document.VoxelWorkspace;
            bool lightIsBeingWorkedOn =
                _showFalloffRings ||
                _pointerDragMode == PointerDragMode.LightHandle ||
                string.Equals(_voxelToolState.ActiveToolId, VoxelToolIds.Lighting, StringComparison.Ordinal);

            Windows.Foundation.Rect imageRect = default;
            bool show = _lastVolume != null && _lastVolume.OccupiedCount > 0 &&
                        ws.LightingEnabled &&
                        VoxelLightFalloff.HasRadii(ws.LightFalloffEnd) &&
                        lightIsBeingWorkedOn &&
                        TryGetPresentedImageRectInHostDip(out imageRect);
            if (!show)
            {
                if (_lightRingCanvas != null)
                    _lightRingCanvas.Visibility = Visibility.Collapsed;
                return;
            }

            if (_lightRingCanvas == null)
            {
                _lightRingCanvas = new Canvas { IsHitTestVisible = false };
                for (int i = 0; i < _lightRings.Length; i++)
                {
                    bool endRing = i >= 3;
                    _lightRings[i] = new Polyline
                    {
                        StrokeThickness = endRing ? 1.0 : 1.5,
                        Opacity = endRing ? 0.75 : 0.95,
                        StrokeLineJoin = PenLineJoin.Round,
                        IsHitTestVisible = false,
                    };
                    if (endRing)
                        _lightRings[i].StrokeDashArray = new DoubleCollection { 5, 4 };
                    _lightRingCanvas.Children.Add(_lightRings[i]);
                }
                LightHandleLayer.Children.Insert(0, _lightRingCanvas);    // under the handle
            }

            _lightRingCanvas.Visibility = Visibility.Visible;
            // A ring is usually bigger than the picture: keep it inside the viewport image.
            _lightRingCanvas.Clip = new RectangleGeometry { Rect = imageRect };

            var lightColor = BgraToColor(ws.LightColorBgra);
            lightColor.A = 255;
            var stroke = new SolidColorBrush(lightColor);
            Vector3 light = GetCurrentLightPosition();

            for (int i = 0; i < _lightRings.Length; i++)
            {
                var ring = _lightRings[i];
                float radius = i < 3 ? ws.LightFalloffStart : ws.LightFalloffEnd;
                if (radius <= 0.01f)
                {
                    ring.Visibility = Visibility.Collapsed;
                    continue;
                }

                (Vector3 u, Vector3 v) = (i % 3) switch
                {
                    0 => (Vector3.UnitX, Vector3.UnitY),
                    1 => (Vector3.UnitY, Vector3.UnitZ),
                    _ => (Vector3.UnitX, Vector3.UnitZ),
                };

                var points = new PointCollection();
                bool projected = true;
                for (int s = 0; s <= FalloffRingSegments; s++)
                {
                    float angle = s * (MathF.Tau / FalloffRingSegments);
                    Vector3 world = light + ((u * MathF.Cos(angle)) + (v * MathF.Sin(angle))) * radius;
                    if (!TryProjectWorldToHostDip(world, out var host, out _))
                    {
                        projected = false;
                        break;
                    }
                    points.Add(new Windows.Foundation.Point(host.X, host.Y));
                }

                ring.Stroke = stroke;
                ring.Points = points;
                ring.Visibility = projected ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private static bool IsLegacyLightingDefaults(VoxelWorkspaceDocumentState ws)
        {
            return NearlyEqual(ws.LightPosX, 32f) &&
                   NearlyEqual(ws.LightPosY, 48f) &&
                   NearlyEqual(ws.LightPosZ, 32f) &&
                   ws.LightColorBgra == 0xFFFFFFFF &&
                   ws.ShadowColorBgra == 0xC0000000 &&
                   NearlyEqual(ws.LightShadowStrength, 1f) &&
                   NearlyEqual(ws.LightIntensity, 1f) &&
                   NearlyEqual(ws.LightFalloff, 0.05f);
        }

        private void UpdateLightingSettingsFromTool(Action<VoxelLightingSettings> edit)
        {
            if (edit == null)
                return;

            var before = GetLightingSettingsSnapshot();
            var next = CloneLightingSettings(before);
            edit(next);
            if (!IsLightingSettingsEqual(before, next))
            {
                ApplyLightingSnapshotToWorkspace(next, before);
                SyncLightingControlsFromDocument();
            }
        }

        private static Face ToCoreFace(VoxelFace face)
            => face switch
            {
                VoxelFace.Front => Face.Front,
                VoxelFace.Back => Face.Back,
                VoxelFace.Left => Face.Left,
                VoxelFace.Right => Face.Right,
                VoxelFace.Top => Face.Top,
                VoxelFace.Bottom => Face.Bottom,
                _ => Face.Front,
            };

        private static VoxelFace ToVoxelFace(Face face)
            => face switch
            {
                Face.Front => VoxelFace.Front,
                Face.Back => VoxelFace.Back,
                Face.Left => VoxelFace.Left,
                Face.Right => VoxelFace.Right,
                Face.Top => VoxelFace.Top,
                Face.Bottom => VoxelFace.Bottom,
                _ => VoxelFace.Front,
            };
    }
}
