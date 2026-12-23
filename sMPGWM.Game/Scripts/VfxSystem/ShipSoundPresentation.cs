using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class ShipSoundPresentation : Node2D
{
    private readonly (object? Source, AudioStreamPlayer2D Voice)[] _loops =
        new (object?, AudioStreamPlayer2D)[PositionalSoundPool.Capacity];
    private int _loopCount;
    private NetworkManager _network = null!;
    private PositionalSoundPool _sounds = null!;
    private PreparedSoundEffect _down = null!;
    private PreparedSoundEffect _recharge = null!;
    private PreparedSoundEffect _up = null!;
    private PreparedSoundEffect _toggle = null!;
    private PreparedSoundEffect _landing = null!;
    private PreparedSoundEffect _takeOff = null!;
    private PreparedSoundEffect _pickup = null!;
    private PreparedSoundEffect _breakLoose = null!;
    private int _pendingPickups;
    private double _pickupDelay;

    internal void Initialize(NetworkManager network)
    {
        _network = network;
        var assets = VfxAssetProvider.Current;
        var sounds = GameplayDefinitions.Current.SoundEffects;
        _down = assets.GetSound(sounds.ShieldDown);
        _recharge = assets.GetSound(sounds.ShieldRecharge);
        _up = assets.GetSound(sounds.ShieldUp);
        _toggle = assets.GetSound(sounds.WeaponSystemToggle);
        _landing = assets.GetSound(sounds.Landing);
        _takeOff = assets.GetSound(sounds.TakeOff);
        _pickup = assets.GetSound(sounds.ItemPickup);
        _breakLoose = assets.GetSound(sounds.MiningBreakLoose);
        _sounds = new(this, "SystemVoice", AudioSettings.AbilitiesBus);
        for (var i = 0; i < _loops.Length; i++)
            _loops[i].Voice = PositionalSoundPool.CreateVoice(this, "RechargeVoice" + i, AudioSettings.AbilitiesBus);
        SetProcess(false);
        network.GameWorld.ShieldStateChanged += OnShieldChanged;
        network.GameWorld.WeaponSystemsToggled += OnToggle;
        network.GameWorld.ShipDockingChanged += OnDockingChanged;
        network.ItemsPickedUp += OnPickup;
        network.OreReleased += OnOreReleased;
        network.ShotPresentationCleared += Clear;
        network.GameWorld.ResumeShieldSounds();
    }

    private void OnToggle(Vector2 position) => _sounds.Play(_toggle, position, bus: AudioSettings.WeaponsBus);

    private void OnDockingChanged(ShipController ship) =>
        _sounds.Play(ship.Docking.IsDocked ? _landing : _takeOff, ship.GlobalPosition);

    private void OnOreReleased(Vector2 position) => _sounds.Play(_breakLoose, position, bus: AudioSettings.ImpactsBus);

    private void OnPickup(int stacks)
    {
        _pendingPickups = Mathf.Min(_pendingPickups + stacks, PositionalSoundPool.Capacity);
        if (_pickupDelay <= 0) PlayPickup();
    }

    private void PlayPickup()
    {
        _sounds.Play(_pickup, PositionalSoundPool.ListenerPosition(GetViewport()), local: true,
            gainDb: AudioSettings.ItemPickupGainDb);
        _pendingPickups--;
        // Stagger the sounds of stacks collected in the same step.
        _pickupDelay = .075;
        SetProcess(true);
    }

    private void OnShieldChanged(object source, Vector2 position, ShieldSoundState state)
    {
        if (state == ShieldSoundState.Down)
        {
            _sounds.Play(_down, position);
            return;
        }
        for (var i = 0; i < _loopCount; i++)
        {
            if (!ReferenceEquals(_loops[i].Source, source)) continue;
            if (state == ShieldSoundState.Recharging) return;
            StopLoop(i);
            break;
        }
        if (state == ShieldSoundState.Up) _sounds.Play(_up, position);
        if (state != ShieldSoundState.Recharging || _loopCount == _loops.Length) return;
        ref var loop = ref _loops[_loopCount++];
        loop.Source = source;
        PositionalSoundPool.Start(loop.Voice, _recharge, position);
        SetProcess(true);
    }

    private void StopLoop(int index)
    {
        var voice = _loops[index].Voice;
        voice.Stop();
        voice.Stream = null;
        _loops[index] = _loops[--_loopCount];
        _loops[_loopCount] = (null, voice);
        if (_loopCount == 0 && _pickupDelay <= 0) SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (_pickupDelay > 0 && (_pickupDelay -= delta) <= 0)
        {
            if (_pendingPickups > 0) PlayPickup();
            else if (_loopCount == 0) SetProcess(false);
        }
        for (var i = _loopCount - 1; i >= 0; i--)
        {
            var (source, voice) = _loops[i];
            if (source is ShipController ship)
            {
                if (!IsInstanceValid(ship)) { StopLoop(i); continue; }
                voice.GlobalPosition = ship.DisplayedPosition;
            }
            if (!voice.Playing) PositionalSoundPool.Start(voice, _recharge, voice.GlobalPosition);
        }
    }

    private void Clear(long cutoff)
    {
        _sounds.Clear();
        _pendingPickups = 0;
        _pickupDelay = 0;
        SetProcess(false);
        foreach (var ship in _network.GameWorld.Ships) ship.ShipPresentation.StopEngine();
        while (_loopCount > 0) StopLoop(_loopCount - 1);
        if (cutoff >= 0) _network.GameWorld.ResumeShieldSounds();
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _network.GameWorld.ShieldStateChanged -= OnShieldChanged;
        _network.GameWorld.WeaponSystemsToggled -= OnToggle;
        _network.GameWorld.ShipDockingChanged -= OnDockingChanged;
        _network.ItemsPickedUp -= OnPickup;
        _network.OreReleased -= OnOreReleased;
        _network.ShotPresentationCleared -= Clear;
        Clear(-1);
    }
}
