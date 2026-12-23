using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class AbilityMenuTests
{
    private TestSessionContext _context = null!;
    private InventoryMenu Menu => _context.UiCanvas.GetNode<Control>("%MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
    private EquipmentContainer Tabs => Menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
    private ShipController _ship = null!;
    private ItemHotbarController Hotbar => _context.GameSession.ItemHotbarController;
    private ClickableIcon[] Shortcuts => _context.UiCanvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons;

    [SetUp]
    public void OpenAbilities()
    {
        _context = new TestSessionContext();
        _context.GameWorld.EnrollPlayer(1, "test:abilities");
        _context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        _ship = _context.GameWorld.LocalParticipant!.ControlledShip!;
        _context.GameSession.PlayerController.SetSessionActive(true);
        _context.UiCanvas.OpenMenu(UiWindowId.InventoryMenu);
        Tabs.CurrentTab = Tabs.GetTabIdxFromControl(Tabs.GetNode<Control>("Abilities"));
    }

    [TearDown]
    public void CloseSession() => _context.Dispose();

    [Test]
    public void EquipmentAndMiningShortcutsFollowTheInstalledItemsWithoutMovingThem()
    {
        var equipment = _ship.EquipmentController;
        var slot = equipment.FindSlot("hightech_slot_2");
        var laser = equipment.FindSlot("tool_1");
        var repair = equipment.FindSlot("tool_2");
        Assert.That(Find("tool_1"), Is.Null);
        Assert.That(Find("engine"), Is.Null);
        Assert.That(Find("weapon_1"), Is.Null);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, laser, "mining_laser_mk1");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, repair, "repairing_laser_mk1");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "cloaking_device");
        var before = equipment.EquipmentSnapshot;
        var ability = before.Slots[equipment.FindSlot("shield_generator")]!.GetAbility(0).AbilityId;
        Assign(Find("shield_generator", ability), 0, new EquipmentAbilityHotbarBinding("shield_generator", ability));
        Assign(Find("tool_1"), 1, new ToolHotbarBinding("tool_1"));
        Assign(Find("tool_2"), 3, new ToolHotbarBinding("tool_2"));

        var cloak = Find("hightech_slot_2", "cloak");
        Assert.That(cloak, Is.Not.Null);
        using var press = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true };
        cloak!._GuiInput(press);
        using var drag = cloak._GetDragData(Vector2.Zero);
        var otherSlot = Tabs.Cells[equipment.FindSlot("hightech_slot_1")];
        Assert.That(otherSlot._CanDropData(Vector2.Zero, drag), Is.False);
        Assert.That(Shortcuts[2]._CanDropData(Vector2.Zero, drag), Is.True);
        Shortcuts[2]._DropData(Vector2.Zero, drag);
        Menu._Notification((int)Control.NotificationDragEnd);
        Assert.That(Hotbar.Entries[2], Is.EqualTo(new EquipmentAbilityHotbarBinding("hightech_slot_2", "cloak")));
        Assert.That(equipment.EquipmentSnapshot, Is.SameAs(before));

        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot, laser);
        Assert.That(Find("hightech_slot_2", "cloak"), Is.Null);
        Assert.That(Find("tool_1"), Is.Null);
        Assert.That(Find("tool_2"), Is.Not.Null);
        Assert.That(Hotbar.Resolve(1).Available, Is.False);
    }

    [TestCase("mining_kit")]
    [TestCase("repair_drone")]
    public void OnlyFixtureSelectionsAppearAndRightClickKeepsThemEquipped(string id)
    {
        var inventory = _ship.InventoryController;
        var equipment = _ship.EquipmentController;
        var network = _context.GameSession.NetworkManager;
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(Find(id), Is.Null);
        Assert.That(network.RequestConsumable(id, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        var cargo = inventory.InventorySnapshot;
        var cell = Find(id);
        Assign(cell, 1, new ConsumableHotbarBinding(id));
        Click(cell!, MouseButton.Right);
        Assert.That(equipment.EquippedConsumables, Does.Contain(id));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(cargo));
        var quantity = Hotbar.Resolve(1).Quantity;
        Assert.That(quantity, Is.GreaterThan(0));
        Assert.That(cell!.Display.Tooltip, Does.Contain($"Quantity: {quantity}\n"));
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(cell.Display.Tooltip, Does.Contain($"Quantity: {quantity + 1}\n"));
        Assert.That(cell.GetNode<Label>("QuantityLabel").Visible, Is.False);
        Assert.That(network.RequestConsumable(id, false, equipment.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(Find(id), Is.Null);
    }

    [Test]
    public void EachInstalledRuntimeLinksDirectlyWithoutOpeningTheAbilityChooser()
    {
        const string slot = "hightech_slot_2";
        var owner = _context.GameWorld.LocalParticipant!;
        var equipment = _ship.EquipmentController;
        var inventory = _ship.InventoryController;
        var address = ItemCellAddress.Equipment(slot);
        var module = ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer,
            equipment.FindSlot(slot), "psionic_amplifier");
        var index = inventory.InventorySnapshot.EmptyAddresses[0];
        void Install(string id, int position)
        {
            var item = ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, index, id);
            Assert.That(owner.Transfer(new(0, ItemCellAddress.Inventory(index), item.Id, address, module.Id,
                inventory.Revision, equipment.Revision, RuntimeSlot: position)), Is.EqualTo(TransferResult.Success));
        }

        Install("psionic_runtime_purge", 0);
        Install("psionic_runtime_infection", 2);
        Assign(Find(slot, "infection"), 1, new EquipmentAbilityHotbarBinding(slot, "infection"));
        Assign(Find(slot, "purge"), 2, new EquipmentAbilityHotbarBinding(slot, "purge"));
        Assert.That(Menu.GetNode<PopupMenu>("AbilityChooser").Visible, Is.False);
        Assert.That(owner.Transfer(new(0, address, module.Id, ItemCellAddress.Inventory(index), null,
            inventory.Revision, equipment.Revision, RuntimeSlot: 2)), Is.EqualTo(TransferResult.Success));
        Assert.That(Find(slot, "infection"), Is.Null);
        Assert.That(Find(slot, "purge"), Is.Not.Null);
    }

    private ClickableIcon? Find(string key, string? ability = null)
    {
        foreach (var cell in Tabs.AbilityCells)
            if (cell.Binding is ItemCellBinding binding &&
                (binding.ConsumableId == key || binding.SlotKey == key && binding.AbilityId == ability))
                return cell;
        return null;
    }

    private void Assign(ClickableIcon? cell, int position, HotbarBinding expected)
    {
        Assert.That(cell, Is.Not.Null, expected.ToString());
        Assert.That(cell!.IsVisibleInTree(), Is.True);
        Click(cell, MouseButton.Left);
        Click(Shortcuts[position], MouseButton.Left);
        Assert.That(Hotbar.Entries[position], Is.EqualTo(expected));
        Assert.That(Menu.IsCarrying, Is.False);
    }

    private static void Click(ClickableIcon cell, MouseButton button)
    {
        using var mouse = new InputEventMouseButton { ButtonIndex = button, Pressed = true };
        cell._GuiInput(mouse);
        mouse.Pressed = false;
        cell._GuiInput(mouse);
    }
}
