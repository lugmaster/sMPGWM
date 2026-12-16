using System;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.GameplayDataSystem;

public partial class DefinitionStartup : Node
{
    private static readonly ContextLogger Log = new(nameof(DefinitionStartup));
    public override void _Ready()
    {
        try
        {
            Log.Debug("Preparing gameplay definitions and presentation assets.");
            GameplayDefinitions.Initialize();
            var data = GameplayDefinitions.Current;
            ShipSystem.ShipPreparation.Prepare(data.Ships.All);
            SpaceStationSystem.SpaceStationPreparation.Prepare(data.SpaceStations.All);
            VfxSystem.VfxAssetProvider.Prepare(data.Ships.All, data.SpaceStations.All,
                data.WeaponPresentations.All, data.ToolPresentations.All);
            Log.Debug("Gameplay definitions and presentation assets are ready.");
        }
        catch (Exception error)
        {
            var message = $"Failed to prepare definitions at startup: {error.Message}";
            if (GameFlowManager.Instance != null) GameFlowManager.Instance.QuitWithOsError(message, error);
            else
            {
                Log.Error(message, error);
                GetTree().Quit(1);
            }
        }
    }
}
