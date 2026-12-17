using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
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
    private string? _ability;
    private AbilitySource _source;
    private ConsumableItemDefinition? _consumable;
    private string _caster = "";
    private long _generation;
    private bool _waitForRelease;
    private TeleportPreview? _preview;
    public bool IsTargeting => _ability != null;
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

    }

    public void BindEquipment(EquipmentController? equipment)
    {
        Cancel();
        if (_equipment != null) _equipment.Changed -= EquipmentChanged;
        _equipment = equipment;
        if (_equipment != null) _equipment.Changed += EquipmentChanged;
    }

    public void Begin(EquipmentAbilityHotbarBinding binding)
    {
        Cancel();
        if (!_player.InputController.IsGameplayInputAvailable || _player.PlayerSession?.ControlledShip is not { } ship) return;
        var equipment = ship.EquipmentController;
        if (!_network.ItemBaselineReady || !ship.ShipRuntime.AbilityAdmissionAvailable) return;
        var slot = equipment.FindSlot(binding.SlotKey);
        if (slot < 0 || equipment.EquipmentSnapshot.Slots[slot] is not { } item ||
            !item.TryGetAbility(binding.AbilityId, out var provider, out _) ||
            !_network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.IsSupported(binding.AbilityId, out _)) return;
        Begin(binding.AbilityId, AbilitySource.Equipment(binding.SlotKey, checked((long)provider.Id.Value)));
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
        if (!_network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.IsSupported(abilityId, out _) ||
            ship.ShipRuntime.IsAbilityOnCooldown(abilityId, source, _network.AbilityPresentationTick(ship.ShipRuntime.AuthoritativeTick))) return;
        var definition = _network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.GetById(abilityId);
        if (!ship.ShipRuntime.AbilityAdmissionAvailable ||
            !source.TryResolve(abilityId, ship.EquipmentController, ship.InventoryController, out var item, out _)) return;
        var consumable = item.ItemDefinition as ConsumableItemDefinition;
        var data = _network.AbilityRuntime.GameplayCatalogues;
        var jump = data.Effects.GetById(definition.EffectId) as TeleportEffect;
        var targeting = data.Targeting.GetById(definition.TargetingId);
        if (jump == null && (consumable?.TargetsSelfOnly ?? targeting.Relation == TargetRelation.Self))
        {
            _network.ActivateAbility(abilityId, ship.EntityId, source);
            return;
        }
        _ability = abilityId;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Targeting started: ability={abilityId}, caster={ship.EntityId}.");
        _source = source;
        _consumable = consumable;
        _caster = ship.EntityId;
        _generation = _player.PlayerSession.ControlGeneration;
        _waitForRelease = Input.IsMouseButtonPressed(MouseButton.Left);
        PublishInputState();
        var texture = Cursors.GreenTargetCursor;
        Input.SetCustomMouseCursor(texture, Input.CursorShape.Arrow, texture.GetSize() / 2);
        if (data.Effects.GetById(definition.EffectId) is CreateAreaEffect area)
        {
            _preview = new TeleportPreview(ship, (float)targeting.MaxRange!.Value,
                (float)data.Targeting.GetById(area.TargetingId).Radius!.Value);
            _network.GameWorld.AddChild(_preview);
            _canvas.ShowGameplayFeedback("Click to place the area. Right-click or Escape to cancel.");
        }
        else if (jump != null)
        {
            _preview = new TeleportPreview(ship, (float)jump.Range);
            _network.GameWorld.AddChild(_preview);
            _canvas.ShowGameplayFeedback("Click an empty destination in range. Right-click or Escape to cancel.");
        }
        else if (targeting.LifeState == TargetLifeState.RevivableWreck)
            _canvas.ShowGameplayFeedback("Select a wreck. Right-click or Escape to cancel.");
        else _canvas.ShowGameplayFeedback("Select an eligible ship. Right-click or Escape to cancel.");
    }

    public void Cancel()
    {
        if (_ability == null) return;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Targeting ended: ability={_ability}, caster={_caster}.");
        if (GodotObject.IsInstanceValid(_preview)) _preview!.QueueFree();
        _preview = null;
        _ability = null;
        _consumable = null;
        _waitForRelease = Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right);
        PublishInputState();
        Input.SetCustomMouseCursor(null);
        _canvas.ShowGameplayFeedback("");
    }

    private void PublishInputState() => _player.PlayerInputPolicy.SetAbilityTargeting(IsTargeting, _waitForRelease);

    private bool ContextValid() => _player.InputController.IsGameplayInputAvailable &&
        _player.PlayerInputPolicy.IsContextAvailable(InputContext.AbilityTargeting) &&
        _player.PlayerSession?.ControlledShip?.EntityId == _caster && _player.PlayerSession.ControlGeneration == _generation &&
        _ability != null && _network.ItemBaselineReady && _player.PlayerSession.ControlledShip.ShipRuntime.AbilityAdmissionAvailable &&
        _player.PlayerSession.ControlledShip.AbilitySet.IsAvailable(_network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.GetById(_ability), _source);

    public override void _Process(double delta)
    {
        if (_waitForRelease && !Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right))
        {
            _waitForRelease = false;
            PublishInputState();
        }
        if (IsTargeting && !ContextValid()) Cancel();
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
        if (!IsTargeting || input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse) return;
        if (_waitForRelease || _canvas.IsPointerOverInteractiveUi()) return;
        GetViewport().SetInputAsHandled();
        if (!ContextValid()) { Cancel(); return; }
        var caster = _player.PlayerSession!.ControlledShip!;
        var ability = _network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.GetById(_ability!);
        var targeting = _network.AbilityRuntime.GameplayCatalogues.Targeting.GetById(ability.TargetingId);
        var point = caster.GetCanvasTransform().AffineInverse() * mouse.Position;
        if (targeting.Relation == TargetRelation.Point)
        {
            if (!point.IsFinite() || caster.GlobalPosition.DistanceSquaredTo(point) > targeting.MaxRange * targeting.MaxRange)
            {
                _canvas.ShowGameplayFeedback("Select a point in range.");
                return;
            }
            var origin = _source;
            Cancel();
            _network.ActivateAbility(ability.Id, caster.EntityId, origin, point);
            return;
        }
        if (_network.AbilityRuntime.GameplayCatalogues.Effects.GetById(ability.EffectId) is TeleportEffect jump)
        {
            var outcome = TeleportPlacement.Validate(_network.GameWorld, caster, point, jump.Range);
            if (outcome != AbilityActivationResult.Accepted)
            {
                _canvas.ShowGameplayFeedback(AbilityActivationResultText.Format(outcome));
                return;
            }
            var origin = _source;
            Cancel();
            _network.ActivateAbility(ability.Id, caster.EntityId, origin, point);
            return;
        }
        var target = ShipTargetPicker.Pick(_network.GameWorld, point, targeting.LifeState);
        if (target == null) { _canvas.ShowGameplayFeedback("Select an eligible ship."); return; }
        var context = new AbilityActivationContext(caster.ShipRuntime, target.ShipRuntime,
            caster.GlobalPosition.DistanceSquaredTo(target.GlobalPosition));
        if (AbilityEligibility.Rejection(ability, targeting, context, _consumable) is { } rejection)
        {
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Target rejected: ability={_ability}, target={target.EntityId}, reason={rejection}.");
            _canvas.ShowGameplayFeedback(AbilityActivationResultText.Format(rejection));
            return;
        }
        var abilityId = _ability!;
        var source = _source;
        Cancel();
        _network.ActivateAbility(abilityId, target.EntityId, source);
    }

    private void AvailabilityChanged(bool available) { if (!available) Cancel(); }
    private void EquipmentChanged(EquipmentSnapshot _) { if (IsTargeting && !ContextValid()) Cancel(); }
    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut) Cancel();
    }
    public override void _ExitTree()
    {
        Cancel();
        _player.PlayerInputPolicy.CanControlPlayerChanged -= AvailabilityChanged;
        BindEquipment(null);
        _player.PlayerInputPolicy.SetAbilityTargeting(false, false);
    }
}
