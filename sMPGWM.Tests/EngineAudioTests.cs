using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class EngineAudioTests
{
    [Test]
    public void EngineLoopsFollowTheShipAndCrossfadeWithoutRestartingOnReversal()
    {
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        try
        {
            var sounds = GameplayDefinitions.Current.ShipPresentations.GetById("fighter_m");
            var engine = new EngineAudio(parent, sounds);
            var idle = parent.GetNode<AudioStreamPlayer2D>("EngineIdle");
            var high = parent.GetNode<AudioStreamPlayer2D>("EngineAccelerating");
            var med = parent.GetNode<AudioStreamPlayer2D>("EngineCruising");
            var max = parent.GetNode<AudioStreamPlayer2D>("EngineAfterburner");
            engine.Update(FlightState.Idle, 1);
            CheckLoop(idle, sounds.EngineIdle!);
            var initial = idle.VolumeLinear;
            var playback = idle.GetStreamPlayback();
            engine.Update(FlightState.Accelerating, .05);
            CheckLoop(high, sounds.EngineAccelerating!);
            Assert.That(idle.VolumeLinear, Is.InRange(.01f, initial - .001f));
            engine.Update(FlightState.Idle, .1);
            Assert.That(idle.GetStreamPlayback(), Is.SameAs(playback));
            Assert.That(idle.VolumeLinear, Is.EqualTo(initial).Within(.0001f));
            Assert.That(high.Playing, Is.False);

            engine.Update(FlightState.FlyingMaxSpeed, 1);
            CheckLoop(med, sounds.EngineCruising);
            Assert.That(idle.Playing, Is.False);
            parent.Position = new Vector2(220, -60);
            engine.Update(FlightState.Afterburning, .05);
            CheckLoop(max, sounds.EngineAfterburner!);
            Assert.That(max.GlobalPosition, Is.EqualTo(parent.Position));
            Assert.That(med.Playing, Is.True);
            engine.Update(null, .01);
            Assert.That(max.Playing || med.Playing, Is.False);
        }
        finally { parent.Free(); }
    }

    private static void CheckLoop(AudioStreamPlayer2D voice, SoundEffectDefinition sound)
    {
        Assert.That(voice.Playing, Is.True);
        Assert.That(voice.Stream.ResourcePath, Is.EqualTo(sound.SoundPaths[0]));
        var stream = (AudioStreamWav)voice.Stream;
        Assert.That(stream.LoopMode, Is.EqualTo(AudioStreamWav.LoopModeEnum.Forward));
        Assert.That(stream.LoopEnd, Is.GreaterThan(stream.LoopBegin));
    }
}
