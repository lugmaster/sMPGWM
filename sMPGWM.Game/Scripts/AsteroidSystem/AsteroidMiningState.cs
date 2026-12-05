using System;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidMiningState
{
    public AsteroidMiningSnapshot Snapshot { get; private set; }

    public AsteroidMiningState(long id, double hardness, int resources)
        : this(new(id, hardness, hardness, resources, 0, 0, true, 1, 1, -1)) { }

    public AsteroidMiningState(AsteroidMiningSnapshot snapshot)
    {
        if (!IsValid(snapshot)) throw new ArgumentException("Invalid asteroid mining state.");
        Snapshot = snapshot;
    }

    public static bool IsValid(AsteroidMiningSnapshot s) => s.Id > 0 && s.Id < long.MaxValue &&
        double.IsFinite(s.InitialHardness) && s.InitialHardness > 0 && double.IsFinite(s.CurrentHardness) &&
        s.CurrentHardness >= 0 && s.CurrentHardness <= s.InitialHardness && s.InitialResourceAmount >= 0 &&
        s.ProcessedThreshold is >= 0 and <= 10 && s.YieldRemainder is >= 0 and < 5500 &&
        s.Generation > 0 && s.Generation < long.MaxValue && s.Revision > 0 && s.Revision < long.MaxValue &&
        (s.Active ? s.CurrentHardness > 0 && s.DepletionTick == -1 && s.ProcessedThreshold < 10 :
            s.CurrentHardness == 0 && s.ProcessedThreshold == 10 && s.DepletionTick >= 0) &&
        s.ProcessedThreshold == CrossedThresholds(s.InitialHardness, s.CurrentHardness);

    private static int CrossedThresholds(double initial, double remaining)
    {
        var count = 0;
        while (count < 10 && remaining <= initial * (9 - count) / 10d) count++;
        return count;
    }

    public bool Mine(double impact, double duration, double efficiency, long tick, Func<int, bool> storeOre)
    {
        var before = Snapshot;
        if (!before.Active || !double.IsFinite(impact) || impact <= 0 || !double.IsFinite(duration) || duration <= 0 ||
            !double.IsFinite(efficiency) || efficiency is < 0 or > 100 || tick < 0)
            return false;
        var hardness = Math.Max(0, before.CurrentHardness - impact * duration);
        var threshold = CrossedThresholds(before.InitialHardness, hardness);
        var remainder = before.YieldRemainder;
        var quantity = 0;
        for (var share = before.ProcessedThreshold + 1; share <= threshold; share++)
        {
            var numerator = remainder + before.InitialResourceAmount * (decimal)share * (decimal)efficiency;
            var released = (int)decimal.Floor(numerator / 5500m);
            quantity = checked(quantity + released);
            remainder = numerator - released * 5500m;
        }
        if (quantity > 0 && !storeOre(quantity)) return false;
        Snapshot = before with { CurrentHardness = hardness, ProcessedThreshold = threshold, YieldRemainder = remainder,
            Active = hardness > 0, Revision = checked(before.Revision + 1),
            DepletionTick = hardness > 0 ? -1 : tick };
        return true;
    }

    public bool Apply(AsteroidMiningSnapshot incoming)
    {
        if (!IsValid(incoming) || incoming.Id != Snapshot.Id || incoming.Generation < Snapshot.Generation ||
            incoming.Generation == Snapshot.Generation && incoming.Revision <= Snapshot.Revision) return false;
        Snapshot = incoming;
        return true;
    }
}
