using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using PlayerController = sMPGWM.Scripts.PlayerControllerSystem.PlayerController;

namespace sMPGWM.Scripts.AbilitySystem;

public partial class AbilityTargetingController : Node
{
    private static readonly ContextLogger Log = new(nameof(AbilityTargetingController));

    private readonly NetworkManager _network;
    private readonly PlayerController _player;
    private readonly UiCanvas _canvas;
    private EquipmentController? _equipment;
    private ShipController? _hovered;
    private AbilitySource _source;
    private string _caster = "";
    private long _generation;
    private bool _waitForRelease;
    private AbilityTargetOverlay? _preview;
    private (int Ability, AbilitySource Source, ulong Expires)? _pendingOrb;
    public bool IsTargeting => _preview != null;
    public bool BlocksPointerActions => IsTargeting || _waitForRelease;

    public AbilityTargetingController(NetworkManager network, PlayerController player, UiCanvas canvas)
    {
        _network = network;
        _player = player;
        _canvas = canvas;
    }

    public override void _Ready()
    {
        _player.PlayerInputPolicy.CanControlPlayerChanged += AvailabilityChanged;
        _player.InputController.HotbarReleased += _network.ReleaseHeldAbility;
        _network.AbilityFeedback += AbilityFeedback;
    }

    public void BindEquipment(EquipmentController? equipment)
    {
        _player.InputController.ReleaseHotbarHold();
        _pendingOrb = null;
        Cancel();
        ClearHover();
        if (_equipment != null) _equipment.Changed -= EquipmentChanged;
        _equipment = equipment;
        if (_equipment != null) _equipment.Changed += EquipmentChanged;
    }

    private void AbilityFeedback(AbilityActivationResult result)
    {
        if (result is not (AbilityActivationResult.Pending or AbilityActivationResult.Accepted)) _pendingOrb = null;
    }

    public void Begin(EquipmentAbilityHotbarBinding binding)
    {
        Cancel();
        if (!_player.InputController.IsGameplayInputAvailable || _player.PlayerSession?.ControlledShip is not { } ship) return;
        var equipment = ship.EquipmentController;
        if (!_network.ItemBaselineReady || !ship.ShipRuntime.AbilityAdmissionAvailable) return;
        var slot = equipment.FindSlot(binding.SlotKey);
        if (slot < 0 || equipment.EquipmentSnapshot.Slots[slot] is not { } item ||
            !item.TryGetAbility(binding.AbilityId, out var provider, out _)) return;
        Begin(binding.AbilityId, AbilitySource.Equipment(binding.SlotKey, checked((long)provider.Id.Value)));
    }

    public void Begin(ToolHotbarBinding binding)
    {
        if (!_player.InputController.IsGameplayInputAvailable || !_network.ItemBaselineReady ||
            _player.PlayerSession?.ControlledShip is not { } ship) return;
        var equipment = ship.EquipmentController;
        var slot = equipment.FindSlot(binding.SlotKey);
        if (slot < 0 || equipment.EquipmentSnapshot.Slots[slot] is not { ItemDefinition: ToolItemDefinition tool } item) return;
        if (tool is not MiningLaserItemDefinition laser || ship.ShipRuntime.MiningActive)
        {
            _network.ToggleTool(binding.SlotKey);
            return;
        }
        var alreadyAiming = _preview?.MiningLaser != null;
        Cancel();
        if (alreadyAiming || !ship.ShipRuntime.PoweredSystemsAvailable) return;
        var source = AbilitySource.Equipment(binding.SlotKey, checked((long)item.Id.Value));
        StartTargeting(ship, source, AbilityTargetOverlay.ForMining(_network.GameWorld, ship, laser));
        _canvas.ShowGameplayFeedback("Stop your ship and click an asteroid in range. Right-click or Escape to cancel.");
    }

    public void Begin(ConsumableHotbarBinding binding)
    {
        Cancel();
        if (!_player.InputController.IsGameplayInputAvailable || !_network.ItemBaselineReady ||
            _player.PlayerSession?.ControlledShip is not { } ship) return;
        foreach (var item in ship.InventoryController.InventorySnapshot.Slots)
        {
            if (item?.DefinitionId != binding.DefinitionId || item.ItemDefinition.Abilities.Length != 1) continue;
            Begin(item.ItemDefinition.Abilities[0].AbilityId, AbilitySource.Consumable(binding.DefinitionId, checked((long)item.Id.Value)));
            return;
        }
    }

