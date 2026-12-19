using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class EngineAudioTests
{
    [Test]
    public void LocalEngineIsLouderAndRebindingChangesGainWithoutRestarting()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var local = world.Players[1].ControlledShip!.ShipPresentation;
        var remote = world.Players[2].ControlledShip!.ShipPresentation;
        var idle = local.Visuals.GetNode<AudioStreamPlayer2D>("EngineIdle");
        var other = remote.Visuals.GetNode<AudioStreamPlayer2D>("EngineIdle");
        var flame = local.Visuals.GetNode<ColorRect>("Thruster0/Flame");
        var children = local.Visuals.GetChildCount();
        Assert.That(idle.Playing || other.Playing || flame.Visible, Is.False);
        local.UpdateEngine(.3);
        remote.UpdateEngine(.3);
        Assert.That(local.Visuals.GetChildCount(), Is.EqualTo(children));
        Assert.That(idle.Playing && other.Playing, Is.True);
        var playerIdleDb = -25 + AudioSettings.EngineGainDb + AudioSettings.PlayerEngineTrimDb;
        Assert.That(other.VolumeDb, Is.EqualTo(playerIdleDb - 6).Within(.001f));
        Assert.That(idle.VolumeDb - other.VolumeDb, Is.EqualTo(6f).Within(.001f));
        var playback = idle.GetStreamPlayback();

        world.BindLocalPeer(0);
        local.UpdateEngine(.3);
        Assert.That(idle.VolumeDb, Is.EqualTo(other.VolumeDb).Within(.001f));
        world.BindLocalPeer(1);
        local.UpdateEngine(.3);
        Assert.That(idle.VolumeDb - other.VolumeDb, Is.EqualTo(6f).Within(.001f));
        Assert.That(idle.GetStreamPlayback(), Is.SameAs(playback));
    }

    [Test]
    public void EngineLoopsFollowTheShipAndCrossfadeWithoutRestartingOnReversal()
    {
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        try
        {
            var ship = GameplayDefinitions.Current.Ships.GetById("fighter_m");
            var sounds = ship.Presentation;
            var engine = new EngineAudio(parent, ship);
            var gainDb = AudioSettings.EngineGainDb + AudioSettings.PlayerEngineTrimDb;
            var idle = parent.GetNode<AudioStreamPlayer2D>("EngineIdle");
            var high = parent.GetNode<AudioStreamPlayer2D>("EngineAccelerating");
            var med = parent.GetNode<AudioStreamPlayer2D>("EngineCruising");
            var max = parent.GetNode<AudioStreamPlayer2D>("EngineAfterburner");
            engine.Update(FlightState.Idle, 1, true);
            CheckLoop(idle, sounds.EngineIdle!);
            Assert.That(idle.VolumeDb, Is.EqualTo(-25 + gainDb).Within(.001f));
            var initial = idle.VolumeLinear;
            var playback = idle.GetStreamPlayback();
            engine.Update(FlightState.Accelerating, .05, true);
            CheckLoop(high, sounds.EngineAccelerating!);
            Assert.That(idle.VolumeLinear, Is.GreaterThan(0f).And.LessThan(initial));
            engine.Update(FlightState.Idle, .1, true);
            Assert.That(idle.GetStreamPlayback(), Is.SameAs(playback));
            Assert.That(idle.VolumeLinear, Is.EqualTo(initial).Within(.0001f));
            Assert.That(high.Playing, Is.False);

            engine.Update(FlightState.FlyingMaxSpeed, 1, true);
            CheckLoop(med, sounds.EngineCruising);
            Assert.That(med.VolumeDb, Is.EqualTo(-22 + gainDb).Within(.001f));
            Assert.That(idle.Playing, Is.False);
            parent.Position = new Vector2(220, -60);
            engine.Update(FlightState.Afterburning, .05, true);
            CheckLoop(max, sounds.EngineAfterburner!);
            Assert.That(max.GlobalPosition, Is.EqualTo(parent.Position));
            Assert.That(med.Playing, Is.True);
            engine.Update(null, .01, true);
            Assert.That(max.Playing || med.Playing, Is.False);
        }
        finally { parent.Free(); }
    }

    private static void CheckLoop(AudioStreamPlayer2D voice, SoundEffectDefinition sound)
    {
        Assert.That(voice.Bus.ToString(), Is.EqualTo("Engines"));
        Assert.That(voice.Playing, Is.True);
        Assert.That(voice.Stream.ResourcePath, Is.EqualTo(sound.SoundPaths[0]));
        var stream = (AudioStreamWav)voice.Stream;
        Assert.That(stream.LoopMode, Is.EqualTo(AudioStreamWav.LoopModeEnum.Forward));
        Assert.That(stream.LoopEnd, Is.GreaterThan(stream.LoopBegin));
    }
}
