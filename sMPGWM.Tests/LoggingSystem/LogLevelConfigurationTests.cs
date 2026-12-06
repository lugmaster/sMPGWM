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

    [TestCase("Trace", LogLevel.Trace)]
    [TestCase("Debug", LogLevel.Debug)]
    [TestCase("Info", LogLevel.Info)]
    [TestCase("Warning", LogLevel.Warning)]
    [TestCase("Error", LogLevel.Error)]
    [TestCase(" info ", LogLevel.Info)]
    public void ConfigOverridesAddonMinimum(string name, LogLevel expected)
    {
        ConfigLoader.Instance.SetValue("general", "log_level_value", name);
        ConfigLoader.Instance.ApplyLogLevel();
        Assert.That(LogManager.Instance.MinLogLevel, Is.EqualTo(expected));
        Assert.That(LogManager.IsLevelEnabled(LogLevel.Error, "ConfigTest"), Is.True);
    }

    [TestCase("")]
    [TestCase("Verbose")]
    [TestCase("1")]
    [TestCase("17")]
    [TestCase("Debug, Info")]
    public void InvalidNamesFailWithoutChangingLevel(string name)
    {
        ConfigLoader.Instance.SetValue("general", "log_level_value", name);
        Assert.Throws<InvalidOperationException>(() => ConfigLoader.Instance.ApplyLogLevel());
        Assert.That(LogManager.Instance.MinLogLevel, Is.EqualTo(_originalLevel));
    }

    [Test]
    public void NumericConfigValuesAreRejected()
    {
        ConfigLoader.Instance.SetValue("general", "log_level_value", 2);
        Assert.Throws<InvalidOperationException>(() => ConfigLoader.Instance.ApplyLogLevel());
    }

    [Test]
    public void VerbosityDoesNotChangeMultiplayerCompatibility()
    {
        var loader = ConfigLoader.Instance;
        var before = ChecksumGenerator.Compute(loader.CaptureValues());
        foreach (var level in new[] { "Trace", "Debug", "Info", "Warning", "Error" })
        {
            loader.SetValue("general", "log_level_value", level);
            Assert.That(ChecksumGenerator.Compute(loader.CaptureValues()), Is.EqualTo(before));
        }
    }
}
