using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class PurgePresentation : Node2D
{
    internal const int Capacity = 32;
    internal const int Frames = 23;
    private const double FramesPerTick = 30d / SimulationTiming.StepsPerSecond;
    private readonly (Sprite2D Sprite, ShipController? Target, long Tick)[] _slots =
        new (Sprite2D, ShipController?, long)[Capacity];
    private NetworkManager _network = null!;
    private PositionalSoundPool _voices = null!;
    private PreparedSoundEffect _cast = null!;
    private int _count;

    internal void Initialize(NetworkManager network)
    {
        ProcessPriority = 1;
        ZIndex = 12;
        TextureFilter = TextureFilterEnum.Nearest;
        SetProcess(false);
        var assets = VfxAssetProvider.Current;
        _cast = assets.GetSound(GameplayDefinitions.Current.SoundEffects.PurgeCast).CreateSequence();
        _voices = new(this, "PurgeVoice", AudioSettings.AbilitiesBus);
        for (var i = 0; i < Capacity; i++)
        {
            var sprite = new Sprite2D { Name = "Sparkle" + i, Texture = assets.PurgeSparkle, Hframes = Frames, Visible = false };
            AddChild(sprite);
            _slots[i].Sprite = sprite;
        }
        _network = network;
        network.PurgeReceived += Enqueue;
        network.ShotPresentationCleared += Clear;
    }

    private void Enqueue(ShipController target, long tick)
    {
        if (_count == Capacity) return;
        ref var slot = ref _slots[_count++];
        slot.Target = target;
        slot.Tick = tick;
        var radius = Mathf.Sqrt(ShipPreparation.Get(target.Definition.Presentation).ColliderRadiusSquared);
        slot.Sprite.Scale = Vector2.One * (3.5f * radius / slot.Sprite.Texture.GetHeight());
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (_network.SynchronizationCoordinator is not { } sync) return;
        var (local, remote) = sync.EffectPresentationTicks;
        Advance(local, remote, _network.GameWorld.LocalParticipant?.ControlledShip?.ShipRuntime);
    }

    internal void Advance(double localTick, double remoteTick, ShipRuntime? observer)
    {
        for (var i = 0; i < _count;)
        {
            ref readonly var slot = ref _slots[i];
            var target = slot.Target!;
            if (!ConsumablePresentationController.VisibleTo(target, observer) || !target.ShipRuntime.IsAlive)
            {
                Release(i);
                continue;
            }
            var now = target.LocallyControlled ? localTick : remoteTick;
            var frame = (now - slot.Tick) * FramesPerTick;
            if (frame < 0) { i++; continue; }
            if (frame >= Frames) { Release(i); continue; }
            var sprite = slot.Sprite;
            sprite.GlobalPosition = target.DisplayedPosition;
            sprite.Frame = (int)frame;
            if (!sprite.Visible)
            {
                sprite.Show();
                _voices.Play(_cast, target.DisplayedPosition, now);
            }
            i++;
        }
        if (_count == 0) SetProcess(false);
    }

    private void Release(int index)
    {
        var sprite = _slots[index].Sprite;
        sprite.Hide();
        _slots[index] = _slots[--_count];
        _slots[_count] = (sprite, null, 0);
    }

    private void Clear(long cutoff)
    {
        while (_count > 0) Release(_count - 1);
        _voices.Clear();
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _network.PurgeReceived -= Enqueue;
        _network.ShotPresentationCleared -= Clear;
        Clear(-1);
    }
}
