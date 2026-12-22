using Godot;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WeaponCrosshairConfigTests
{
    private const string Key = "min_crosshair_range_fraction";

    [Test]
    public void LocalMinimumDefaultsToThirtyPercentAndDoesNotAffectMultiplayerCompatibility()
    {
        var loader = ConfigLoader.Instance;
        using var previous = loader.GetValue("ranges", Key);
        using var shipped = loader.GetDefaultValue("ranges", Key);
        Assert.That(shipped.AsSingle(), Is.EqualTo(.30f));
        var checksum = GameConfig.ConfigDataChecksum;
        try
        {
            loader.SetValue("ranges", Key, .625);
            GameConfig.Load();
            Assert.That(GameConfig.MinCrosshairRangeFraction, Is.EqualTo(.625f));
            Assert.That(GameConfig.ConfigDataChecksum, Is.EqualTo(checksum));
        }
        finally
        {
            loader.SetValue("ranges", Key, previous);
            GameConfig.Load();
        }
    }

    [Test]
    public void CrosshairMinimumAcceptsBothLimitsAndRejectsInvalidValues()
    {
        var loader = ConfigLoader.Instance;
        using var previous = loader.GetValue("ranges", Key);
        try
        {
            loader.SetValue("ranges", Key, 0);
            Assert.That(GameConfig.ReadMinCrosshairRangeFraction(), Is.Zero);
            loader.SetValue("ranges", Key, 1);
            Assert.That(GameConfig.ReadMinCrosshairRangeFraction(), Is.EqualTo(1f));
            foreach (var invalid in new Variant[] { -.001, 1.001, double.NaN, double.PositiveInfinity, "0.3", true })
            {
                loader.SetValue("ranges", Key, invalid);
                Assert.That(() => GameConfig.ReadMinCrosshairRangeFraction(),
                    Throws.InvalidOperationException.With.Message.Contains(Key));
            }
        }
        finally { loader.SetValue("ranges", Key, previous); }
    }
}
