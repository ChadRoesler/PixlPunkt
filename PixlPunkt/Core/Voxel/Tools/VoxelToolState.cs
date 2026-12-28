using PixlPunkt.Core.Tools.Settings;

namespace PixlPunkt.Core.Voxel.Tools
{
    /// <summary>Minimal state container for voxel workspace active tool and settings synchronization.</summary>
    public sealed class VoxelToolState
    {
        private readonly IVoxelToolRegistry _registry;
        private string? _activeToolId;
        private readonly HashSet<string> _wiredPluginSettings = [];

        public VoxelToolState(IVoxelToolRegistry? registry = null)
        {
            _registry = registry ?? VoxelToolRegistry.Shared;
            VoxelBuiltInTools.RegisterAll(_registry);
            _registry.ToolsChanged += OnRegistryToolsChanged;

            _activeToolId = _registry.RegisteredIds.FirstOrDefault();
        }

        public IVoxelToolRegistry Registry => _registry;

        public string? ActiveToolId => _activeToolId;

        public IVoxelToolRegistration? ActiveRegistration
            => _activeToolId != null ? _registry.GetById(_activeToolId) : null;

        private readonly Dictionary<string, ToolSettingsBase> _ownSettings = [];

        /// <summary>
        /// Gives this state its own settings object for a tool, shown instead of the one the
        /// tool was registered with. A registration's settings are shared by every open document;
        /// the light is each document's own, so each voxel workspace brings its own here and the
        /// options bar edits that document's light and nobody else's.
        /// </summary>
        public void UseOwnSettings(string toolId, ToolSettingsBase settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (string.IsNullOrWhiteSpace(toolId)) return;

            _ownSettings[toolId] = settings;
            settings.Changed += () =>
            {
                if (_activeToolId == toolId)
                    OptionsChanged?.Invoke();
            };
        }

        public ToolSettingsBase? ActiveSettings
        {
            get
            {
                if (_activeToolId != null && _ownSettings.TryGetValue(_activeToolId, out var own))
                    return own;

                var settings = ActiveRegistration?.Settings;
                if (settings == null || _activeToolId == null) return settings;

                if (_wiredPluginSettings.Add(_activeToolId))
                {
                    settings.Changed += () => OptionsChanged?.Invoke();
                }

                return settings;
            }
        }

        public event Action<string?>? ActiveToolChanged;
        public event Action? OptionsChanged;

        public bool SetActiveTool(string toolId)
        {
            if (string.IsNullOrWhiteSpace(toolId) || !_registry.IsRegistered(toolId))
                return false;

            if (_activeToolId == toolId)
                return true;

            _activeToolId = toolId;
            PixlPunkt.Core.Logging.StepRecorder.RecordAction("Voxel tool", toolId);
            ActiveToolChanged?.Invoke(_activeToolId);
            OptionsChanged?.Invoke();
            return true;
        }

        private void OnRegistryToolsChanged()
        {
            bool activeStillValid = !string.IsNullOrWhiteSpace(_activeToolId) && _registry.IsRegistered(_activeToolId!);
            if (activeStillValid)
            {
                OptionsChanged?.Invoke();
                return;
            }

            _activeToolId = _registry.RegisteredIds.FirstOrDefault();
            ActiveToolChanged?.Invoke(_activeToolId);
            OptionsChanged?.Invoke();
        }
    }
}
