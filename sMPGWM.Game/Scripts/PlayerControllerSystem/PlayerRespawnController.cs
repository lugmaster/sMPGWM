using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.PlayerControllerSystem;

internal sealed class PlayerRespawnController : IDisposable
{
    private static readonly ContextLogger Log = new(nameof(PlayerRespawnController));

    private readonly PlayerController _player;
    private readonly NetworkManager _network;
    private PlayerSession? _owner;
    private ShipController? _ship;
    private AlertModal? _alert;
    private long _deadGeneration = -1;
    private bool _pending;
    private bool _active;

    public PlayerRespawnController(PlayerController player, NetworkManager network)
    {
        _player = player;
        _network = network;
        player.ParticipantChanged += Bind;
        network.ItemBindingChanged += Refresh;
        network.SessionReady += Activate;
        Bind(player.PlayerSession);
    }

    private void Activate() { _active = true; Refresh(); }

    private void Bind(PlayerSession? owner)
    {
        if (_owner != null)
        {
            _owner.ControlledShipChanged -= ShipChanged;
            _owner.Respawning -= BeginRespawn;
        }
        _owner = owner;
        if (owner != null)
        {
            owner.ControlledShipChanged += ShipChanged;
            owner.Respawning += BeginRespawn;
        }
        ShipChanged(_ship, owner?.ControlledShip);
    }

    private void ShipChanged(ShipController? previous, ShipController? next)
    {
        if (previous != null && next != null && _deadGeneration >= 0) BeginRespawn();
        if (_ship != null) _ship.ShipRuntime.Changed -= Refresh;
        _ship = next;
        if (_ship != null) _ship.ShipRuntime.Changed += Refresh;
        else DismissAlert();
        Refresh();
    }

    private void Refresh()
    {
        if (!_active || _ship == null || _owner == null || _ship != _owner.ControlledShip) return;
        if (!_ship.ShipRuntime.IsAlive)
        {
            _player.PlayerInputPolicy.SetShipActive(false);
            if (_deadGeneration < 0)
            {
                _deadGeneration = _owner.ControlGeneration;
                if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Ship destroyed: entity={_ship.EntityId}, generation={_deadGeneration}.");
            }
            if (!_pending && _alert == null)
                _alert = ModalController.Instance.ShowActionAlert(null!, "Ship destroyed",
                    $"Your ship will automatically respawn after {GameConfig.RespawnInterval / 1000:0.##} seconds.",
                    "Respawn", true, RequestRespawn);
            return;
        }
        if (_deadGeneration < 0 && !_pending) return;
        if (!_network.ItemBaselineReady || !_ship.ShipRuntime.IsInitialized ||
            _pending && _owner.ControlGeneration <= _deadGeneration) return;
        DismissAlert();
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Respawn bindings ready: entity={_ship.EntityId}, generation={_owner.ControlGeneration}.");
        _deadGeneration = -1;
        _pending = false;
        _player.ResumeRespawnView();
        _player.PlayerInputPolicy.SetShipActive(true);
        _player.ResetFireInput();
    }

    private void RequestRespawn()
    {
        _alert = null;
        BeginRespawn();
        if (_network.Respawn()) return;
        Log.Debug("Respawn request was not accepted; restoring the death prompt.");
        _pending = false;
        _player.ResumeRespawnView();
        Refresh();
    }

    private void BeginRespawn()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Waiting for respawn: generation={_deadGeneration}.");
        _pending = true;
        DismissAlert();
        _player.SuspendRespawnView();
    }

    private void DismissAlert()
    {
        if (_alert != null && GodotObject.IsInstanceValid(_alert)) _alert.Dismiss();
        _alert = null;
    }

    public void Dispose()
    {
        _active = false;
        _player.ParticipantChanged -= Bind;
        _network.ItemBindingChanged -= Refresh;
        _network.SessionReady -= Activate;
        Bind(null);
        DismissAlert();
        _player.ResumeRespawnView();
    }
}
