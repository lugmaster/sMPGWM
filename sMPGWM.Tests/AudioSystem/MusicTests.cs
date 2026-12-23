using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.AudioSystem;

[Category("Godot")]
public sealed class MusicTests
{
    [Test]
    public void SessionCrossfadesFromIntroToPeacefulAndRespondsToConfirmedFire()
    {
        using var context = new TestSessionContext();
        var network = context.GameSession.NetworkManager;
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var observer = world.LocalParticipant!.ControlledShip!;
        var enemy = world.Entities[world.ApproveSpawn(2, PlayerStartupData.Create()).EntityId];
        enemy.ShipRuntime.SetFaction(2);
        enemy.GlobalPosition = observer.GlobalPosition + Vector2.Right * 100;
        var sync = network.SynchronizationCoordinator!;
        sync.Activate();
        var music = new MusicPlayer();
        world.AddChild(music);
        try
        {
            var player = music.GetNode<AudioStreamPlayer>("Music");
            Assert.That(player.Bus.ToString(), Is.EqualTo("Music"));
            Assert.That(player.VolumeLinear, Is.EqualTo(0.15f).Within(0.00001f));
            Assert.That(player.Playing, Is.True);
            var stream = (AudioStreamInteractive)player.Stream;
            const int any = (int)AudioStreamInteractive.ClipAny;
            Assert.That(stream.GetTransitionFadeMode(any, any), Is.EqualTo(AudioStreamInteractive.FadeMode.Cross));
            using var trims = ConfigLoader.Instance.GetDefaultValue("audio", "music_track_trim_db").AsGodotDictionary();
            var tracks = new HashSet<string>(StringComparer.Ordinal);
            // Integrated LUFS measured at 0.15 gain before each track's trim, in music.yml order.
            AssertPlaylist(MusicCategory.Intro, -30.95f);
            AssertPlaylist(MusicCategory.Peaceful, -33.82f, -29.76f, -30.68f);
            AssertPlaylist(MusicCategory.Combat, -29.33f, -32.84f);
            foreach (var (path, _) in trims)
                Assert.That(tracks, Does.Contain(path.AsString()), "Trim has no bundled track");
            var playback = (AudioStreamPlaybackInteractive)player.GetStreamPlayback();
            AssertPlaying(MusicCategory.Intro);
            music.SetSession(network);
            music._Process(.2);
            AssertPlaying(MusicCategory.Peaceful);
            network.StageShot(new(sync.Session, sync.CompletedTick, 123, network.GetNetworkEntityIndex(observer.EntityId),
                world.LocalParticipant.ControlGeneration, 1, 0, 0, observer.GlobalPosition, enemy.GlobalPosition,
                Vector2.Zero, false, false));
            music._Process(.2);
            AssertPlaying(MusicCategory.Combat);
            music.SetSession(null);
            AssertPlaying(MusicCategory.Intro);
            Assert.That(music.IsProcessing(), Is.False);
            music.SetSession(network);
            music._Process(.2);
            AssertPlaying(MusicCategory.Peaceful);

            void AssertPlaying(MusicCategory category) =>
                Assert.That(() => playback.GetCurrentClipIndex(), Is.EqualTo((int)category).After(1500, 10));

            void AssertPlaylist(MusicCategory category, params float[] untrimmedLufs)
            {
                var playlist = (AudioStreamPlaylist)stream.GetClipStream((int)category);
                Assert.That(playlist.StreamCount, Is.EqualTo(untrimmedLufs.Length));
                Assert.That(playlist.Shuffle && playlist.Loop, Is.True);
                for (var i = 0; i < playlist.StreamCount; i++)
                {
                    var track = playlist.GetListStream(i);
                    var trimDb = 0f;
                    if (track is AudioStreamSynchronized mix)
                    {
                        Assert.That(mix.StreamCount, Is.EqualTo(1));
                        trimDb = mix.GetSyncStreamVolume(0);
                        track = mix.GetSyncStream(0);
                        Assert.That(mix.GetLength(), Is.EqualTo(track.GetLength()));
                    }
                    Assert.That(track.ResourcePath, Does.Contain("/" + category.ToString().ToLowerInvariant() + "/"));
                    tracks.Add(track.ResourcePath);
                    Assert.That(untrimmedLufs[i] + trimDb, Is.EqualTo(-30.95f).Within(0.05f), track.ResourcePath);
                }
            }
        }
        finally { music.Free(); }
    }

