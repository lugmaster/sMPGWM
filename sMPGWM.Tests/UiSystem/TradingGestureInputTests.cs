using System.Reflection;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

internal static class TradingGestureInputTests
{
    internal static async Task Verify(SceneTree tree)
    {
        var preparedAsteroids = AsteroidPreparation.Current == null;
        if (preparedAsteroids) await AsteroidPreparation.PrepareAsync(() => Task.CompletedTask, (_, _) => { });
        var viewport = new SubViewport
        {
            Size = new Vector2I(1920, 1080),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        tree.Root.GetNode("Tests").AddChild(viewport);
        var host = new CenterContainer();
        viewport.AddChild(host);
        host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        try
        {
            using var fixture = new StationBoardingMenuTests.TradingMenuFixture(host);
            for (var frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            viewport.NotifyMouseEntered();
            var source = fixture.Offer;
            var target = StationBoardingMenuTests.Empty(fixture.Cargo);
            var purchased = ((ItemCellBinding)source.Binding!).Entity!.Count;
            fixture.Vendor.GetNode<ScrollContainer>("%ItemGrid").EnsureControlVisible(source);
            fixture.Cargo.GetNode<ScrollContainer>("%ItemGrid").EnsureControlVisible(target);
            for (var frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var origin = source.GetGlobalRect().GetCenter();
            var destination = target.GetGlobalRect().GetCenter();
            Assert.That(origin.X, Is.LessThan(destination.X));
            Motion(viewport, origin, Vector2.Zero, false);
            Button(viewport, origin, true);
            Motion(viewport, origin + new Vector2(24, 0), new Vector2(24, 0), true);
            Assert.That(viewport.GuiIsDragging(), Is.True,
                "A real pressed mouse motion must start Godot native dragging even when the cell handles the press.");
            Motion(viewport, destination, destination - origin - new Vector2(24, 0), true);
            Button(viewport, destination, false);
            Assert.That(viewport.GuiIsDragging(), Is.False);
            Assert.That(fixture.Network.TradePending, Is.True,
                "Releasing the native drag over ship cargo must submit the purchase.");
            Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo));
            fixture.Step();
            Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + purchased));
            Assert.That(fixture.Network.TradePending, Is.False);

            var sold = ((ItemCellBinding)fixture.CargoCell.Binding!).Entity!.Count;
            fixture.Cargo.GetNode<ScrollContainer>("%ItemGrid").EnsureControlVisible(fixture.CargoCell);
            fixture.Vendor.GetNode<ScrollContainer>("%ItemGrid").EnsureControlVisible(StationBoardingMenuTests.Empty(fixture.Vendor));
            for (var frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var saleSource = fixture.CargoCell.GetGlobalRect().GetCenter();
            var saleTarget = StationBoardingMenuTests.Empty(fixture.Vendor).GetGlobalRect().GetCenter();
            Motion(viewport, saleSource, saleSource - destination, false);
            Button(viewport, saleSource, true);
            Motion(viewport, saleSource + new Vector2(-24, 0), new Vector2(-24, 0), true);
            Assert.That(viewport.GuiIsDragging(), Is.True);
            Motion(viewport, saleTarget, saleTarget - saleSource + new Vector2(24, 0), true);
            Button(viewport, saleTarget, false);
            Assert.That(fixture.Network.TradePending, Is.True,
                "Releasing the native cargo drag over the vendor must submit the sale.");
            fixture.Step();
            Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + purchased - sold));
            Assert.That(fixture.Context.Failures, Is.Empty);
            await VerifySearchDuringPreparation(fixture, tree, viewport);
        }
        finally
        {
            viewport.GuiCancelDrag();
            viewport.NotifyMouseExited();
            viewport.Free();
            if (preparedAsteroids) AsteroidPreparation.Shutdown();
        }
    }

    private static async Task VerifySearchDuringPreparation(StationBoardingMenuTests.TradingMenuFixture fixture,
        SceneTree tree, SubViewport viewport)
    {
        var inventory = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
        await fixture.Menu.PrepareAsync(inventory, () => Task.CompletedTask);
        fixture.Menu.Bind(inventory, "Prepared trader", fixture.Network, fixture.Trader.StationId);
        var search = fixture.Vendor.GetNode<LineEdit>("FilterToolbar/LineEdit");
        search.GrabFocus();
        Assert.That(search.HasFocus(), Is.True);
        var focusLosses = 0;
        search.FocusExited += () => focusLosses++;
        foreach (var character in "zzzz")
        {
            using var key = new InputEventKey { Pressed = true, Unicode = character };
            viewport.PushInput(key, true);
        }
        Assert.That(search.Text, Is.EqualTo("zzzz"), "Successive keyboard events must stay routed to the trader search.");
        SetSearch("");

        var baseline = fixture.Network.CurrentTrader!;
        var definitions = new int[baseline.Definitions.Count];
        for (var index = 0; index < definitions.Length; index++) definitions[index] = baseline.Definitions[index];
        var slots = new ItemEntity?[256];
        for (var index = 0; index < slots.Length; index++)
            slots[index] = new ItemEntity(ItemEntityId.FromNetwork(9_000_000 + index), fixture.Resource, 1);
        var expanded = new TraderView(baseline.Station, baseline.Token, baseline.Balance, baseline.RestockTarget,
            definitions, new InventorySnapshot(baseline.Revision + 1, slots));
        var changedDuringPreparation = false;
        fixture.Vendor.CellCreated += ChangeFilterDuringPreparation;
        typeof(NetworkManager).GetProperty(nameof(NetworkManager.CurrentTrader))!.SetValue(fixture.Network, expanded);
        typeof(StationTradingMenu).GetMethod("RefreshTrading", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Menu.Trading, null);
        Assert.That(search.HasFocus(), Is.True, "Growing the grid must leave the toolbar interactive.");
        await WaitForPreparation();
        Assert.That(changedDuringPreparation, Is.True);
        Assert.That(search.HasFocus(), Is.True);
        Assert.That(search.Text, Is.EqualTo("No matching resources"));
        Assert.That(search.CaretColumn, Is.EqualTo(search.Text.Length));
        foreach (var cell in fixture.Vendor.Cells)
            Assert.That(cell.Visible && cell.Binding is ItemCellBinding { Entity: not null }, Is.False,
                "A filter changed during preparation must replace the older projection when preparation completes.");
        Assert.That(focusLosses, Is.Zero);

        var nextSearch = new LineEdit();
        viewport.AddChild(nextSearch);
        var closedDuringPreparation = false;
        fixture.Vendor.CellCreated += CloseDuringPreparation;
        try
        {
            SetSearch("");
            for (var frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Assert.That(closedDuringPreparation, Is.True);
            Assert.That(nextSearch.HasFocus(), Is.True, "Cancelled preparation must not reclaim focus after boarding closes.");
        }
        finally
        {
            fixture.Vendor.CellCreated -= CloseDuringPreparation;
            nextSearch.Free();
        }

        void ChangeFilterDuringPreparation(ClickableIcon cell)
        {
            fixture.Vendor.CellCreated -= ChangeFilterDuringPreparation;
            changedDuringPreparation = true;
            Assert.That(IsPreparing(), Is.True);
            SetSearch("No matching resources");
        }

        void CloseDuringPreparation(ClickableIcon cell)
        {
            fixture.Vendor.CellCreated -= CloseDuringPreparation;
            closedDuringPreparation = true;
            Assert.That(IsPreparing(), Is.True);
            fixture.Menu.Unbind();
            nextSearch.GrabFocus();
        }

        void SetSearch(string text)
        {
            search.Text = text;
            search.CaretColumn = text.Length;
            search.EmitSignal(LineEdit.SignalName.TextChanged, text);
        }

        async Task WaitForPreparation()
        {
            for (var frame = 0; frame < 120; frame++)
            {
                if (!IsPreparing()) return;
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
            Assert.Fail("Trader inventory preparation did not finish within 120 frames.");
        }

        bool IsPreparing() => (bool)typeof(StationTradingMenu)
            .GetField("_preparingVendor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Menu.Trading)!;
    }

    private static void Motion(SubViewport viewport, Vector2 position, Vector2 relative, bool pressed)
    {
        using var motion = new InputEventMouseMotion
        {
            Position = position,
            GlobalPosition = position,
            Relative = relative,
            ButtonMask = pressed ? MouseButtonMask.Left : (MouseButtonMask)0
        };
        viewport.PushInput(motion, true);
    }

    private static void Button(SubViewport viewport, Vector2 position, bool pressed)
    {
        using var click = new InputEventMouseButton
        {
            Position = position,
            GlobalPosition = position,
            ButtonIndex = MouseButton.Left,
            Pressed = pressed,
            ButtonMask = pressed ? MouseButtonMask.Left : (MouseButtonMask)0
        };
        viewport.PushInput(click, true);
    }
}
