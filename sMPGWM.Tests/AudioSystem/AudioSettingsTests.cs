using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Tests.AudioSystem;

[Category("Godot")]
public sealed class AudioSettingsTests
{
    [TestCase("Engines", 3, 0f)]
    [TestCase("Weapons", 5, 1.5f)]
    [TestCase("Explosions", 3, 2f)]
    [TestCase("Impacts", 6, 1.5f)]
    [TestCase("TargetHits", 6, 6.5f)]
    [TestCase("Abilities", 4, 3.5f)]
    public void EffectBusSendsEqualizedAudioToSound(string name, int boostedBand, float gainDb)
    {
        var bus = AudioServer.GetBusIndex(name);
        Assert.That(bus, Is.GreaterThan(AudioServer.GetBusIndex("Sound")));
        Assert.That(AudioServer.GetBusSend(bus).ToString(), Is.EqualTo("Sound"));
        Assert.That(AudioServer.GetBusVolumeDb(bus), Is.EqualTo(gainDb).Within(.001f));
        Assert.That(AudioServer.IsBusBypassingEffects(bus), Is.False);
        Assert.That(AudioServer.IsBusEffectEnabled(bus, 0), Is.True);
        var eq = (AudioEffectEQ10)AudioServer.GetBusEffect(bus, 0);
        Assert.That(eq.GetBandGainDb(0), Is.Negative);
        Assert.That(eq.GetBandGainDb(boostedBand), Is.Positive);
    }

    [Test]
    public void CombatBusesCompressSeparatelyAndMasterLimitsPeaks()
    {
        Assert.That(AudioServer.BusCount, Is.EqualTo(9));
        foreach (var name in new[] { "Weapons", "Impacts", "TargetHits" })
        {
            var bus = AudioServer.GetBusIndex(name);
            Assert.That(AudioServer.IsBusEffectEnabled(bus, 1), Is.True, name);
            var compressor = (AudioEffectCompressor)AudioServer.GetBusEffect(bus, 1);
            Assert.That(compressor.Sidechain.ToString(), Is.Empty, name);
            Assert.That(compressor.Threshold, Is.Negative, name);
            Assert.That(compressor.Ratio, Is.GreaterThan(1f).And.LessThanOrEqualTo(3f), name);
        }
        Assert.That(AudioServer.GetBusEffectCount(AudioServer.GetBusIndex("Sound")), Is.Zero);
        Assert.That(AudioServer.IsBusEffectEnabled(0, 0), Is.True);
        var limiter = (AudioEffectHardLimiter)AudioServer.GetBusEffect(0, 0);
        Assert.That(limiter.CeilingDb, Is.Negative);
        Assert.That(limiter.PreGainDb, Is.Zero);
    }

    [Test]
    public void SavedMixReloadsWithoutChangingMultiplayerCompatibility()
    {
        var path = ProjectSettings.GlobalizePath(FilePaths.SystemConfigPath);
        var original = File.ReadAllText(path);
        var saved = AudioSettings.Current;
        var defaults = AudioSettings.Defaults;
        var config = ConfigLoader.Instance;
        try
        {
            using var system = new ConfigFile();
            Assert.That(system.Load(FilePaths.SystemConfigPath), Is.EqualTo(Error.Ok));
            system.SetValue("config", "reload_config_on_start", false);
            Assert.That(system.Save(FilePaths.SystemConfigPath), Is.EqualTo(Error.Ok));
            var checksum = GameConfig.ConfigDataChecksum;
            var draft = new AudioVolumes(0, 40, 93);
            config.SetValue("config", "reload_config_on_start", false);
            config.SetValue("audio", "engine_gain_db", 3);
            config.SetValue("audio", "player_engine_trim_db", 1.5);
            config.SetValue("audio", "item_pickup_gain_db", 4.5);
            config.SetValue("audio", "weapon_gain_db", -12);
            using var fire = new Godot.Collections.Dictionary { ["smg_standard"] = -4.5 };
            using var impact = new Godot.Collections.Dictionary { ["smg_standard"] = 1 };
            config.SetValue("audio", "weapon_fire_trim_db", fire);
            config.SetValue("audio", "weapon_impact_trim_db", impact);
            Assert.That(AudioSettings.Save(draft), Is.EqualTo(Error.Ok));
            Assert.That(config.Load().error, Is.EqualTo(Error.Ok));
            GameConfig.Load();
            Assert.That(GameConfig.ReloadConfigOnStart, Is.False);
            Assert.That(AudioSettings.Current, Is.EqualTo(draft));
            Assert.That(AudioSettings.Defaults, Is.EqualTo(defaults));
            Assert.That(AudioSettings.EngineGainDb, Is.EqualTo(3));
            Assert.That(AudioSettings.PlayerEngineTrimDb, Is.EqualTo(1.5f));
            Assert.That(AudioSettings.ItemPickupGainDb, Is.EqualTo(4.5f));
            Assert.That(AudioSettings.GetWeaponGainsDb("laser_standard"), Is.EqualTo((-12f, -12f)));
            Assert.That(AudioSettings.GetWeaponGainsDb("smg_standard"), Is.EqualTo((-16.5f, -11f)));
            Assert.That(AudioServer.IsBusMute(0), Is.True);
            Assert.That(AudioServer.GetBusSend(AudioServer.GetBusIndex("Music")).ToString(), Is.EqualTo("Master"));
            Assert.That(AudioServer.GetBusSend(AudioServer.GetBusIndex("Sound")).ToString(), Is.EqualTo("Master"));
            Assert.That(GameConfig.ConfigDataChecksum, Is.EqualTo(checksum));
        }
        finally
        {
            File.WriteAllText(path, original);
            Assert.That(config.Load().error, Is.EqualTo(Error.Ok));
            GameConfig.Load();
            Assert.That(AudioSettings.Save(saved), Is.EqualTo(Error.Ok));
        }
    }

    [Test]
    public void InvalidOrFailedSaveLeavesOriginalMixIntact()
    {
        var saved = AudioSettings.Current;
        Assert.That(AudioSettings.Save(saved with { Master = -1 }), Is.EqualTo(Error.InvalidData));
        using var malformed = saved.Serialize();
        malformed["sound"] = 101;
        Assert.Throws<InvalidOperationException>(() => AudioVolumes.Parse(malformed));
        var path = ProjectSettings.GlobalizePath(FilePaths.UserConfigPath);
        var draft = saved with { Music = saved.Music == 0 ? 100 : 0 };
        AudioSettings.Preview(draft);
        using (var locked = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
            Assert.That(AudioSettings.Save(draft), Is.Not.EqualTo(Error.Ok));
        Assert.That(AudioSettings.Current, Is.EqualTo(saved));
        Assert.That(AudioVolumes.Parse(ConfigLoader.Instance.GetValue("audio", "volumes")), Is.EqualTo(saved));
        Assert.That(AudioServer.IsBusMute(AudioServer.GetBusIndex("Music")), Is.EqualTo(saved.Music == 0));
    }
}
