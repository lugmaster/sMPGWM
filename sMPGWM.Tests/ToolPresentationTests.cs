using Godot;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ToolPresentationTests
{
    [Test]
    public void PoolsBothColorsAndRejectsDuplicatesExpiredAndWrongSessions()
    {
        var effects = new ToolPresentationController();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(effects);
        try
        {
            effects.Initialize();
            var session = Guid.NewGuid();
            effects.Clear(0, session);
            var pulse = new AcceptedToolPulse(session, 1, 1, 1, 1, ToolKind.Mining, 30, Vector2.Zero, new(100, 0));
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
            effects.Advance(10, 10);
            Assert.That(repair.Visible, Is.True);
            var miningVisual = mining.GetNode<Polygon2D>("Beam");
            var repairVisual = repair.GetNode<Polygon2D>("Beam");
            Assert.That(miningVisual.Modulate.B, Is.GreaterThan(miningVisual.Modulate.G));
            Assert.That(repairVisual.Modulate.G, Is.GreaterThan(repairVisual.Modulate.B));
            Assert.That(miningVisual.Material, Is.Not.SameAs(repairVisual.Material));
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
