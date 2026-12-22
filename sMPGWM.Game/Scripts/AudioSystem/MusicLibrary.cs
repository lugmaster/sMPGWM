using System;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AudioSystem;

internal static class MusicLibrary
{
    internal static readonly CatalogueSource Source = new("music.yml", "music.schema.yml", "Music", UserDirectory: "");

    internal static AudioStreamInteractive Load()
    {
        var document = FileLoader.LoadYamlBounded(Source.UserPath, Source.DefaultPath, Source.SchemaPath, 65536);
        var categories = Enum.GetValues<MusicCategory>();
        var music = new AudioStreamInteractive { ClipCount = categories.Length, InitialClip = (int)MusicCategory.Intro };
        foreach (var category in categories)
        {
            var name = category.ToString();
            var paths = (JArray)document[Source.RootKey]![name]!;
            var playlist = new AudioStreamPlaylist { StreamCount = paths.Count, Shuffle = true, Loop = true };
            for (var i = 0; i < paths.Count; i++)
            {
                var path = (string)paths[i]!;
                var track = path.StartsWith("user://", StringComparison.Ordinal)
                    ? AudioStreamOggVorbis.LoadFromFile(path)
                    : ResourceLoader.Load<AudioStreamOggVorbis>(path);
                if (track == null || track.GetLength() <= 0 || track.Loop)
                    throw new InvalidOperationException($"{Source.UserPath}: {name}[{i}] requires a non-looping Ogg Vorbis track at {path}.");
                playlist.SetListStream(i, ApplyTrim(track, AudioSettings.GetMusicTrimDb(path)));
            }
            music.SetClipName((int)category, name);
            music.SetClipStream((int)category, playlist);
        }
        const int any = (int)AudioStreamInteractive.ClipAny;
        music.AddTransition(any, any,
            AudioStreamInteractive.TransitionFromTime.Immediate, AudioStreamInteractive.TransitionToTime.Start,
            AudioStreamInteractive.FadeMode.Cross, 1.5f);
        return music;
    }

    private static AudioStream ApplyTrim(AudioStream track, float trimDb)
    {
        if (trimDb == 0) return track;
        // A synchronized stream gives each playlist entry its own gain during crossfades.
        var stream = new AudioStreamSynchronized { StreamCount = 1 };
        stream.SetSyncStream(0, track);
        stream.SetSyncStreamVolume(0, trimDb);
        return stream;
    }
}
