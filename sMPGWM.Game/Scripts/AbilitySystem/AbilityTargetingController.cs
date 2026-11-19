using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using PlayerController = sMPGWM.Scripts.PlayerControllerSystem.PlayerController;

namespace sMPGWM.Scripts.AbilitySystem;

public partial class AbilityTargetingController : Node
{
    private readonly NetworkManager _network;
    private readonly PlayerController _player;
    private readonly UiCanvas _canvas;
    private EquipmentController? _equipment;
    private string? _ability;
    private AbilitySource _source;
    private string _caster = "";
    private long _generation;
    private bool _waitForRelease;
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
        _player.InputPolicy.CanControlPlayerChanged += AvailabilityChanged;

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
        if (!_player.Input.IsGameplayInputAvailable || _player.Participant?.ControlledShip is not { } ship) return;
        var equipment = ship.Equipment;
        if (!_network.ItemBaselineReady || !ship.Runtime.AbilityAdmissionAvailable) return;
        var slot = equipment.FindSlot(binding.SlotKey);
        if (slot < 0 || equipment.Snapshot.Slots[slot] is not { } item ||
            !ship.ProvidesEquipmentAbility(binding.SlotKey, checked((long)item.Id.Value), binding.AbilityId) ||
            !_network.Abilities.Definitions.Abilities.IsSupported(binding.AbilityId, out _)) return;
        Begin(binding.AbilityId, AbilitySource.Equipment(binding.SlotKey, checked((long)item.Id.Value)));
    }

    public void Begin(ConsumableHotbarBinding binding)
    {
        Cancel();
        if (!_player.Input.IsGameplayInputAvailable || !_network.ItemBaselineReady ||
            _player.Participant?.ControlledShip is not { } ship) return;
        foreach (var item in ship.Inventory.Snapshot.Slots)
        {
            if (item?.DefinitionId != binding.DefinitionId || item.Definition.AbilityIds.Count != 1) continue;
            Begin(item.Definition.AbilityIds[0], AbilitySource.Consumable(binding.DefinitionId, checked((long)item.Id.Value)));
            return;
        }
    }

    private void Begin(string abilityId, AbilitySource source)
    {
        var ship = _player.Participant!.ControlledShip!;
        if (!_network.Abilities.Definitions.Abilities.IsSupported(abilityId, out _) ||
            ship.Runtime.IsAbilityOnCooldown(abilityId, ship.Runtime.AuthoritativeTick)) return;
        var definition = _network.Abilities.Definitions.Abilities.GetById(abilityId);
        if (!ship.Abilities.IsAvailable(definition, source)) return;
        if (_network.Abilities.Definitions.Targeting.GetById(definition.TargetingId).Relation == TargetRelation.Self)
        {
            _network.ActivateAbility(abilityId, ship.EntityId, source);
            return;
        }
        _ability = abilityId;
        _source = source;
        _caster = ship.EntityId;
        _generation = _player.Participant.ControlGeneration;
        _waitForRelease = Input.IsMouseButtonPressed(MouseButton.Left);
        PublishInputState();
        var texture = Cursors.GreenTargetCursor;
        Input.SetCustomMouseCursor(texture, Input.CursorShape.Arrow, texture.GetSize() / 2);
        _canvas.ShowGameplayFeedback("Select your ship or an allied ship. Right-click or Escape to cancel.");
    }

    public void Cancel()
    {
        if (_ability == null) return;
        _ability = null;
        _waitForRelease = Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right);
        PublishInputState();
        Input.SetCustomMouseCursor(null);
        _canvas.ShowGameplayFeedback("");
    }

    private void PublishInputState() => _player.InputPolicy.SetAbilityTargeting(IsTargeting, _waitForRelease);

    private bool ContextValid() => _player.Input.IsGameplayInputAvailable &&
        _player.InputPolicy.IsContextAvailable(InputContext.AbilityTargeting) &&
        _player.Participant?.ControlledShip?.EntityId == _caster && _player.Participant.ControlGeneration == _generation &&
        _ability != null && _network.ItemBaselineReady && _player.Participant.ControlledShip.Runtime.AbilityAdmissionAvailable &&
        _player.Participant.ControlledShip.Abilities.IsAvailable(_network.Abilities.Definitions.Abilities.GetById(_ability), _source);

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
        var caster = _player.Participant!.ControlledShip!;
        var ability = _network.Abilities.Definitions.Abilities.GetById(_ability!);
        var targeting = _network.Abilities.Definitions.Targeting.GetById(ability.TargetingId);
        var target = ShipTargetPicker.Pick(_network.World, caster.GetCanvasTransform().AffineInverse() * mouse.Position,
            targeting.LifeState == TargetLifeState.RevivableWreck);
        if (target == null) { _canvas.ShowGameplayFeedback("Select an eligible allied ship."); return; }
        var context = new AbilityActivationContext(caster.Runtime, target.Runtime,
            caster.GlobalPosition.DistanceSquaredTo(target.GlobalPosition));
        if (AbilityEligibility.Rejection(ability, targeting, context) is { } rejection)
        { _canvas.ShowGameplayFeedback(AbilityActivationResultText.Format(rejection)); return; }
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
        _player.InputPolicy.CanControlPlayerChanged -= AvailabilityChanged;
        BindEquipment(null);
        _player.InputPolicy.SetAbilityTargeting(false, false);
    }
}
