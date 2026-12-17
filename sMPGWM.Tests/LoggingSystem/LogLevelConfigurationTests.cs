using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;

namespace sMPGWM.Tests.LoggingSystem;

[TestFixture, Category("Godot"), NonParallelizable]
public sealed class LogLevelConfigurationTests
{
    private Variant _original;
    private LogLevel _originalLevel;

    [SetUp]
    public void SetUp()
    {
        _original = ConfigLoader.Instance.GetValue("general", "log_level_value");
        _originalLevel = LogManager.Instance.MinLogLevel;
    }

    [TearDown]
    public void TearDown()
    {
        ConfigLoader.Instance.SetValue("general", "log_level_value", _original);
        _original.Dispose();
        LogManager.Instance.MinLogLevel = _originalLevel;
    }

    [Test]
    public void ChangingLogLevelUpdatesFilteringWithoutAffectingMultiplayerCompatibility()
    {
        var loader = ConfigLoader.Instance;
        var before = ChecksumGenerator.Compute(loader.CaptureValues());
        foreach (var expected in new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Info, LogLevel.Warning, LogLevel.Error })
        {
            var name = expected == LogLevel.Info ? " info " : expected.ToString();
            loader.SetValue("general", "log_level_value", name);
            loader.ApplyLogLevel();
            Assert.That(LogManager.Instance.MinLogLevel, Is.EqualTo(expected), name);
            Assert.That(LogManager.IsLevelEnabled(LogLevel.Error, "ConfigTest"), Is.True, name);
            Assert.That(ChecksumGenerator.Compute(loader.CaptureValues()), Is.EqualTo(before), name);
        }
    }

    [Test]
    public void InvalidNamesAndNumericValuesLeaveTheCurrentLevelIntact()
    {
        var loader = ConfigLoader.Instance;
        foreach (var name in new[] { "", "Verbose", "1", "17", "Debug, Info" })
        {
            loader.SetValue("general", "log_level_value", name);
            Assert.Throws<InvalidOperationException>(() => loader.ApplyLogLevel(), name);
            Assert.That(LogManager.Instance.MinLogLevel, Is.EqualTo(_originalLevel), name);
        }
        loader.SetValue("general", "log_level_value", 2);
        Assert.Throws<InvalidOperationException>(() => loader.ApplyLogLevel());
        Assert.That(LogManager.Instance.MinLogLevel, Is.EqualTo(_originalLevel));
    }
}
