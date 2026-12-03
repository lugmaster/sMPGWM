using System;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Scripts.PlayerControllerSystem;

public sealed class PlayerInputPolicy
{
    private bool _sessionIsActive;
    private bool _shipActive = true;
    private bool _hasBlockingWindow;

    private bool _hasPendingAcknowledgement;
    private bool _abilityTargeting;
    private bool _abilityWaitingForRelease;
    private bool _inventoryInteractionAvailable;
    private bool _presentationPreparing;
    private bool _dockingLocked;
    private bool _docked;
    private bool SessionAvailable => _sessionIsActive && !_presentationPreparing;
    public bool CanControlPlayer => SessionAvailable && _shipActive && !_dockingLocked && !_hasBlockingWindow && !_hasPendingAcknowledgement;

    // Contexts overlap: targeting captures flight pointer actions while movement remains available.
    public bool IsContextAvailable(InputContext context) => context switch
    {
        InputContext.Flight => CanControlPlayer,
        InputContext.AbilityTargeting => CanControlPlayer && _abilityTargeting,
        InputContext.MenuShortcuts => SessionAvailable && !_hasPendingAcknowledgement,
        InputContext.MenuInteraction => SessionAvailable,
        InputContext.InventoryInteraction => SessionAvailable && _shipActive && !_hasPendingAcknowledgement && _inventoryInteractionAvailable,
        InputContext.StationControls => CanControlPlayer,
        InputContext.Communications => SessionAvailable && _shipActive && !_hasBlockingWindow && !_hasPendingAcknowledgement,
        InputContext.Docked => SessionAvailable && _shipActive && _docked && !_hasPendingAcknowledgement,
        _ => false
    };

    public bool CanUseFlightPointerActions(bool pointerOverUi) =>
        IsContextAvailable(InputContext.Flight) && !pointerOverUi && !_abilityTargeting && !_abilityWaitingForRelease;

    public void SetAbilityTargeting(bool active, bool waitingForRelease)
    {
        _abilityTargeting = active;
        _abilityWaitingForRelease = waitingForRelease;
    }

    public void SetInventoryInteractionAvailable(bool available) => _inventoryInteractionAvailable = available;

    public void SetDockingState(bool locked, bool docked)
    {
        var wasAllowed = CanControlPlayer;
        _dockingLocked = locked;
        _docked = docked;
        NotifyChanged(wasAllowed);
    }

    // UI restrictions are evaluated at the input event, avoiding a second copy of focus/capture state.
    public static bool AllowsMenuShortcut(InputRestriction restrictions, bool isMainMenu) =>
        (restrictions & (InputRestriction.BindingCapture | InputRestriction.RequiredAcknowledgement)) == 0 &&
        (isMainMenu || (restrictions & InputRestriction.TextEntry) == 0);

    public void SetHasPendingAcknowledgement(bool pending)
    {
        var wasAllowed = CanControlPlayer;
        _hasPendingAcknowledgement = pending;
        NotifyChanged(wasAllowed);
    }
    public event Action<bool>? CanControlPlayerChanged;

    public void SetShipActive(bool active)
    {
        var wasAllowed = CanControlPlayer;
        _shipActive = active;
        NotifyChanged(wasAllowed);
    }

    public void SetSessionActive(bool active)
    {
        var wasAllowed = CanControlPlayer;
        _sessionIsActive = active;
        NotifyChanged(wasAllowed);
    }

    internal void SetPresentationPreparing(bool preparing)
    {
        var wasAllowed = CanControlPlayer;
        _presentationPreparing = preparing;
        NotifyChanged(wasAllowed);
    }

    public void SetHasBlockingWindow(bool blocking)
    {
        var wasAllowed = CanControlPlayer;
        _hasBlockingWindow = blocking;
        NotifyChanged(wasAllowed);
    }

    private void NotifyChanged(bool wasAllowed)
    {
        if (wasAllowed != CanControlPlayer)
            CanControlPlayerChanged?.Invoke(CanControlPlayer);
    }
}
