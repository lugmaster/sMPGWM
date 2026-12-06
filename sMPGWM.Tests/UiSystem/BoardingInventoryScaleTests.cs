using System.Reflection;
using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class BoardingInventoryScaleTests
{
    [Test]
    public void BothPanesRetainBindingsOnEquivalentRefreshAndReachAllFourThousandStacks()
    {
        using var fixture = new StationBoardingMenuTests.TradingMenuFixture();
        var original = fixture.Network.CurrentTrader!;
        var cargo = new SnapshotView(CreateSnapshot(fixture.Resource, 1_000_000));
        fixture.Menu.Bind(cargo, "Scale fixture", fixture.Network, original.Station);
        var baseline = fixture.Network.CurrentTrader!;
        var vendor = CreateSnapshot(fixture.Resource, 2_000_000);
        SetTrader(fixture, baseline, vendor);
        var cargoGrid = fixture.Cargo.GetNode<ItemGrid>("%ItemGrid");
        var vendorGrid = fixture.Vendor.GetNode<ItemGrid>("%ItemGrid");
        Assert.That(cargo.InventorySnapshot.Occupied.Count, Is.EqualTo(4000));
        Assert.That(vendor.Occupied.Count, Is.EqualTo(4000));
        var cargoBindings = CaptureBindings(cargoGrid);
        var vendorBindings = CaptureBindings(vendorGrid);

        // A decoded baseline has distinct objects with the same values.
        cargo.Install(CreateSnapshot(fixture.Resource, 1_000_000));
        SetTrader(fixture, baseline, CreateSnapshot(fixture.Resource, 2_000_000));
        AssertBindingsUnchanged(cargoGrid, cargoBindings);
        AssertBindingsUnchanged(vendorGrid, vendorBindings);
        AssertAllSlotsReachable(cargoGrid);
        AssertAllSlotsReachable(vendorGrid);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    private static InventorySnapshot CreateSnapshot(ItemDefinition definition, ulong firstId)
    {
        var items = new ItemEntity?[4032];
        for (var index = 0; index < 4000; index++)
            items[index] = new ItemEntity(ItemEntityId.FromNetwork(checked((long)(firstId + (ulong)index))), definition, 1);
        return new InventorySnapshot(10, items);
    }

    private static void SetTrader(StationBoardingMenuTests.TradingMenuFixture fixture, TraderView baseline, InventorySnapshot inventory)
    {
        var view = new TraderView(baseline.Station, baseline.Token, baseline.Balance, baseline.RestockTarget,
            new[] { fixture.ResourceIndex }, inventory);
        typeof(NetworkManager).GetProperty(nameof(NetworkManager.CurrentTrader))!.SetValue(fixture.Network, view);
        typeof(StationTradingMenu).GetMethod("RefreshTrading", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Menu.Trading, null);
    }

    private static object?[] CaptureBindings(ItemGrid grid)
    {
        Assert.That(grid.Cells.Count, Is.InRange(1, 256));
        var bindings = new object?[grid.Cells.Count];
        for (var index = 0; index < bindings.Length; index++) bindings[index] = grid.Cells[index].Binding;
        return bindings;
    }

    private static void AssertBindingsUnchanged(ItemGrid grid, object?[] bindings)
    {
        Assert.That(grid.Cells.Count, Is.EqualTo(bindings.Length));
        for (var index = 0; index < bindings.Length; index++)
            Assert.That(grid.Cells[index].Binding, Is.SameAs(bindings[index]), $"Unchanged cell {index} was rebound.");
    }

    private static void AssertAllSlotsReachable(ItemGrid grid)
    {
        var pool = new ClickableIcon[grid.Cells.Count];
        for (var index = 0; index < pool.Length; index++) pool[index] = grid.Cells[index];
        var reached = new bool[4032];
        for (var slot = 0; slot < reached.Length; slot += 8)
        {
            grid.ScrollToIndex(slot);
            foreach (var cell in grid.Cells)
                if (cell.Visible && cell.Binding is ItemCellBinding { VisualSlot: { } visualSlot }) reached[visualSlot] = true;
            Assert.That(grid.Cells.Count, Is.EqualTo(pool.Length));
            for (var index = 0; index < pool.Length; index++) Assert.That(grid.Cells[index], Is.SameAs(pool[index]));
        }
        for (var slot = 0; slot < reached.Length; slot++) Assert.That(reached[slot], Is.True, $"Slot {slot} was unreachable.");
    }

    private sealed class SnapshotView(InventorySnapshot snapshot) : IInventoryView
    {
        public InventorySnapshot InventorySnapshot { get; private set; } = snapshot;
        public event Action<InventorySnapshot>? Changed;

        internal void Install(InventorySnapshot value)
        {
            InventorySnapshot = value;
            Changed?.Invoke(value);
        }
    }
}
