using Godot;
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
    public void CanvasUnbindClearsHotbarDisplayAndEditorWithoutErasingAssignments()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.Items);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var controller = new ItemHotbarController(inventory, equipment, transfers);
        controller.BindAction(0, "0");
        var actions = new[] { Icons.Weather.SunnyWarmHotSummerSeason };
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
            var view = canvas.GetNode<PlayerHud>("%PlayerHud").Hotbar;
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
        using var equipment = new EquipmentController(inventory.Items);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var controller = new ItemHotbarController(inventory, equipment, transfers);
        var firstKey = namedActions ? "ability:shieldCapacityBoost" : "0";
        var secondKey = namedActions ? "ability:revive" : "1";
        controller.BindAction(0, firstKey);
        controller.BindAction(1, secondKey);
        var session = transfers.OpenEditSession();
        controller.SetEditSession(session);
        var first = Icons.Weather.SunnyWarmHotSummerSeason;
        var second = Icons.Misc.MedkitMedicineHealthPickup;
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
        }
        finally { view.Free(); }
    }
}
