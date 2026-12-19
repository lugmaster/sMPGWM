using Godot;
using sMPGWM.Scripts.AudioSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class DroneSoundPool
{
    internal const int Capacity = 8;
    private readonly Viewport _viewport;
    private readonly PreparedSoundEffect _sound;
    private readonly (int Slot, AudioStreamPlayer2D Player)[] _voices = new (int, AudioStreamPlayer2D)[Capacity];
    private readonly (int Slot, Vector2 Center, float DistanceSquared)[] _nearest = new (int, Vector2, float)[Capacity];
    private Vector2? _listener;
    private int _active, _count;

    internal DroneSoundPool(Node parent, PreparedSoundEffect sound)
    {
        _viewport = parent.GetViewport();
        _sound = sound;
        for (var i = 0; i < Capacity; i++)
            _voices[i].Player = PositionalSoundPool.CreateVoice(parent, "DroneVoice" + i, AudioSettings.AbilitiesBus, 6);
    }

    internal void BeginFrame()
    {
        _listener = null;
        _count = 0;
    }

    internal void Submit(int slot, Vector2 center)
    {
        var listener = _listener ??= PositionalSoundPool.ListenerPosition(_viewport);
        var distanceSquared = listener.DistanceSquaredTo(center);
        if (distanceSquared >= PositionalSoundPool.MaxDistance * PositionalSoundPool.MaxDistance ||
            _count == Capacity && distanceSquared >= _nearest[^1].DistanceSquared) return;

        if (_count < Capacity) _count++;
        var index = _count - 1;
        while (index > 0 && distanceSquared < _nearest[index - 1].DistanceSquared)
        {
            _nearest[index] = _nearest[index - 1];
            index--;
        }
        _nearest[index] = (slot, center, distanceSquared);
    }

    internal void EndFrame()
    {
        // Keep clips playing as swarms move past each other and change distance order.
        for (var i = _active - 1; i >= 0; i--)
        {
            var (slot, voice) = _voices[i];
            var index = 0;
            while (index < _count && _nearest[index].Slot != slot) index++;
            if (index == _count)
            {
                Stop(i);
                continue;
            }
            var center = _nearest[index].Center;
            _nearest[index] = _nearest[--_count];
            if (voice.Playing) voice.GlobalPosition = center;
            else PositionalSoundPool.Start(voice, _sound, center);
        }

        for (var i = 0; i < _count; i++)
        {
            ref var voice = ref _voices[_active++];
            voice.Slot = _nearest[i].Slot;
            PositionalSoundPool.Start(voice.Player, _sound, _nearest[i].Center);
        }
    }

    private void Stop(int index)
    {
        var voice = _voices[index].Player;
        voice.Stop();
        voice.Stream = null;
        _voices[index] = _voices[--_active];
        _voices[_active] = (default, voice);
    }

    internal void Clear()
    {
        BeginFrame();
        while (_active > 0) Stop(_active - 1);
    }
}
