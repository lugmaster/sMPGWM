using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EquipmentSystem;

public sealed class SensorEquipmentTests
{
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    [TestCase(-1)]
    public void SensorRangeMustRemainFiniteAndNonnegativeWhenCopied(double range)
    {
        var radar = new RadarScannerItemDefinition("radar_scanner", "Radar", "radar_scanner", "", false, 1, null!)
            { Mass = 1, Range = 0, EnergyConsumption = 25 };
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = radar with { Range = range });
    }
}
