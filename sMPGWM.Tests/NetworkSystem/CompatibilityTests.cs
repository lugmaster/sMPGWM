using System.Reflection;
using System.Text.Json;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public class CompatibilityTests
{
    [Test]
    [NonParallelizable]
    public void CaptureRequiresExplicitDefinitionPreparation()
    {
        var preparedData = typeof(GameplayDefinitions).GetField("Data", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = preparedData.GetValue(null);
        try
        {
            preparedData.SetValue(null, null);
            Assert.Throws<InvalidOperationException>(() => Compatibility.Capture());
            Assert.That(GameConfig.GameDataChecksum, Is.Empty);
            Assert.That(preparedData.GetValue(null), Is.Null);
        }
        finally
        {
            preparedData.SetValue(null, previous);
        }
    }

    [Test]
    public void OnlyValidDevelopmentBuildIdsMayDifferBetweenPeers()
    {
        var local = new Dictionary<string, string>
        {
            ["development"] = "true", ["build"] = Guid.NewGuid().ToString("N"),
            ["handshake"] = "3", ["protocol"] = "41", ["version"] = "1",
            ["config"] = "config", ["data"] = "data", ["mode"] = "game", ["game_id"] = "local"
        };
        var remote = new Dictionary<string, string>(local);
        bool Matches() => Compatibility.Matches(local, key => remote[key]);

        Assert.That(Matches(), Is.True);
        foreach (var field in local.Keys)
        {
            remote[field] = "different";
            Assert.That(Matches(), Is.False, field);
            remote[field] = local[field];
        }

        remote["build"] = Guid.NewGuid().ToString("N");
        Assert.That(Matches(), Is.True);
        local["development"] = remote["development"] = "false";
        Assert.That(Matches(), Is.False);
    }

    [Test]
    public void HashIsOrderedAndNormalizesLineEndings()
    {
        var a = new Dictionary<string, string> { ["a"] = "hello\r\n", ["b"] = "world" };
        var b = new Dictionary<string, string> { ["b"] = "world", ["a"] = "hello\n" };
        Assert.That(ChecksumGenerator.Compute(a), Is.EqualTo(ChecksumGenerator.Compute(b)));
        b["a"] = "changed";
        Assert.That(ChecksumGenerator.Compute(a), Is.Not.EqualTo(ChecksumGenerator.Compute(b)));
    }

    [Test]
    public void MalformedAuthenticationIsRejected()
    {
        Assert.That(Compatibility.Accept(new byte[8193]), Is.False);
        Assert.That(Compatibility.Accept("invalid"u8.ToArray()), Is.False);
        Assert.That(Compatibility.Accept("{}"u8.ToArray()), Is.False);
        Assert.That(Compatibility.Accept("[]"u8.ToArray()), Is.False);
        Assert.That(Compatibility.Accept("[1,2,3,4,5,6,7,8,9]"u8.ToArray()), Is.False);
        Assert.That(Compatibility.Accept("[null,null,null,null,null,null,null,null,null]"u8.ToArray()), Is.False);
    }

    [Test, Category("Godot")]
    [NonParallelizable]
    public void CameraSettingsAndShieldPaddingAreLocalAndWeaponDelayStillAffectsCompatibility()
    {
        var loader = ConfigLoader.Instance;
        using var minZoom = loader.GetValue("camera", "min_zoom");
        using var defaultZoom = loader.GetValue("camera", "default_zoom");
        using var maxZoom = loader.GetValue("camera", "max_zoom");
        using var lookAhead = loader.GetValue("camera", "vertical_look_ahead_percent");
        using var smoothing = loader.GetValue("camera", "vertical_look_ahead_smoothing_seconds");
        using var padding = loader.GetValue("shield", "outline_padding_px");
        using var delay = loader.GetValue("weapons", "idle_reload_delay_ms");
        var before = ChecksumGenerator.Compute(loader.CaptureValues());
        try
        {
            loader.SetValue("camera", "min_zoom", minZoom.AsSingle() * .5f);
            loader.SetValue("camera", "default_zoom", defaultZoom.AsSingle() * .75f);
            loader.SetValue("camera", "max_zoom", maxZoom.AsSingle() * 2);
            loader.SetValue("camera", "vertical_look_ahead_percent", lookAhead.AsDouble() == 50 ? 58 : 50);
            loader.SetValue("camera", "vertical_look_ahead_smoothing_seconds", smoothing.AsDouble() == 0 ? .28 : 0);
            loader.SetValue("shield", "outline_padding_px", padding.AsInt32() == 0 ? 1 : 0);
            Assert.That(ChecksumGenerator.Compute(loader.CaptureValues()), Is.EqualTo(before));
            loader.SetValue("weapons", "idle_reload_delay_ms", delay.AsDouble() == 1000 ? 2000 : 1000);
            Assert.That(ChecksumGenerator.Compute(loader.CaptureValues()), Is.Not.EqualTo(before));
        }
        finally
        {
            loader.SetValue("camera", "min_zoom", minZoom);
            loader.SetValue("camera", "default_zoom", defaultZoom);
            loader.SetValue("camera", "max_zoom", maxZoom);
            loader.SetValue("camera", "vertical_look_ahead_percent", lookAhead);
            loader.SetValue("camera", "vertical_look_ahead_smoothing_seconds", smoothing);
            loader.SetValue("shield", "outline_padding_px", padding);
            loader.SetValue("weapons", "idle_reload_delay_ms", delay);
        }
    }

    [Test, Category("Godot")]
    public void AuthenticationUsesPositionalScalarsAndRejectsOldProtocol()
    {
        GameConfig.EnsureCompatibilityData();
        var payload = Compatibility.Payload();
        using var document = JsonDocument.Parse(payload);
        Assert.That(document.RootElement.ValueKind, Is.EqualTo(JsonValueKind.Array));
        Assert.That(document.RootElement.GetArrayLength(), Is.EqualTo(9));
        foreach (var value in document.RootElement.EnumerateArray())
            Assert.That(value.ValueKind, Is.EqualTo(JsonValueKind.String));
        Assert.That(Compatibility.Accept(payload), Is.True);
        var fields = JsonSerializer.Deserialize<string[]>(payload)!;
        Assert.That(fields[1], Is.EqualTo("41"));
        fields[1] = "40";
        Assert.That(Compatibility.Accept(JsonSerializer.SerializeToUtf8Bytes(fields)), Is.False);
        Assert.That(Compatibility.Accept(JsonSerializer.SerializeToUtf8Bytes(Compatibility.Capture())), Is.False);
        Assert.That(Compatibility.Accept(JsonSerializer.SerializeToUtf8Bytes(fields[..8])), Is.False);
    }
}
