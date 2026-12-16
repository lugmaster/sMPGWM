using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PositionalSoundPool
{
    private readonly AudioStreamPlayer2D[] _voices = new AudioStreamPlayer2D[24];

    internal PositionalSoundPool(Node parent, string namePrefix)
    {
        for (var i = 0; i < _voices.Length; i++)
        {
            var voice = _voices[i] = new() { Name = namePrefix + i, MaxDistance = 1600, VolumeDb = -16, MaxPolyphony = 1 };
            parent.AddChild(voice);
        }
    }

    internal void Bind(VfxEffectPool effects, AudioStream sound) =>
        effects.Presented += origin => Play(sound, origin);

    private void Play(AudioStream sound, Vector2 origin)
    {
        foreach (var voice in _voices)
        {
            if (voice.Playing) continue;
            voice.Stream = sound;
            voice.GlobalPosition = origin;
            voice.Play();
            return;
        }
    }

    internal void Clear()
    {
        foreach (var voice in _voices)
        {
            voice.Stop();
            voice.Stream = null;
        }
    }
}
