using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.UiSystem.HudSystem.Hotbar;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class HotbarIconTests
{
    [Test]
    public void CooldownDisablesActivationButAllowsEditingAndReenablesAfterExpiry()
    {
        using var context = new ShipItemTestContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var transfers = new InventoryEquipmentTransferService(context.InventoryController, context.EquipmentController);
        var ship = context.PlayerSession.ControlledShip!;
        Support.ItemFixture.Place(context.ItemStore, context.EquipmentController.ItemContainer,
            context.EquipmentController.FindSlot("tool_fixture"), "basic_tool_fixture");
        context.EquipmentController.SetConsumable("repair_drone", true, context.EquipmentController.Revision);
        ship.ShipRuntime.InitializeResources();
        ship.ShipRuntime.SetHealthCurrent(10);
        using var controller = new ItemHotbarController(context.InventoryController, context.EquipmentController, transfers)
        { AbilityAvailable = (entry, source) => !ship.ShipRuntime.IsAbilityOnCooldown(entry.AbilityId, source, ship.ShipRuntime.AuthoritativeTick) };
        ship.ShipRuntime.Changed += controller.RefreshAbilityAvailability;
        context.ItemStore.CreateItems(context.InventoryController.ItemContainer, "repair_drone", 2);
        var item = context.InventoryController.InventorySnapshot.Slots[0]!;
        var session = transfers.OpenEditSession();
        controller.SetEditSession(session);
        Assert.That(controller.Assign(new(session, controller.Revision, 0, ItemCellAddress.Inventory(0), item.Id,
            context.InventoryController.Revision, context.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
        ship.AbilitySelection.Replace(controller.CaptureAbilitySelection());
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(context.InventoryController, context.EquipmentController, transfers);
            canvas.BindHotbar(controller, Array.Empty<IconDefinition>());
            canvas.SetGameplayInputEnabled(true);
            var icon = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0];
            Assert.That(icon.Disabled, Is.False);
            Assert.That(ship.RequestAbility(abilities, "raiseHealth", AbilitySource.Consumable(item.DefinitionId, (long)item.Id.Value), ship, 100),
                Is.EqualTo(AbilityActivationResult.Accepted));
            Assert.That(icon.Disabled, Is.True);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            canvas.SetInventoryEditSession(session);
            Assert.That(icon.Disabled, Is.False);
            Assert.That(icon.DragRequested, Is.Not.Null);
            canvas.SetInventoryEditSession(0);
            canvas.CloseMenu(UiWindowId.InventoryMenu);
            canvas.SetGameplayInputEnabled(true);
            Assert.That(icon.Disabled, Is.True);
            ship.ShipRuntime.AdvanceResources(280);
            Assert.That(icon.Disabled, Is.False);
            Assert.That(controller.Entries[0], Is.EqualTo(new ConsumableHotbarBinding("repair_drone")));
        }
        finally
        {
            ship.ShipRuntime.Changed -= controller.RefreshAbilityAvailability;
            canvas.Free();
        }
    }

    [Test]
    public void CanvasUnbindClearsHotbarDisplayAndEditorWithoutErasingAssignments()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var controller = new ItemHotbarController(inventory, equipment, transfers);
        controller.BindAction(0, "0");
        var actions = new[] { IconsOne.Weather.SunnyWarmHotSummerSeason };
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment, transfers);
            canvas.BindHotbar(controller, actions);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var session = transfers.OpenEditSession();
            canvas.SetInventoryEditSession(session);
            canvas.SetGameplayInputEnabled(true);
            var view = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl;
            var previous = view.Icons[0];
            var assignment = controller.Entries[0];
            var revision = controller.Revision;
            var requests = 0;
            canvas.OnRequestHotbarAction += _ => requests++;
            Assert.That(previous.DragRequested, Is.Not.Null);
            Assert.That(previous.Icon, Is.SameAs(actions[0].IconTexture));

            canvas.UnbindHotbar();
            canvas.UnbindHotbar();
            Assert.That(view.Icons, Is.Empty);
            Assert.That(previous.Binding, Is.Null);
            Assert.That(previous.DragRequested, Is.Null);
            Assert.That(previous.DropValidated, Is.Null);
            Assert.That(previous.DropRequested, Is.Null);
            Assert.That(previous.Disabled, Is.True);
            Assert.That(previous.Icon, Is.Null);
            previous.EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(requests, Is.Zero);
            Assert.That(controller.Entries[0], Is.SameAs(assignment));
            Assert.That(controller.Revision, Is.EqualTo(revision));
            Assert.That(controller.IsBound, Is.True);
            Assert.That(controller.Move(session, revision, 0, 1), Is.EqualTo(HotbarResult.InvalidSession));

            controller.BindAction(1, "0");
            Assert.That(view.Icons, Is.Empty);
            controller.Unbind();
            canvas.BindHotbar(controller, actions);
            Assert.That(view.Icons, Is.Empty);
            controller.Rebind(inventory, equipment);
            canvas.BindHotbar(controller, actions);
            Assert.That(view.Icons[0].Icon, Is.SameAs(actions[0].IconTexture));
            Assert.That(view.Icons[1].Icon, Is.SameAs(actions[0].IconTexture));
        }
        finally { canvas.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ActionTexturesSurviveRefreshMoveAndRebind(bool namedActions)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var controller = new ItemHotbarController(inventory, equipment, transfers);
        var firstKey = namedActions ? "ability:shieldCapacityBoost" : "0";
        var secondKey = namedActions ? "ability:revive" : "1";
        controller.BindAction(0, firstKey);
        controller.BindAction(1, secondKey);
        var session = transfers.OpenEditSession();
        controller.SetEditSession(session);
        var first = IconsOne.Weather.SunnyWarmHotSummerSeason;
        var second = IconsOne.Misc.MedkitMedicineHealthPickup;
        var named = new Dictionary<string, IconDefinition> { [firstKey] = first, [secondKey] = second };
        var view = GD.Load<PackedScene>("res://scenes/ui/player_hud/hotbar_control.tscn").Instantiate<HotbarControl>();
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(view);
        try
        {
            if (namedActions) view.Bind(controller, named);
            else view.Bind(controller, new[] { first, second });
            Assert.That(view.Icons[0].Icon, Is.SameAs(first.IconTexture));
            Assert.That(view.Icons[1].Icon, Is.SameAs(second.IconTexture));
            view.Refresh();
            Assert.That(view.Icons[0].Icon, Is.SameAs(first.IconTexture));
            Assert.That(controller.Move(session, controller.Revision, 0, 7), Is.EqualTo(HotbarResult.Success));
            Assert.That(view.Icons[0].Icon, Is.Null);
            Assert.That(view.Icons[7].Icon, Is.SameAs(first.IconTexture));
            Assert.That(view.Icons[1].Icon, Is.SameAs(second.IconTexture));
            if (namedActions) view.Bind(controller, named);
            else view.Bind(controller, new[] { first, second });
            Assert.That(view.Icons[7].Icon, Is.SameAs(first.IconTexture));
            Assert.That(view.Icons[1].Icon, Is.SameAs(second.IconTexture));
            Assert.That(controller.Clear(session, controller.Revision, 7), Is.EqualTo(HotbarResult.Success));
            Assert.That(view.Icons[7].Icon, Is.Null);
            Assert.That(view.Icons.Count, Is.EqualTo(20));
            Assert.That(view.Icons[19].Visible, Is.False);
            view.SetEditing(true);
            Assert.That(view.Icons[19].Visible, Is.True);
            Assert.That(controller.Move(session, controller.Revision, 1, 19), Is.EqualTo(HotbarResult.Success));
            view.SetEditing(false);
            Assert.That(view.Icons[19].Visible, Is.True);
            Assert.That(view.Icons[19].Icon, Is.SameAs(second.IconTexture));
            Assert.That(controller.Clear(session, controller.Revision, 19), Is.EqualTo(HotbarResult.Success));
            Assert.That(view.Icons[19].Visible, Is.False);
        }
        finally { view.Free(); }
    }
}
