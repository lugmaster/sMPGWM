using Godot;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests;

internal sealed class CombatAudioProbe(string mode, int players, PositionalSoundPool weapons, PositionalSoundPool impacts)
    : IDisposable
{
    private readonly int[] _shots = new int[players - 1];
    private readonly int[] _hits = new int[players - 1];
    private readonly int _master = AudioServer.GetBusIndex("Master");
    private AudioEffectRecord? _recorder;
    private string? _path;
    private int _effect;
    private int _volleys;

    internal static CombatAudioProbe? Create(ShotPresentationController effects, int players)
    {
        var mode = System.Environment.GetEnvironmentVariable("SMPGWM_COMBAT_AUDIO");
        if (string.IsNullOrEmpty(mode)) return null;
        var (weapons, impacts) = effects.AudioPools;
        if (mode == "grouped")
        {
            weapons.IncludeNearbyRemoteCues();
            impacts.IncludeNearbyRemoteCues();
        }
        else if (mode != "current") throw new ArgumentException("SMPGWM_COMBAT_AUDIO must be current or grouped.");
        var probe = new CombatAudioProbe(mode, players, weapons, impacts);
        var path = System.Environment.GetEnvironmentVariable("SMPGWM_COMBAT_WAV");
        if (!string.IsNullOrEmpty(path)) probe.StartRecording(path);
        return probe;
    }

    private void StartRecording(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("SMPGWM_COMBAT_WAV requires an absolute .wav file path.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _path = path;
        _effect = AudioServer.GetBusEffectCount(_master);
        _recorder = new AudioEffectRecord { Format = AudioStreamWav.FormatEnum.Format16Bits };
        AudioServer.AddBusEffect(_master, _recorder);
        _recorder.SetRecordingActive(true);
    }

    internal void Record(AcceptedShot[] volley)
    {
        _volleys++;
        RecordOrigins(weapons, volley, _shots, false);
        RecordOrigins(impacts, volley, _hits, true);
    }

    private static void RecordOrigins(PositionalSoundPool pool, AcceptedShot[] volley, int[] counts, bool impact)
    {
        Span<Vector2> origins = stackalloc Vector2[PositionalSoundPool.Capacity];
        var count = pool.CopyRemoteOrigins(volley[0].Tick, origins);
        var shotsPerPlayer = volley.Length / (counts.Length + 1);
        // Each remote ship has one unique launch point and one unique impact point per volley.
        for (var i = 0; i < counts.Length; i++)
        {
            ref readonly var shot = ref volley[(i + 1) * shotsPerPlayer];
            if (origins[..count].Contains(impact ? shot.Endpoint : shot.Origin)) counts[i]++;
        }
    }

    internal string Finish()
    {
        if (_recorder != null)
        {
            _recorder.SetRecordingActive(false);
            using var clip = _recorder.GetRecording();
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.Stereo, Is.True);
            Assert.That(clip.GetLength(), Is.Positive);
            Assert.That(clip.SaveToWav(_path!), Is.EqualTo(Error.Ok));
        }
        return $"\nAudio comparison {mode}, distinct remote origins still playing after the volley draw, by remote shooter" +
            $"\nWeapons {Coverage(_shots)}\nImpacts {Coverage(_hits)}";
    }

    public void Dispose()
    {
        if (_recorder == null) return;
        if (_recorder.IsRecordingActive()) _recorder.SetRecordingActive(false);
        AudioServer.RemoveBusEffect(_master, _effect);
        _recorder.Dispose();
    }

    private string Coverage(int[] counts)
    {
        var total = 0;
        foreach (var count in counts) total += count;
        return $"{total}/{counts.Length * _volleys} ({string.Join(", ", counts)} of {_volleys} volleys each)";
    }
}
