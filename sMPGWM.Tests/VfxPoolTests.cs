using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class VfxPoolTests
{
    private static Node2D CreateParent()
    {
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        return parent;
    }

    private static ExplosionDefinition ShipExplosion => GameplayDefinitions.Current.ShipPresentations.GetById("fighter").Explosion!;

    private static VfxEffectPool CreateExplosionPool(Node parent, int capacity = 1)
    {
        var definition = ShipExplosion;
        var prepared = VfxAssetProvider.Current.GetExplosion(definition);
        return new VfxEffectPool(parent, capacity, VfxEffectKind.Explosion,
            definition.FrameCount / definition.FramesPerSecond, texture: prepared.Texture, explosion: definition);
    }

    [Test]
    public void ReusedExplosionResetsFrameColorTransformAndOwnerWithoutReplacingNode()
    {
        var parent = CreateParent();
        try
        {
            var pool = CreateExplosionPool(parent);
            var effect = pool.Acquire(0, 0, true, new Vector2(30, 40), .5f)!;
            var sprite = (Sprite2D)effect.Node;
            var instanceId = sprite.GetInstanceId();
            pool.Advance(.21, 0);
            Assert.That(sprite.Frame, Is.EqualTo(4));
            sprite.Modulate = Colors.Red;
            sprite.SelfModulate = Colors.Blue;
            sprite.Scale = new Vector2(8, 9);
            effect.Owner = parent;
            effect.Offset = new Vector2(7, 8);
            pool.Advance(1, 0);
            Assert.That(sprite.Visible, Is.False);
            Assert.That(pool.ActiveCount, Is.Zero);

            var reused = pool.Acquire(2, 2, true, new Vector2(-20, 70), -.7f)!;
            Assert.That(reused.Node.GetInstanceId(), Is.EqualTo(instanceId));
            Assert.That(parent.GetChildCount(), Is.EqualTo(1));
            Assert.That(sprite.Frame, Is.Zero);
            Assert.That(sprite.GlobalPosition, Is.EqualTo(new Vector2(-20, 70)));
            Assert.That(sprite.GlobalRotation, Is.EqualTo(-.7f).Within(.00001));
            Assert.That(sprite.Scale.IsEqualApprox(Vector2.One * ShipExplosion.Scale), Is.True);
            Assert.That(sprite.Modulate, Is.EqualTo(Colors.White));
            Assert.That(sprite.SelfModulate, Is.EqualTo(Colors.White));
            Assert.That(reused.Owner, Is.Null);
            Assert.That(reused.Offset, Is.EqualTo(Vector2.Zero));
            Assert.That(sprite.ProcessMode, Is.EqualTo(Node.ProcessModeEnum.Disabled));
        }
        finally { parent.Free(); }
    }

    [Test]
    public void ReusedBeamPresentsOnlyAfterItsNewStrokeAndPhaseAreReady()
    {
        var parent = CreateParent();
        try
        {
            var pool = new VfxEffectPool(parent, 1, VfxEffectKind.ToolBeam, 1,
                toolProfile: VfxAssetProvider.Current.GetToolProfile(0));
            var pulse = new AcceptedToolPulse(Guid.NewGuid(), 1, 1, 1, 1, ToolKind.Mining, 0, 60,
                new(4, 9), new(90, 9), new(90, 19));
            var effect = pool.Acquire(0, .5, true, pulse.Origin, 0)!;
            var beam = effect.Beam!;
            var polygon = beam.GetNode<Polygon2D>("Beam");
            var impact = beam.GetNode<Polygon2D>("MiningImpact");
            beam.SetPulse(pulse);
            Assert.That(beam.Visible, Is.False);
            pool.Refresh(effect, .5);
            Assert.That(impact.IsVisibleInTree(), Is.True);
            pool.Advance(1, 0);

            var repair = pulse with { Kind = ToolKind.Repairing, Origin = new(90, 80), StrokeEnd = pulse.Endpoint };
            var presentations = 0;
            pool.Presented += origin =>
            {
                presentations++;
                Assert.That(origin, Is.EqualTo(repair.Origin));
                Assert.That(impact.Visible, Is.False);
                Assert.That(polygon.GetInstanceShaderParameter("phase").AsSingle(), Is.EqualTo(.25f));
                Assert.That(polygon.ToGlobal(Vector2.Right).IsEqualApprox(repair.Endpoint), Is.True);
            };
            var reused = pool.Acquire(1, 1.25, true, repair.Origin, 0)!;
            Assert.That(reused, Is.SameAs(effect));
            beam.SetPulse(repair);
            Assert.That(beam.Visible, Is.False);
            pool.Refresh(reused, 1.25);
            pool.Advance(1.5, 0);
            Assert.That(presentations, Is.EqualTo(1));
        }
        finally { parent.Free(); }
    }

    [Test]
    public void IndependentClocksHideFutureEffectsAndReleaseOnlyExpiredEffects()
    {
        var parent = CreateParent();
        try
        {
            var pool = CreateExplosionPool(parent, 2);
            var local = pool.Acquire(1, 0, true, Vector2.Zero, 0)!;
            var remote = pool.Acquire(1, 0, false, Vector2.One, 0)!;
            Assert.That(local.Node.Visible, Is.False);
            Assert.That(remote.Node.Visible, Is.False);
            pool.Advance(1.21, .5);
            Assert.That(local.Node.Visible, Is.True);
            Assert.That(((Sprite2D)local.Node).Frame, Is.EqualTo(4));
            Assert.That(remote.Node.Visible, Is.False);
            pool.Advance(2, 1.1);
            Assert.That(local.Node.Visible, Is.False);
            Assert.That(remote.Node.Visible, Is.True);
            Assert.That(pool.ActiveCount, Is.EqualTo(1));
            pool.Advance(2, 2);
            Assert.That(pool.ActiveCount, Is.Zero);
            Assert.That(remote.Node.Visible, Is.False);
            Assert.That(pool.Acquire(0, 2, true, Vector2.Zero, 0), Is.Null);
            Assert.That(pool.Metrics.Dropped, Is.Zero);
        }
        finally { parent.Free(); }
    }

    [Test]
    public void ExhaustionIsBoundedAndClearMakesEverySlotReusable()
    {
        var parent = CreateParent();
        try
        {
            var ships = CreateExplosionPool(parent, 2);
            var stations = CreateExplosionPool(parent, 1);
            Assert.That(ships.Acquire(0, 0, true, Vector2.Zero, 0), Is.Not.Null);
            Assert.That(ships.Acquire(0, 0, true, Vector2.Zero, 0), Is.Not.Null);
            Assert.That(ships.Acquire(0, 0, true, Vector2.Zero, 0), Is.Null);
            Assert.That(stations.Acquire(0, 0, true, Vector2.Zero, 0), Is.Not.Null);
            Assert.That(ships.Metrics.Dropped, Is.EqualTo(1));
            Assert.That(stations.Metrics.Dropped, Is.Zero);
            var children = parent.GetChildCount();
            ships.Clear();
            stations.Clear();
            for (var index = 0; index < children; index++)
                Assert.That(parent.GetChild<Node2D>(index).Visible, Is.False);
            Assert.That(ships.Acquire(2, 2, true, Vector2.Zero, 0), Is.Not.Null);
            Assert.That(ships.Acquire(2, 2, true, Vector2.Zero, 0), Is.Not.Null);
            Assert.That(stations.Acquire(2, 2, true, Vector2.Zero, 0), Is.Not.Null);
            Assert.That(parent.GetChildCount(), Is.EqualTo(children));
        }
        finally { parent.Free(); }
    }

    [Test]
    public void WarmedExplosionBurstsReuseNodesWithoutManagedAllocations()
    {
        var parent = CreateParent();
        try
        {
            var pool = CreateExplosionPool(parent, 32);
            for (var burst = 0; burst < 20; burst++) AdvanceBurst(burst);
            var children = parent.GetChildCount();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var burst = 20; burst < 220; burst++) AdvanceBurst(burst);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
            Assert.That(parent.GetChildCount(), Is.EqualTo(children));
            Assert.That(pool.Metrics.Dropped, Is.Zero);
            Assert.That(pool.Metrics.HighWater, Is.EqualTo(32));
            Assert.That(pool.ActiveCount, Is.Zero);

            void AdvanceBurst(int burst)
            {
                var now = (double)burst;
                for (var index = 0; index < 32; index++)
                    pool.Acquire(now, now, true, new Vector2(index, burst), 0);
                for (var frame = 1; frame <= 60; frame++) pool.Advance(now + frame / 60d, now);
            }
        }
        finally { parent.Free(); }
    }
}
