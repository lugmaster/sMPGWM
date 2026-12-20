using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class DisruptiveExplosionPresentation : Node2D
{
    internal const int PoolNodes = 2 * GameWorld.MaximumOrbs;
    private const float CastDuration = .64f;
    private const int MaxSoundDelayTicks = 12;
    private static readonly StringName Storm = new("storm");
    private readonly Slot[] _slots = new Slot[GameWorld.MaximumOrbs];
    private PreparedDisruptiveExplosion _art = null!;
    private PositionalSoundPool _voices = null!;
    private PreparedSoundEffect _cast = null!, _blast = null!;
    private int _count;
    internal Action? UpdateFrame { get; set; }

    internal void Initialize(VfxAssetProvider assets)
    {
        ProcessPriority = 1;
        ZIndex = 12;
        TextureFilter = TextureFilterEnum.Linear;
        _art = assets.DisruptiveExplosion;
        _voices = new(this, "OrbVoice", AudioSettings.AbilitiesBus);
        var sounds = GameplayDefinitions.Current.SoundEffects;
        _cast = assets.GetSound(sounds.DisruptiveExplosionCast);
        _blast = assets.GetSound(sounds.DisruptiveExplosionBlast);
        for (var i = 0; i < _slots.Length; i++)
        {
            var cloud = _art.CreateCloud();
            var lightning = _art.CreateLightning();
            cloud.Name = "Storm" + i;
            lightning.Name = "Lightning" + i;
            cloud.Hide();
            lightning.Hide();
            AddChild(cloud);
            AddChild(lightning);
            _slots[i] = new(cloud, lightning);
        }
    }

    public override void _Process(double delta)
    {
        UpdateFrame?.Invoke();
        EndFrame();
    }

    internal void UpdateOrb(long instance, Vector2 origin, Vector2 position, double ageTicks, bool baseline = false)
    {
        if (ageTicks < 0 || FindOrAdd(instance) is not { } slot || slot.Radius > 0) return;
        if (!slot.Launched && !baseline && ageTicks <= MaxSoundDelayTicks)
            _voices.Play(_cast, origin);
        slot.Launched = true;
        slot.Origin = origin;
        slot.Position = position;
        slot.Age = (float)(ageTicks * SimulationTiming.DeltaSeconds);
        slot.Cloud.Visible = !baseline && slot.Age < CastDuration;
        if (!slot.Cloud.Visible) return;
        slot.Cloud.GlobalPosition = origin;
        slot.Cloud.Scale = new Vector2(158, 93) * (.66f + .34f * Mathf.SmoothStep(0, .14f, slot.Age));
        slot.Cloud.SetInstanceShaderParameter(Storm, new Vector3(slot.Age, 0, slot.Phase));
    }

    internal void Detonate(long instance, Vector2 position, float radius, double ageTicks)
    {
        if (ageTicks < 0 || ageTicks >= SimulationTiming.StepsPerSecond || FindOrAdd(instance) is not { } slot) return;
        slot.Position = position;
        slot.Age = (float)(ageTicks * SimulationTiming.DeltaSeconds);
        if (slot.Radius == 0)
        {
            slot.Radius = radius;
            slot.Cloud.Show();
            slot.Cloud.GlobalPosition = position;
            slot.Cloud.Scale = Vector2.One * (radius * 2.4f);
            slot.Lightning.GlobalPosition = position;
            slot.Lightning.Scale = Vector2.One * (radius / PreparedDisruptiveExplosion.ParticleRadius);
            slot.Lightning.Show();
            slot.Lightning.Restart();
            if (ageTicks >= 1) slot.Lightning.RequestParticlesProcess(slot.Age);
            if (ageTicks <= MaxSoundDelayTicks)
                _voices.Play(_blast, position, bus: AudioSettings.ExplosionsBus);
        }
        slot.Cloud.SetInstanceShaderParameter(Storm, new Vector3(slot.Age, 1, slot.Phase));
    }

    private Slot? FindOrAdd(long instance)
    {
        for (var i = 0; i < _count; i++)
        {
            if (_slots[i].Instance != instance) continue;
            _slots[i].Seen = true;
            return _slots[i];
        }
        if (_count == _slots.Length) return null;
        var slot = _slots[_count++];
        slot.Instance = instance;
        slot.Phase = (instance % 257) * 2.399963f;
        slot.Seen = true;
        slot.Launched = false;
        slot.Radius = 0;
        return slot;
    }

    private void EndFrame()
    {
        if (_count == 0) return;
        for (var i = _count - 1; i >= 0; i--)
        {
            var slot = _slots[i];
            if (slot.Seen) slot.Seen = false;
            else
            {
                slot.Cloud.Hide();
                slot.Lightning.Hide();
                slot.Lightning.Emitting = false;
                _slots[i] = _slots[--_count];
                _slots[_count] = slot;
            }
        }
        QueueRedraw();
    }

    internal void Clear()
    {
        for (var i = 0; i < _count; i++) _slots[i].Seen = false;
        EndFrame();
        _voices?.Clear();
    }

    public override void _ExitTree()
    {
        UpdateFrame = null;
        Clear();
    }

    public override void _Draw()
    {
        for (var i = 0; i < _count; i++)
        {
            var slot = _slots[i];
            if (slot.Radius > 0) DrawBlast(ToLocal(slot.Position), slot.Radius, slot.Age, slot.Phase);
            else
            {
                if (slot.Cloud.Visible) DrawCast(ToLocal(slot.Origin), slot.Age, slot.Phase);
                DrawOrb(ToLocal(slot.Position), slot.Age, slot.Phase);
            }
        }
    }

    private void DrawCast(Vector2 center, float age, float phase)
    {
        var fade = 1 - Mathf.SmoothStep(.13f, CastDuration, age);
        DrawFrame(_art.Burst, 1 + (int)(age * 39), center, phase, new(110, 82), new(.25f, .48f, 1, fade));
        for (var i = 0; i < 3; i++)
        {
            var offset = new Vector2((i - 1) * 29, 8 * MathF.Sin(phase + i + age * 11));
            DrawPulse(center + offset, age, phase + i * 2, 88, fade);
        }
    }

    private void DrawOrb(Vector2 center, float age, float phase)
    {
        var frame = (int)(age * 36) % PreparedDisruptiveExplosion.OrbFrames;
        var size = 56 + 3 * MathF.Sin(age * 11 + phase);
        DrawFrame(_art.Orb, frame, center, -.9f * age, Vector2.One * size, new(.24f, .76f, 1));
        DrawFrame(_art.Orb, frame, center, 1.5f * age, Vector2.One * (size * .72f), new(.82f, .96f, 1));
        for (var i = 0; i < 3; i++)
        {
            var angle = phase + age * 5 + i * Mathf.Tau / 3;
            var offset = Vector2.FromAngle(angle) * (26 + 3 * MathF.Cos(age * 8 + i));
            DrawPulse(center + offset, age, angle, 48, 1);
        }
    }

    private void DrawBlast(Vector2 center, float radius, float age, float phase)
    {
        if (age >= .74f) return;
        var fade = 1 - Mathf.SmoothStep(.2f, .74f, age);
        DrawFrame(_art.Burst, 1 + (int)(age * 39), center, phase, Vector2.One * (radius * 1.48f),
            new(.16f, .37f, 1, fade * .78f));
        DrawFrame(_art.Burst, 1 + (int)(age * 29), center, phase + 1.18f, Vector2.One * radius,
            new(.38f, .49f, 1, fade * .83f));
        var reach = radius * (1 - MathF.Pow(MathF.Max(0, 1 - age / .24f), 3));
        for (var i = 0; i < 12; i++)
        {
            var angle = phase + i * Mathf.Tau / 12;
            DrawPulse(center + Vector2.FromAngle(angle) * reach, age, angle, radius * .62f, fade);
        }
    }

    private void DrawPulse(Vector2 center, float age, float angle, float size, float fade)
    {
        var frame = (int)(age * 34 + angle * 3) % PreparedDisruptiveExplosion.PulseFrames;
        DrawFrame(_art.Pulse, frame, center, angle, Vector2.One * size, new(1, 1, 1, fade));
    }

    private void DrawFrame(Texture2D sheet, int frame, Vector2 center, float angle, Vector2 size, Color tint)
    {
        var side = sheet.GetHeight();
        DrawSetTransform(center, angle);
        DrawTextureRectRegion(sheet, new(-size * .5f, size), new(frame * side, 0, side, side), tint);
    }

    private sealed class Slot(MeshInstance2D cloud, GpuParticles2D lightning)
    {
        internal readonly MeshInstance2D Cloud = cloud;
        internal readonly GpuParticles2D Lightning = lightning;
        internal long Instance;
        internal bool Seen, Launched;
        internal Vector2 Origin, Position;
        internal float Age, Radius, Phase;
    }
}
