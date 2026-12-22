using Godot;
using sMPGWM.Scripts.AudioSystem;

namespace sMPGWM.Scripts.VfxSystem;

public struct SoundPoolMetrics(int capacity)
{
    public int Capacity { get; } = capacity;
    public int HighWater { get; internal set; }
    public long Culled { get; internal set; }
    public long Preempted { get; internal set; }
    public long Combined { get; internal set; }
    public long LocalStarted { get; internal set; }
    public long Dropped { get; private set; }
    public long WeaponsDropped { get; private set; }
    public long ImpactsDropped { get; private set; }
    public long ExplosionsDropped { get; private set; }
    public long AbilitiesDropped { get; private set; }

    internal void RecordDrop(StringName bus)
    {
        Dropped++;
        if (bus == AudioSettings.WeaponsBus) WeaponsDropped++;
        else if (bus == AudioSettings.ImpactsBus || bus == AudioSettings.TargetHitsBus) ImpactsDropped++;
        else if (bus == AudioSettings.ExplosionsBus) ExplosionsDropped++;
        else if (bus == AudioSettings.AbilitiesBus) AbilitiesDropped++;
    }
}
