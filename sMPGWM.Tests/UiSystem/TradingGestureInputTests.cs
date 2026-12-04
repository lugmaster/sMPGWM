using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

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
        }
        finally
        {
            viewport.GuiCancelDrag();
            viewport.NotifyMouseExited();
            viewport.Free();
            if (preparedAsteroids) AsteroidPreparation.Shutdown();
        }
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
