using System.Reflection;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.StartMenuSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
[NonParallelizable]
public sealed class HostUniverseSetupTests
{
    [Test]
    public void SizeLayoutSeedAndRandomUpdateThePreviewAndInvalidSeedsBlockHosting()
    {
        using var context = new TestWorldContext();
        var setup = new HostUniverseSetup();
        context.GameWorld.AddChild(setup);
        var host = new Button();
        setup.AddChild(host);
        setup.BindHost(host);
        var size = setup.GetNode<OptionButton>("Options/Size");
        var layout = setup.GetNode<OptionButton>("Options/Layout");
        var seed = setup.GetNode<LineEdit>("SeedRow/Seed");
        Assert.That(Current(setup)!.Size, Is.EqualTo(GameConfig.UniverseSize));
        Assert.That(Current(setup)!.Layout, Is.EqualTo(UniversePreset.LoadDefault().Layout));

        size.Select(1);
        size.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        layout.Select(3);
        layout.EmitSignal(OptionButton.SignalName.ItemSelected, 3L);
        seed.Text = "-123456";
        seed.EmitSignal(LineEdit.SignalName.TextChanged, seed.Text);
        var selected = Current(setup)!;
        var expected = UniverseGenerator.Generate(UniverseSizeCatalog.LoadSelection(-123456, "medium", "ring"));
        Assert.That(selected.Identity, Is.EqualTo(expected.Identity));
        Assert.That(selected.Bounds, Is.EqualTo(expected.Bounds));
        Assert.That(selected.Bodies, Is.EqualTo(expected.Bodies));
        Assert.That(host.Disabled, Is.False);

        seed.Text = "9007199254740992";
        seed.EmitSignal(LineEdit.SignalName.TextChanged, seed.Text);
        Assert.That(Current(setup), Is.Null);
        Assert.That(host.Disabled, Is.True);
        layout.Select(2);
        layout.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
        Assert.That(host.Disabled, Is.True);

        setup.GetNode<Button>("SeedRow/Random").EmitSignal(Button.SignalName.Pressed);
        Assert.That(Current(setup), Is.Not.Null);
        Assert.That(Current(setup)!.Seed.ToString(), Is.EqualTo(seed.Text));
        Assert.That(Current(setup)!.Size, Is.EqualTo("medium"));
        Assert.That(Current(setup)!.Layout, Is.EqualTo("spiral"));
        Assert.That(host.Disabled, Is.False);
    }

    private static UniverseManifest? Current(HostUniverseSetup setup) =>
        (UniverseManifest?)typeof(HostUniverseSetup).GetField("_universe", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(setup);
}