    private void Begin(string abilityId, AbilitySource source)
    {
        var ship = _player.PlayerSession!.ControlledShip!;
        var data = _network.AbilityRuntime.GameplayCatalogues;
        if (!data.AbilityDefinitions.TryGetPlan(abilityId, out var plan) ||
            ship.ShipRuntime.IsAbilityOnCooldown(abilityId, source, _network.AbilityPresentationTick(ship.ShipRuntime.AuthoritativeTick))) return;
        if (!ship.ShipRuntime.AbilityAdmissionAvailable || ship.ShipRuntime.IsBlocking ||
            !source.TryResolve(abilityId, ship.EquipmentController, ship.InventoryController, out var item, out var index)) return;
        var consumable = item.ItemDefinition as ConsumableItemDefinition;
        var detonate = plan.Effect is DeployOrbEffect &&
            CanDetonate(ship, source, data.AbilityDefinitions.GetIndexById(abilityId));
        if (detonate || plan.Effect is not TeleportEffect && (consumable?.Targets ?? plan.Definition.Targets) == TargetCategories.Self)
        {
            if (plan.Definition.Activation == ActivationKind.Hold && !_player.InputController.BeginHotbarHold()) return;
            _pendingOrb = null;
            _network.ActivateAbility(abilityId, ship.EntityId, source);
            return;
        }
        var aim = new AbilityTargetPreview(data, plan, item.ItemDefinition, item.ItemDefinition.Abilities[index].EnergyCost);
        StartTargeting(ship, source, new AbilityTargetOverlay(_network.GameWorld, ship, aim));
        _canvas.ShowGameplayFeedback(plan.Effect switch
        {
            DeployOrbEffect => "Click anywhere in range, even empty space. Activate again to detonate. Right-click or Escape to cancel.",
            CreateAreaEffect => "Click to place the area. Right-click or Escape to cancel.",
            TeleportEffect => "Click an empty destination in range. Right-click or Escape to cancel.",
            _ when plan.Targeting.LifeState == TargetLifeState.RevivableWreck => "Select a wreck. Right-click or Escape to cancel.",
            _ => "Select an eligible ship. Right-click or Escape to cancel."
        });
    }

    private void StartTargeting(ShipController ship, AbilitySource source, AbilityTargetOverlay preview)
    {
        ClearHover();
        _source = source;
        _caster = ship.EntityId;
        _generation = _player.PlayerSession!.ControlGeneration;
        _waitForRelease = Input.IsMouseButtonPressed(MouseButton.Left);
        _preview = preview;
        PublishInputState();
        AddChild(preview);
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Targeting started: ability={preview.Aim?.Plan.Definition.Id ?? source.Key}, caster={_caster}.");
    }

    private bool CanDetonate(ShipController ship, AbilitySource source, int ability)
    {
        // A second press can arrive before the first replicated orb. The host resolves both requests in order.
        return _network.GameWorld.HasOrb(ship.EntityId, source.Entity, ability) ||
            _pendingOrb is { } pending && pending.Source == source && pending.Ability == ability &&
            Time.GetTicksMsec() < pending.Expires;
    }

