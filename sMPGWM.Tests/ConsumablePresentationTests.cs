using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ConsumablePresentationTests
{
    private SubViewport _view = null!;
    private ConsumablePresentationController _effects = null!;
    private ShipController _caster = null!, _target = null!;
    private AcceptedConsumableUse _launch;
    private MultiMesh Mesh => _effects.GetNode<MultiMeshInstance2D>("Drones").Multimesh;
    private AudioStreamPlayer2D Voice => _effects.GetNode<AudioStreamPlayer2D>("DroneVoice0");

    [SetUp]
    public void SetUp()
    {
        _view = new SubViewport { Size = new(800, 600), World2D = new World2D() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(_view);
        var data = GameplayDefinitions.Current;
        var fighter = data.Ships.GetById("fighter_m");
        _view.AddChild(_caster = ShipFactory.Create(fighter, "caster", new(100, 300), 0, Vector2.Zero));
        _view.AddChild(_target = ShipFactory.Create(fighter, "target", new(500, 300), 0, Vector2.Zero));
        _view.AddChild(_effects = new ConsumablePresentationController());
        _effects.Initialize(VfxAssetProvider.Current);
        _launch = new(Guid.NewGuid(), 10, 1, 1, 2, data.Items.GetIndexById("repair_drone"), new(101, 302));
        _effects.Clear(0, _launch.Session);
    }

    [TearDown]
    public void TearDown()
    {
        _view.Free();
        _view.Dispose();
    }

    [Test]
    public void KitFollowsDisplayedShipWithoutRotatingAndPlaysOneClipPerActivation()
    {
        var assets = VfxAssetProvider.Current;
        var data = GameplayDefinitions.Current;
        var sounds = assets.GetSound(data.SoundEffects.Kits).Streams;
        var particles = _effects.GetNode<GpuParticles2D>("KitParticles0");
        string[] ids = ["health_kit", "shield_kit", "energy_kit", "weapon_kit", "mining_kit"];
        for (var i = 0; i < ids.Length; i++)
        {
            var use = _launch with { Tick = 10 + i * 100, Sequence = i + 1, Target = 1, ItemIndex = data.Items.GetIndexById(ids[i]) };
            var voice = _effects.GetNode<AudioStreamPlayer2D>("KitVoice" + i);
            _effects.Enqueue(use, _caster, _caster, false);
            _effects.Enqueue(use, _caster, _caster, false);
            _effects.Advance(use.Tick + 100, use.Tick - .5, null);
            Assert.That(_effects.KitMetrics.Active, Is.EqualTo(1));
            Assert.That(_effects.DroneMetrics.Active, Is.Zero);
            Assert.That(particles.Visible, Is.False);
            Assert.That(voice.Stream, Is.Null);
            _effects.Advance(use.Tick + 100, use.Tick, null);
            Assert.That(voice.Stream, Is.SameAs(sounds[i % 3]));
            Assert.That(voice.GlobalPosition, Is.EqualTo(_caster.DisplayedPosition));
            Assert.That(voice.Playing, Is.True);
            Assert.That(particles.Visible && particles.Emitting && particles.OneShot, Is.True);
            Assert.That(particles.SelfModulate, Is.EqualTo(assets.GetKitColor(use.ItemIndex)));
            _caster.ShipPresentation.Present(new(200 + i, 320), 1.5f);
            _effects.Advance(use.Tick + 100, use.Tick + 1, null);
            Assert.That(particles.GlobalPosition, Is.EqualTo(_caster.DisplayedPosition));
            Assert.That(particles.GlobalRotation, Is.Zero);
            _effects.Advance(use.Tick + 100, use.Tick + PreparedKitParticles.DurationTicks, null);
            _effects.Enqueue(use, _caster, _caster, false);
            Assert.That(_effects.HasActiveEffects, Is.False);
            Assert.That(particles.Visible || particles.Emitting, Is.False);
        }
        Assert.That(_effects.GetNode<AudioStreamPlayer2D>("KitVoice5").Stream, Is.Null);
        Assert.That(Voice.Stream, Is.Null);
    }

    [Test]
    public void KitPoolSharesPreparedAssetsAndReleasesOnHideAndReset()
    {
        var kit = _launch with { Target = 1, ItemIndex = GameplayDefinitions.Current.Items.GetIndexById("health_kit") };
        var first = _effects.GetNode<GpuParticles2D>("KitParticles0");
        var second = _effects.GetNode<GpuParticles2D>("KitParticles1");
        Assert.That(first.Texture, Is.SameAs(second.Texture));
        Assert.That(first.Material, Is.SameAs(second.Material));
        Assert.That(first.ProcessMaterial, Is.SameAs(second.ProcessMaterial));
        var children = _effects.GetChildCount();
        const int capacity = KitEffectPool.Capacity;
        for (var i = 0; i <= capacity; i++)
            _effects.Enqueue(kit with { Sequence = i + 1 }, _caster, _caster, true);
        Assert.That(_effects.KitMetrics, Is.EqualTo(new EffectPoolMetrics(capacity, capacity, capacity, 1)));
        _effects.Advance(10, 0, null);
        _effects.Advance(11, 0, null);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 12; tick < 60; tick++) _effects.Advance(tick, 0, null);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
        _caster.Hide();
        _effects.Advance(60, 0, null);
        Assert.That(_effects.HasActiveEffects, Is.False);
        Assert.That(first.Visible || second.Visible, Is.False);
        _caster.Show();
        _effects.Enqueue(kit with { Sequence = 100, Tick = 61 }, _caster, _caster, true);
        _effects.Advance(61, 0, null);
        Assert.That(_effects.KitMetrics.Active, Is.EqualTo(1));
        _effects.Clear(61, kit.Session);
        Assert.That(_effects.GetNode<AudioStreamPlayer2D>("KitVoice0").Stream, Is.Null);
        _effects.Enqueue(kit, _caster, _caster, true);
        Assert.That(_effects.HasActiveEffects, Is.False);
        Assert.That(_effects.GetChildCount(), Is.EqualTo(children));
    }

    [Test]
    public void RemoteSwarmLaunchesAtFixtureAndFollowsDisplayedTargetUntilExpiry()
    {
        _effects.Enqueue(_launch, _caster, _target, false);
        _effects.Enqueue(_launch, _caster, _target, false);
        _effects.Enqueue(_launch with { Session = Guid.NewGuid(), Sequence = 2 }, _caster, _target, false);
        _effects.Advance(100, 9.5, null);
        Assert.That(_effects.DroneMetrics.Active, Is.EqualTo(1));
        Assert.That(Mesh.VisibleInstanceCount, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        _caster.ShipPresentation.Present(new(120, 310), .5f);
        _effects.Advance(101, 10, null);
        var origin = _caster.ShipPresentation.Visuals.GlobalTransform * _caster.ShipRuntime.ToolFixturePoint;
        Assert.That(Voice.GlobalPosition, Is.EqualTo(origin));
        _effects.Advance(130, 23, null);
        Assert.That(Voice.GlobalPosition.X, Is.InRange(origin.X + 1, _target.DisplayedPosition.X - 1));
        Assert.That(Mesh.VisibleInstanceCount, Is.EqualTo(6));
        _target.ShipPresentation.Present(new(540, 360), 1.2f);
        _effects.Advance(150, 65, null);
        Assert.That(Voice.GlobalPosition, Is.EqualTo(_target.DisplayedPosition));
        _effects.Advance(150, 129.9, null);
        Assert.That(_effects.DroneMetrics.Active, Is.EqualTo(1));
        _effects.Advance(151, 130, null);
        Assert.That(_effects.DroneMetrics.Active, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        Assert.That(Mesh.VisibleInstanceCount, Is.Zero);
        _effects.Enqueue(_launch, _caster, _target, false);
        Assert.That(_effects.DroneMetrics.Active, Is.Zero);
    }

    [Test]
    public void FullPoolReusesOneMeshAndDoesNotAllocateDuringHullPasses()
    {
        var capacity = ConsumablePresentationController.DroneCapacity;
        var mesh = Mesh;
        var children = _effects.GetChildCount();
        for (var i = 0; i <= capacity; i++)
            _effects.Enqueue(_launch with { Sequence = i + 1 }, _target, _target, true);
        Assert.That(_effects.DroneMetrics, Is.EqualTo(new EffectPoolMetrics(capacity, capacity, capacity, 1)));
        _effects.Advance(10, 0, null);
        for (var tick = 30; tick < 50; tick++) _effects.Advance(tick, 0, null);
        Assert.That(mesh.VisibleInstanceCount, Is.EqualTo(6 * capacity));
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 50; tick < 125; tick++) _effects.Advance(tick, 0, null);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(bytes, Is.Zero);
        _effects.Clear(125, _launch.Session);
        Assert.That(mesh.VisibleInstanceCount, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        _effects.Enqueue(_launch with { Tick = 125 }, _caster, _target, true);
        Assert.That(_effects.DroneMetrics.Active, Is.Zero);
        _effects.Enqueue(_launch with { Tick = 126 }, _caster, _target, true);
        _effects.Advance(140, 0, null);
        Assert.That(Mesh, Is.SameAs(mesh));
        Assert.That(mesh.VisibleInstanceCount, Is.EqualTo(6));
        Assert.That(_effects.GetChildCount(), Is.EqualTo(children));
    }

    [Test]
    public void TimedDronesStopOnDispelAndIgnoreUnrelatedEffects()
    {
        var data = GameplayDefinitions.Current;
        var entry = _launch with { ItemIndex = data.Items.GetIndexById("disrupter_drone") };
        var target = _target.ShipRuntime;
        target.Expire(entry.Tick);
        Assert.That(data.AbilityDefinitions.TryGetBehaviour("disrupted", out var disruption), Is.True);
        Assert.That(target.ApplyBehaviour(disruption, entry.Tick, 1, out _, sourceId: EffectSource.Consumable), Is.True);
        _effects.Enqueue(entry, _caster, _target, true);
        _effects.Advance(10, 0, null);
        Assert.That(Voice.Playing, Is.True);
        Assert.That(target.RemoveSourceBehaviour("disrupted", default), Is.True);
        _effects.Advance(11, 0, null);
        Assert.That(_effects.DroneMetrics.Active, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        Assert.That(Mesh.VisibleInstanceCount, Is.Zero);
        Assert.That(VfxAssetProvider.Current.GetDroneProfile(data.Items.GetIndexById("weapon_kit")), Is.Null);
    }

    [Test]
    public void HiddenAndRemovedTargetsReleaseVisualsAndSound()
    {
        _effects.Enqueue(_launch, _caster, _target, false);
        _effects.Advance(10, 10, null);
        _target.Hide();
        _effects.Advance(11, 11, null);
        Assert.That(_effects.DroneMetrics.Active, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        _target.Show();
        _effects.Enqueue(_launch with { Sequence = 2 }, _caster, _target, false);
        _effects.Advance(12, 12, null);
        _target.Free();
        _effects.Advance(13, 13, null);
        Assert.That(_effects.DroneMetrics.Active, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
    }

    [Test]
    public void EveryBakedContactFallsOnAnOpaquePixel()
    {
        foreach (var definition in GameplayDefinitions.Current.ShipPresentations.All)
        {
            var assets = ShipPreparation.Get(definition);
            using var image = assets.Texture.GetImage();
            if (image.IsCompressed()) image.Decompress();
            for (var i = 0; i < 128; i++)
            {
                var impact = assets.DroneHull.Impact(i * Mathf.Tau / 128);
                var point = (Vector2I)(impact + (Vector2)image.GetSize() * .5f);
                Assert.That(image.GetPixelv(point).A, Is.GreaterThan(.5f), definition.Id);
            }
        }
    }
}
