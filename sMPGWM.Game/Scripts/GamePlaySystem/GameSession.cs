using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

internal sealed record GameSession(
    PlayerController PlayerController,
    MessageController MessageController,
    NetworkManager NetworkManager)
{
    public ItemHotbarController ItemHotbarController { get; init; } = null!;
    public RestoredWorldState CaptureState() =>
        NetworkManager.GameplaySimulation.CaptureState(NetworkManager.SynchronizationCoordinator!.CompletedTick, ItemHotbarController.CaptureState());
}
