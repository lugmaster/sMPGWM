using System;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.GameplayDataSystem;

public partial class DefinitionStartup : Node
{
    public override void _Ready()
    {
        try
        {
            GameplayDefinitions.Initialize();
            ShipSystem.ShipPreparation.Prepare(GameplayDefinitions.Current.Ships.All);
            SpaceStationSystem.SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
            VfxSystem.VfxAssetProvider.Prepare(GameplayDefinitions.Current.Ships.All, GameplayDefinitions.Current.SpaceStations.All);
        }
        catch (Exception error)
        {
            var message = $"Failed to prepare definitions at startup: {error.Message}";
            if (GameFlowManager.Instance != null) GameFlowManager.Instance.QuitWithOsError(message);
            else
            {
                Logger.Error(message);
                GetTree().Quit(1);
            }
        }
    }
}
