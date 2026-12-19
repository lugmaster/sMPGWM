using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class KitEffectPool
{
    internal const int Capacity = 64;
    private readonly (GpuParticles2D Particles, ShipController? Ship, long Tick, long Sequence, bool Local)[] _slots =
        new (GpuParticles2D, ShipController?, long, long, bool)[Capacity];
    private readonly PositionalSoundPool _voices;
    private readonly PreparedSoundEffect _sound;
    private int _count, _highWater;
    private long _dropped;
    internal EffectPoolMetrics Metrics => new(Capacity, _count, _highWater, _dropped);

    internal KitEffectPool(Node parent, VfxAssetProvider assets)
    {
        _voices = new(parent, "KitVoice", AudioSettings.AbilitiesBus);
        _sound = assets.GetSound(GameplayDefinitions.Current.SoundEffects.Kits).CreateSequence();
        for (var i = 0; i < Capacity; i++)
        {
            var particles = assets.KitParticles.CreateEmitter();
            particles.Name = "KitParticles" + i;
            particles.Hide();
            parent.AddChild(particles);
            _slots[i].Particles = particles;
        }
    }

    internal void Enqueue(in AcceptedConsumableUse use, ShipController ship, Color tint, bool local)
    {
        for (var i = 0; i < _count; i++)
            if (_slots[i].Sequence == use.Sequence) return;
        if (_count == Capacity) { _dropped++; return; }
        ref var slot = ref _slots[_count++];
        slot = (slot.Particles, ship, use.Tick, use.Sequence, local);
        slot.Particles.SelfModulate = tint;
        slot.Particles.Scale = Vector2.One * ShipPreparation.Get(ship.Definition.Presentation).KitScale;
        _highWater = Math.Max(_highWater, _count);
    }

    internal void Advance(double localTick, double remoteTick, ShipRuntime? observer)
    {
        for (var i = 0; i < _count;)
        {
            ref readonly var slot = ref _slots[i];
            var tick = slot.Local ? localTick : remoteTick;
            var age = tick - slot.Tick;
            if (age < 0) { i++; continue; }
            var ship = slot.Ship!;
            if (age >= PreparedKitParticles.DurationTicks || !ConsumablePresentationController.VisibleTo(ship, observer) ||
                !ship.ShipRuntime.IsAlive)
            {
                Release(i);
                continue;
            }

            var particles = slot.Particles;
            particles.GlobalPosition = ship.DisplayedPosition;
            if (!particles.Visible)
            {
                particles.Show();
                particles.Restart();
                if (age >= 1) particles.RequestParticlesProcess((float)(age * SimulationTiming.DeltaSeconds));
                _voices.Play(_sound, ship.DisplayedPosition, tick);
            }
            i++;
        }
    }

    private void Release(int index)
    {
        var particles = _slots[index].Particles;
        particles.Emitting = false;
        particles.Hide();
        _slots[index] = _slots[--_count];
        _slots[_count] = (particles, null, 0, 0, false);
    }

    internal void Clear()
    {
        while (_count > 0) Release(_count - 1);
        _voices.Clear();
    }
}