    public void Cancel()
    {
        if (_preview == null) return;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Targeting ended: ability={_preview.Aim?.Plan.Definition.Id ?? _source.Key}, caster={_caster}.");
        if (IsInstanceValid(_preview))
        {
            _preview.ClearPointer();
            _preview.QueueFree();
        }
        _preview = null;
        _waitForRelease = Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right);
        PublishInputState();
        Cursors.SetWorld(CursorKind.Default);
        _canvas.ShowGameplayFeedback("");
    }

    private void PublishInputState() => _player.PlayerInputPolicy.SetAbilityTargeting(IsTargeting, _waitForRelease);

    private bool ContextValid()
    {
        if (!_player.InputController.IsGameplayInputAvailable || !_network.ItemBaselineReady ||
            !_player.PlayerInputPolicy.IsContextAvailable(InputContext.AbilityTargeting) ||
            _player.PlayerSession?.ControlledShip is not { } ship || ship.EntityId != _caster ||
            _player.PlayerSession.ControlGeneration != _generation) return false;
        if (_preview?.MiningLaser is { } laser)
        {
            var slot = ship.EquipmentController.FindSlot(_source.Key);
            return ship.ShipRuntime.PoweredSystemsAvailable && !ship.ShipRuntime.MiningActive && slot >= 0 &&
                ship.EquipmentController.EquipmentSnapshot.Slots[slot] is { } item && item.Id.Value == (ulong)_source.Entity &&
                ReferenceEquals(item.ItemDefinition, laser);
        }
        return _preview?.Aim is { } aim && !ship.ShipRuntime.IsBlocking && ship.AbilitySet.IsAvailable(aim.Plan.Definition, _source);
    }

    public override void _Process(double delta)
    {
        if (_pendingOrb is { } pending && (Time.GetTicksMsec() >= pending.Expires ||
            _player.PlayerSession?.ControlledShip is not { } origin ||
            _network.GameWorld.HasOrb(origin.EntityId, pending.Source.Entity, pending.Ability)))
            _pendingOrb = null;
        if (_waitForRelease && !Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right))
        {
            _waitForRelease = false;
            PublishInputState();
        }
        if (IsTargeting && !ContextValid()) Cancel();
        if (!_player.InputController.IsGameplayInputAvailable || !_player.PlayerInputPolicy.CanControlPlayer ||
            _player.PlayerSession?.ControlledShip is not { } caster || _canvas.IsPointerOverInteractiveUi() ||
            !GetViewport().GetVisibleRect().HasPoint(GetViewport().GetMousePosition()))
        {
            ClearHover();
            return;
        }
        var point = caster.GetGlobalMousePosition();
        var aim = _preview?.Aim;
        var hovered = _preview?.MiningLaser != null || aim?.Plan.Targeting.Kind == TargetKind.Point ? null :
            ShipTargetPicker.Pick(_network.GameWorld, point, aim?.Plan.Targeting.LifeState ?? TargetLifeState.Alive);
        if (_preview == null)
        {
            SetHovered(hovered);
            Cursors.SetWorld(AbilityTargetPreview.Hover(caster, hovered));
            return;
        }
        var tick = _network.AbilityPresentationTick(caster.ShipRuntime.AuthoritativeTick);
        Cursors.SetWorld(_preview.UpdatePointer(hovered, point, tick));
    }

    private void SetHovered(ShipController? ship)
    {
        if (ReferenceEquals(_hovered, ship)) return;
        if (IsInstanceValid(_hovered)) _hovered!.ShipPresentation.SetHovered(false);
        _hovered = ship;
        ship?.ShipPresentation.SetHovered(true);
    }

    private void ClearHover()
    {
        _preview?.ClearPointer();
        SetHovered(null);
        Cursors.SetWorld(CursorKind.Default);
    }

    public override void _Input(InputEvent input)
    {
        if (!IsTargeting) return;
        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } ||
            input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
        {
            Cancel();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_preview == null || input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse) return;
        if (_waitForRelease || _canvas.IsPointerOverInteractiveUi()) return;
        GetViewport().SetInputAsHandled();
        if (!ContextValid()) { Cancel(); return; }
        var caster = _player.PlayerSession!.ControlledShip!;
        var point = caster.GetCanvasTransform().AffineInverse() * mouse.Position;
        if (_preview.MiningLaser is { } laser)
        {
            TargetAsteroid(caster, laser, point);
            return;
        }
        var aim = _preview.Aim!;
        var plan = aim.Plan;
        var ability = plan.Definition;
        var target = aim.UsesDestination ? caster : ShipTargetPicker.Pick(_network.GameWorld, point, plan.Targeting.LifeState);
        if (target == null) { _canvas.ShowGameplayFeedback("Select an eligible ship."); return; }
        var tick = _network.AbilityPresentationTick(caster.ShipRuntime.AuthoritativeTick);
        var outcome = aim.Rejection(caster, target, point, tick) ?? AbilityActivationResult.Accepted;
        if (outcome == AbilityActivationResult.Accepted && plan.Effect is TeleportEffect jump)
            outcome = TeleportPlacement.Validate(_network.GameWorld, caster, point, jump.Range);
        if (outcome != AbilityActivationResult.Accepted)
        {
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Target rejected: ability={ability.Id}, target={target.EntityId}, reason={outcome}.");
            _canvas.ShowGameplayFeedback(AbilityActivationResultText.Format(outcome));
            return;
        }
        var source = _source;
        Cancel();
        _pendingOrb = plan.Effect is DeployOrbEffect orb
            ? (_network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.GetIndexById(ability.Id),
                source, Time.GetTicksMsec() + (ulong)orb.DurationMs)
            : null;
        _network.ActivateAbility(ability.Id, target.EntityId, source, aim.UsesDestination ? point : null);
    }

    private void TargetAsteroid(ShipController caster, MiningLaserItemDefinition laser, Vector2 point)
    {
        var world = _network.GameWorld;
        if (world.PickAsteroid(point) is not { } asteroid)
        {
            _canvas.ShowGameplayFeedback("Click an asteroid to mine.");
            return;
        }
        var generation = world.GetAsteroidMiningState(asteroid.InstanceId).Snapshot.Generation;
        _player.ShipSensorController?.SelectAsteroid(asteroid);
        if (!caster.IsStationaryForMining)
        {
            _canvas.ShowGameplayFeedback("Stop your ship, then click the asteroid again.");
            return;
        }
        var origin = caster.GlobalTransform * caster.ShipRuntime.ToolFixturePoint;
        if (!world.IsMiningTargetInRange(asteroid.InstanceId, generation, origin, (float)laser.Range))
        {
            _canvas.ShowGameplayFeedback("Asteroid outside mining range. Move closer and stop before clicking again.");
            return;
        }
        var slotKey = _source.Key;
        Cancel();
        _network.ToggleTool(slotKey, asteroid.InstanceId, generation);
    }

    private void AvailabilityChanged(bool available)
    {
        if (available) return;
        Cancel();
        ClearHover();
    }
    private void EquipmentChanged(EquipmentSnapshot _) { if (IsTargeting && !ContextValid()) Cancel(); }
    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut) AvailabilityChanged(false);
    }
    public override void _ExitTree()
    {
        Cancel();
        _player.InputController.ReleaseHotbarHold();
        _player.InputController.HotbarReleased -= _network.ReleaseHeldAbility;
        _network.AbilityFeedback -= AbilityFeedback;
        _player.PlayerInputPolicy.CanControlPlayerChanged -= AvailabilityChanged;
        BindEquipment(null);
        _player.PlayerInputPolicy.SetAbilityTargeting(false, false);
    }
}
