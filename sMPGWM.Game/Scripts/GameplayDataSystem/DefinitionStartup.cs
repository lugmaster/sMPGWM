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
            ShipSystem.ShipPreparation.Prepare(GameplayDefinitions.Current.Ships.All);
            SpaceStationSystem.SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
            VfxSystem.VfxAssetProvider.Prepare(GameplayDefinitions.Current.Ships.All, GameplayDefinitions.Current.SpaceStations.All);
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
