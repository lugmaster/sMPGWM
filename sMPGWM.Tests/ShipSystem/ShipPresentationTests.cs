using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public sealed class ShipPresentationTests
{
    private static Node TestRoot => ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");

    [Test]
    public void ShieldMaskGrowsBeyondTheTextureAndRemovesOverlappingEdges()
    {
        using var hull = Image.CreateEmpty(14, 8, false, Image.Format.Rgba8);
        hull.FillRect(new Rect2I(0, 0, 5, 8), Colors.White);
        hull.FillRect(new Rect2I(9, 0, 5, 8), Colors.White);
        using var shield = ShieldMask.Create(hull, 3);
        using var mask = shield.GetImage();
        var margin = (mask.GetWidth() - hull.GetWidth()) / 2;
        var y = margin + 4;
        Assert.That(mask.GetPixel(margin - 4, y).R, Is.LessThan(.5f));
        Assert.That(mask.GetPixel(margin - 3, y).R, Is.GreaterThan(.5f));
        Assert.That(mask.GetPixel(margin + 7, y).R, Is.GreaterThan(.6f));
        Assert.That(mask.GetPixel(margin - 3, margin - 3).R, Is.LessThan(.5f));
    }

    [Test]
    public void ShieldSweepsOnceOnStartupAndRecoveryAndTheBreakingHitStillRipples()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        TestRoot.AddChild(world);
        try
        {
            var ship = world.Entities[world.ApproveSpawn(1, PlayerStartupData.Create()).EntityId];
            var other = world.Entities[world.ApproveSpawn(2, PlayerStartupData.Create()).EntityId];
            var shield = ship.ShipPresentation.Shield;
            var runtime = ship.ShipRuntime;
            Assert.That(shield.Texture, Is.SameAs(other.ShipPresentation.Shield.Texture));
            Assert.That(shield.Visible && shield.IsProcessing(), Is.True);
            shield._Process(1.3);
            Assert.That(shield.Visible || shield.IsProcessing(), Is.False);
            runtime.ResolveDamage(1);
            runtime.AdvanceResources(1);
            Assert.That(shield.Visible, Is.False);
            runtime.SetShieldCurrent(0);
            ship.ShipPresentation.RippleShield(new(5, -12));
            shield._Process(.1);
            ship.ShipPresentation.RippleShield(new(-3, 10));
            Assert.That(shield.Visible, Is.True);
            Assert.That(shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(new Vector2(5, -12)));
            Assert.That(shield.GetInstanceShaderParameter("hit_b").AsVector2(), Is.EqualTo(new Vector2(-3, 10)));
            Assert.That(shield.GetInstanceShaderParameter("ripples").AsVector4().X, Is.InRange(.17f, .19f));
            shield._Process(.6);
            Assert.That(shield.Visible || shield.IsProcessing(), Is.False);
            runtime.AdvanceResources(runtime.ShieldDowntimeDeadline);
            Assert.That(runtime.ShieldProtectionAvailable && shield.Visible, Is.True);
            shield._Process(.3);
            runtime.AdvanceResources(runtime.AuthoritativeTick + 1);
            Assert.That(shield.GetInstanceShaderParameter("activation").AsSingle(), Is.EqualTo(.25f).Within(.001));
            runtime.SetShieldCurrent(0);
            Assert.That(shield.Visible, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void HoverAndHitFlashAreIndependentAndLocalToOneSprite()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        TestRoot.AddChild(world);
        try
        {
            var ship = world.Entities[world.ApproveSpawn(1, new("fighter")).EntityId];
            var other = world.Entities[world.ApproveSpawn(2, new("fighter")).EntityId];
            var sprite = ship.ShipPresentation.Sprite;
            var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
            Assert.That(sprite.Material, Is.SameAs(other.ShipPresentation.Sprite.Material));
            ship.ShipPresentation.SetHovered(true);
            Assert.That(sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.True);
            Assert.That(other.ShipPresentation.Sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.False);
            ship.ShipRuntime.ResolveDamage(0);
            Assert.That(flash.IsPlaying(), Is.False);
            Assert.That(ship.ShipRuntime.ResolveDamage(1).HealthDamage, Is.Positive);
            Assert.That(sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.EqualTo(1));
            Assert.That(other.ShipPresentation.Sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.Zero);
            flash.Advance(.09);
            Assert.That(sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.InRange(.4f, .6f));
            flash.Advance(.1);
            Assert.That(sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.Zero);
            Assert.That(sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.True);
            ship.ShipPresentation.SetHovered(false);
            Assert.That(sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.False);
            ship.ShipRuntime.ResolveDamage(1);
            Assert.That(flash.IsPlaying(), Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void SnapshotsSkipHistoricalHitsAndDeltasFlashOnceEvenAfterImmediateShieldRecovery()
    {
        var world = new GameWorld();
        TestRoot.AddChild(world);
        using var host = ShipRuntimeFixture.WithCombatSystems();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        try
        {
            var ship = world.Entities[world.ApproveSpawn(1, new("fighter")).EntityId];
            var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
            var definitions = GameplayDefinitions.Current;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            void Publish()
            {
                using var rows = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! };
                Assert.That(receiver.Apply(rows, world, definitions, Resolve), Is.True);
            }

            Assert.That(host.ResolveDamage(1).ShieldDamage, Is.Positive);
            using var row = GameplaySnapshotCodec.Encode(ship.EntityId, host.CaptureForSync());
            using var baseline = new Godot.Collections.Array { row };
            Assert.That(GameplaySnapshotCodec.TryDecode(baseline, definitions, out var entries), Is.True);
            Assert.That(ship.ApplyGameplaySyncState(entries[0], presentDestruction: false), Is.True);
            Assert.That(ship.ShipRuntime.LastHitRevision, Is.EqualTo(host.LastHitRevision));
            Assert.That(flash.IsPlaying(), Is.False);
            row[20] = host.Revision + 1;
            Assert.That(GameplaySnapshotCodec.TryDecode(baseline, definitions, out _), Is.False);
            host.SetShieldCurrent(30);
            Publish();
            Assert.That(flash.IsPlaying(), Is.False);
            host.ResolveDamage(5);
            host.SetShieldCurrent(30);
            Publish();
            Assert.That(flash.IsPlaying(), Is.True);
            flash.Advance(.2);
            host.SetFaction(7);
            Publish();
            Assert.That(flash.IsPlaying(), Is.False);
            host.ResolveDamage(5);
            host.SetFaction(8);
            Publish();
            Assert.That(flash.IsPlaying(), Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }
}
