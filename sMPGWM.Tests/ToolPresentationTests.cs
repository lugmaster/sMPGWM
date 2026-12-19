using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ToolPresentationTests
{
    [Test]
    public void BeamAndShieldArcExpireOnTheSameFractionalTimeline()
    {
        var tools = new ToolPresentationController();
        var shots = new ShotPresentationController();
        var parent = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        parent.AddChild(tools);
        parent.AddChild(shots);
        try
        {
            var session = Guid.NewGuid();
            tools.Initialize(VfxAssetProvider.Current);
            shots.Initialize(VfxAssetProvider.Current);
            tools.Clear(0, session);
            shots.Clear(0, session);
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("smg_standard").Index;
            tools.Enqueue(new AcceptedToolPulse(session, 10, 1, 1, 1, ToolKind.Mining, 0, 9, Vector2.Zero, Vector2.Right), false);
            shots.Enqueue(new AcceptedShot(session, 10, 2, 1, 1, 1, profile, 0, Vector2.Zero, Vector2.Right, Vector2.Left, true, true));

            void Advance(double remote)
            {
                tools.Advance(30, remote);
                shots.Advance(30, remote);
                Assert.That(tools.ActiveCount, Is.EqualTo(shots.ShieldMetrics.Active));
            }

            Advance(14.5);
            var beam = tools.GetNode<Polygon2D>("ToolEffect0_0/Beam");
            Assert.That(beam.GetInstanceShaderParameter("phase").AsSingle(), Is.EqualTo(.5f).Within(.00001));
            Advance(18.99);
            Assert.That(tools.ActiveCount, Is.EqualTo(1));
            Advance(19);
            Assert.That(tools.ActiveCount, Is.Zero);
        }
        finally { tools.Free(); shots.Free(); }
    }

    [Test]
    public void ExtraProfileUsesItsOwnColorsAndStartsSoundWhenThePulseBecomesVisible()
    {
        var data = GameplayDefinitions.Current;
        var original = data.ToolPresentations.All[0];
        var custom = original with
        {
            Id = "custom",
            Index = 1,
            MiningColor = Colors.Red,
            RepairingColor = Colors.Gold,
            PulseSound = data.WeaponPresentations.All[0].FireSound
        };
        var assets = new VfxAssetProvider([], [], [original, custom]);
        var effects = new ToolPresentationController();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(effects);
        try
        {
            effects.Initialize(assets);
            var session = Guid.NewGuid();
            effects.Clear(0, session);
            var pulse = new AcceptedToolPulse(session, 10, 1, 1, 1, ToolKind.Mining, 1, 30, new(5, 6), new(100, 0));
            effects.Enqueue(pulse with { Profile = 2 }, false);
            Assert.That(effects.ActiveCount, Is.Zero);
            effects.Enqueue(pulse, false);
            effects.Enqueue(pulse, false);
            var voice = effects.GetNode<AudioStreamPlayer2D>("ToolVoice0");
            var mining = effects.GetNode<Polygon2D>("ToolEffect1_0/Beam");
            effects.Advance(10, 9);
            Assert.That(mining.IsVisibleInTree(), Is.False);
            Assert.That(voice.Stream, Is.Null);
            effects.Advance(10, 10);
            Assert.That(mining.IsVisibleInTree(), Is.True);
            Assert.That(mining.Modulate, Is.EqualTo(custom.MiningColor));
            Assert.That(((ShaderMaterial)mining.Material).Shader.ResourcePath, Is.EqualTo(custom.BeamShaderPath));
            Assert.That(custom.PulseSound.SoundPaths, Does.Contain(voice.Stream.ResourcePath));
            Assert.That(voice.Bus.ToString(), Is.EqualTo("Abilities"));
            Assert.That(voice.GlobalPosition, Is.EqualTo(pulse.Origin));
            effects.Enqueue(pulse with { Item = 2, Kind = ToolKind.Repairing }, true);
            var repair = effects.GetNode<Polygon2D>("ToolEffect1_1/Beam");
            Assert.That(repair.Modulate, Is.EqualTo(custom.RepairingColor));
            Assert.That(repair.Material, Is.SameAs(mining.Material));
            Assert.That(mining.Material, Is.Not.SameAs(effects.GetNode<Polygon2D>("ToolEffect0_0/Beam").Material));
            Assert.That(effects.Metrics(1).Active, Is.EqualTo(2));
            Assert.That(effects.Metrics(0).Active, Is.Zero);
            effects.Clear(10, session);
            Assert.That(effects.ActiveCount, Is.Zero);
            Assert.That(voice.Stream, Is.Null);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void PoolsBothColorsAndRejectsDuplicatesExpiredAndWrongSessions()
    {
        var effects = new ToolPresentationController();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(effects);
        try
        {
            effects.Initialize(VfxAssetProvider.Current);
            var session = Guid.NewGuid();
            effects.Clear(0, session);
            var pulse = new AcceptedToolPulse(session, 1, 1, 1, 1, ToolKind.Mining, 0, 30, Vector2.Zero, new(100, 0));
            effects.Enqueue(pulse, true);
            effects.Enqueue(pulse, true);
            effects.Enqueue(pulse with { Session = Guid.NewGuid(), Item = 2 }, true);
            Assert.That(effects.ActiveCount, Is.EqualTo(1));
            effects.Enqueue(pulse with { Item = 2, Kind = ToolKind.Repairing }, false);
            effects.Advance(10, 0);
            var mining = effects.GetChild<ToolBeamEffect>(0);
            var repair = effects.GetChild<ToolBeamEffect>(1);
            Assert.That(mining.Visible, Is.True);
            Assert.That(repair.Visible, Is.False);
            effects.Advance(16, 10);
            Assert.That(repair.Visible, Is.True);
            var miningVisual = mining.GetNode<Polygon2D>("Beam");
            var repairVisual = repair.GetNode<Polygon2D>("Beam");
            Assert.That(miningVisual.Modulate.B, Is.GreaterThan(miningVisual.Modulate.G));
            Assert.That(repairVisual.Modulate.G, Is.GreaterThan(repairVisual.Modulate.B));
            Assert.That(miningVisual.Material, Is.SameAs(repairVisual.Material));
            Assert.That(miningVisual.GetInstanceShaderParameter("phase").AsSingle(), Is.EqualTo(.5f).Within(.00001));
            Assert.That(repairVisual.GetInstanceShaderParameter("phase").AsSingle(), Is.EqualTo(.3f).Within(.00001));
            effects.Advance(31, 31);
            Assert.That(effects.ActiveCount, Is.Zero);
            Assert.That(mining.Visible, Is.False);
            effects.Enqueue(pulse with { Item = 3 }, true);
            Assert.That(effects.ActiveCount, Is.Zero);
            effects.Clear(31, session);
            effects.Enqueue(pulse with { Tick = 31, Item = 4 }, true);
            Assert.That(effects.ActiveCount, Is.Zero);
        }
        finally { effects.Free(); }
    }
}
