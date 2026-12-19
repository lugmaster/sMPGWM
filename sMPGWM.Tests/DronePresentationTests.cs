using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class DronePresentationTests
{
    private SubViewport _view = null!;
    private DronePresentationController _effects = null!;
    private ShipController _caster = null!, _target = null!;
    private AcceptedDroneLaunch _launch;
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
        _view.AddChild(_effects = new DronePresentationController());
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
    public void RemoteSwarmLaunchesAtFixtureAndFollowsDisplayedTargetUntilExpiry()
    {
        _effects.Enqueue(_launch, _caster, _target, false);
        _effects.Enqueue(_launch, _caster, _target, false);
        _effects.Enqueue(_launch with { Session = Guid.NewGuid(), Sequence = 2 }, _caster, _target, false);
        _effects.Advance(100, 9.5, null);
        Assert.That(_effects.Metrics.Active, Is.EqualTo(1));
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
        Assert.That(_effects.Metrics.Active, Is.EqualTo(1));
        _effects.Advance(151, 130, null);
        Assert.That(_effects.Metrics.Active, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        Assert.That(Mesh.VisibleInstanceCount, Is.Zero);
        _effects.Enqueue(_launch, _caster, _target, false);
        Assert.That(_effects.Metrics.Active, Is.Zero);
    }

    [Test]
    public void FullPoolReusesOneMeshAndDoesNotAllocateDuringHullPasses()
    {
        var capacity = DronePresentationController.Capacity;
        var mesh = Mesh;
        var children = _effects.GetChildCount();
        for (var i = 0; i <= capacity; i++)
            _effects.Enqueue(_launch with { Sequence = i + 1 }, _target, _target, true);
        Assert.That(_effects.Metrics, Is.EqualTo(new EffectPoolMetrics(capacity, capacity, capacity, 1)));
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
        Assert.That(_effects.Metrics.Active, Is.Zero);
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
        Assert.That(target.ApplyBehaviour(disruption, entry.Tick, 1, out _), Is.True);
        _effects.Enqueue(entry, _caster, _target, true);
        _effects.Advance(10, 0, null);
        Assert.That(Voice.Playing, Is.True);
        Assert.That(target.RemoveSourceBehaviour("disrupted", default), Is.True);
        _effects.Advance(11, 0, null);
        Assert.That(_effects.Metrics.Active, Is.Zero);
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
        Assert.That(_effects.Metrics.Active, Is.Zero);
        Assert.That(Voice.Stream, Is.Null);
        _target.Show();
        _effects.Enqueue(_launch with { Sequence = 2 }, _caster, _target, false);
        _effects.Advance(12, 12, null);
        _target.Free();
        _effects.Advance(13, 13, null);
        Assert.That(_effects.Metrics.Active, Is.Zero);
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