    [Test]
    public void NearbyLaunchRequiresVisibleHostileAndReleaseRestartsOnReentry()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var player = world.LocalParticipant!.ControlledShip!;
        player.GlobalPosition = new Vector2(5100, 200);
        var other = world.Entities[world.ApproveSpawn(2, PlayerStartupData.Create()).EntityId];
        other.GlobalPosition = player.GlobalPosition + Vector2.Right * 100;
        var music = new CombatMusic(world);
        var shot = new AcceptedShot { Origin = player.GlobalPosition };
        music.OnShot(shot, player, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Peaceful));
        other.ShipRuntime.SetFaction(2);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Peaceful));
        music.OnShot(shot with { Origin = Vector2.Zero }, null, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Peaceful));
        other.ShipRuntime.AdvanceResources(0);
        other.ShipRuntime.StartCloak("cloak", 1, 40, 360, 1, null);
        Assert.That(other.ShipRuntime.IsCloaked, Is.True);
        music.OnShot(shot, player, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Peaceful));
        other.ShipRuntime.Decloak(2);
        var launch = new ProjectileEvent { Origin = other.GlobalPosition, Kind = ProjectileEventKind.Launch };
        music.OnProjectile(launch with { Kind = ProjectileEventKind.Baseline }, other, 0);
        music.OnProjectile(launch with { Kind = ProjectileEventKind.Impact }, other, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Peaceful));
        music.OnProjectile(launch, other, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Combat));
        Assert.That(music.Advance(10), Is.EqualTo(MusicCategory.Combat));
        other.GlobalPosition = Vector2.Zero;
        Assert.That(music.Advance(4), Is.EqualTo(MusicCategory.Combat));
        other.GlobalPosition = launch.Origin;
        Assert.That(music.Advance(1), Is.EqualTo(MusicCategory.Combat));
        other.ShipRuntime.SetHealthCurrent(0);
        Assert.That(music.Advance(4.4), Is.EqualTo(MusicCategory.Combat));
        Assert.That(music.Advance(.11), Is.EqualTo(MusicCategory.Peaceful));
    }

    [Test]
    public void HostileStationFireCountsUntilTheLocalPlayerIsGone()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1);
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var station = world.SpaceStations[0];
        world.LocalParticipant!.ControlledShip!.GlobalPosition = station.Position + Vector2.Right * 400;
        var music = new CombatMusic(world);
        var turret = new AcceptedShot { Origin = station.Position, Entity = AcceptedShot.TurretEntity, Generation = -station.Id };
        music.OnShot(turret, null, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Combat));
        world.Despawn(1);
        Assert.That(music.Advance(5), Is.EqualTo(MusicCategory.Peaceful));
        music.OnShot(turret, null, 0);
        Assert.That(music.Advance(.1), Is.EqualTo(MusicCategory.Peaceful));
    }

    [Test]
    public void LocalMusicYamlCanUseUnimportedUserTracksAndRejectsTraversal()
    {
        var source = MusicLibrary.Source;
        using var bundled = MusicLibrary.Load();
        var path = ProjectSettings.GlobalizePath(source.UserPath);
        var original = File.ReadAllText(path);
        var reload = GameConfig.ReloadConfigOnStart;
        var customTrack = ProjectSettings.GlobalizePath("user://music/custom.ogg");
        const string intro = "res://assets/audio/music/intro/a_whole_universe_ahead.ogg";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(customTrack)!);
            File.Copy(ProjectSettings.GlobalizePath(intro), customTrack);
            ConfigLoader.Instance.SetValue("config", "reload_config_on_start", false);
            GameConfig.Load();
            File.WriteAllText(path, original.Replace(intro, "user://music/custom.ogg"));
            using var custom = MusicLibrary.Load();
            var playlist = (AudioStreamPlaylist)custom.GetClipStream((int)MusicCategory.Intro);
            Assert.That(playlist.GetListStream(0).ResourcePath, Is.Empty);
            Assert.That(playlist.GetListStream(0).GetLength(), Is.GreaterThan(1));
            File.WriteAllText(path, original.Replace(intro, "user://music/../custom.ogg"));
            Assert.Throws<InvalidOperationException>(() => MusicLibrary.Load());
        }
        finally
        {
            ConfigLoader.Instance.SetValue("config", "reload_config_on_start", reload);
            GameConfig.Load();
            File.WriteAllText(path, original);
            File.Delete(customTrack);
        }
    }
}
