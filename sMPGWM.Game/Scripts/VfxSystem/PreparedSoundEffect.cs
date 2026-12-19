using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class PreparedSoundEffect
{
    private readonly IReadOnlyList<float> _pitches;
    private readonly bool _sequential;
    private int _lastStream = -1;
    private int _lastPitch = -1;
    public IReadOnlyList<AudioStream> Streams { get; }

    internal PreparedSoundEffect(AudioStream[] streams, IReadOnlyList<float> pitches)
    {
        Streams = Array.AsReadOnly(streams);
        _pitches = pitches;
    }

    private PreparedSoundEffect(PreparedSoundEffect source)
    {
        Streams = source.Streams;
        _pitches = source._pitches;
        _sequential = true;
    }

    internal PreparedSoundEffect CreateSequence() => new(this);

    internal (AudioStream Stream, float Pitch) Next()
    {
        _lastStream = _sequential ? (_lastStream + 1) % Streams.Count : Pick(Streams.Count, _lastStream);
        if (_pitches.Count == 0) return (Streams[_lastStream], 1);
        _lastPitch = Pick(_pitches.Count, _lastPitch);
        return (Streams[_lastStream], _pitches[_lastPitch]);
    }

    private static int Pick(int count, int previous)
    {
        if (count == 1) return 0;
        if (previous < 0) return Random.Shared.Next(count);
        var index = Random.Shared.Next(count - 1);
        return index >= previous ? index + 1 : index;
    }
}
