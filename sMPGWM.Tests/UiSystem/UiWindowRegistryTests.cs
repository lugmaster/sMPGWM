using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
public class UiWindowRegistryTests
{
    [Test]
    public void RefocusingAndClosingWindowsRestoresControlOnlyAfterLastBlockingWindow()
    {
        var registry = new UiWindowRegistry();
        var policy = new PlayerInputPolicy();
        var changes = new List<bool>();
        registry.BlockingChanged += changes.Add;
        registry.BlockingChanged += policy.SetHasBlockingWindow;
        policy.SetSessionActive(true);
        registry.Open(UiWindowId.InventoryMenu);
        Assert.That(registry.Close(UiWindowId.MapMenu), Is.False);
        registry.Focus(UiWindowId.MapMenu);
        Assert.That(registry.Topmost, Is.EqualTo(UiWindowId.InventoryMenu));

        registry.Open(UiWindowId.MapMenu);
        Assert.That(registry.Open(UiWindowId.InventoryMenu), Is.False);
        Assert.That(registry.FocusOrder, Is.EqualTo(new[] { UiWindowId.MapMenu, UiWindowId.InventoryMenu }));
        registry.Focus(UiWindowId.MapMenu);
        registry.Close(registry.Topmost!.Value);
        Assert.That(registry.Topmost, Is.EqualTo(UiWindowId.InventoryMenu));
        Assert.That(policy.CanControlPlayer, Is.False);
        Assert.That(changes, Is.EqualTo(new[] { true }));

        registry.CloseAll();
        registry.CloseAll();
        Assert.That(registry.FocusOrder, Is.Empty);
        Assert.That(registry.Topmost, Is.Null);
        Assert.That(policy.CanControlPlayer, Is.True);
        Assert.That(changes, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void NonBlockingWindow_DoesNotKeepPlayerBlocked()
    {
        var registry = new UiWindowRegistry();
        registry.Open(UiWindowId.MapMenu, blocksPlayerControls: false);
        registry.Open(UiWindowId.InventoryMenu);
        registry.Close(UiWindowId.InventoryMenu);

        Assert.That(registry.IsOpen(UiWindowId.MapMenu), Is.True);
        Assert.That(registry.HasBlockingWindow, Is.False);
    }
}
