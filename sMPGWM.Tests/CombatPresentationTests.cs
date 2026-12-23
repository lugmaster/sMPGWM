using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class CombatPresentationTests
{
    private static AcceptedShot Shot(Guid session, int profile = 0, bool hit = true, bool shield = true) =>
        new(session, 10, 1, 0, 1, 1, profile, 0, Vector2.Zero, new Vector2(100, 0), Vector2.Left, hit, shield);

    private static ProjectileEvent Flight(Guid session) =>
        new(session, 10, 1, 1, 1, 1, 0, GameplayDefinitions.Current.WeaponPresentations.GetById("heavy_canon_standard").Index,
            new Vector2(10, 20), new Vector2(800, 0), 60, default, default, false, ProjectileEventKind.Launch);

    private static int ShieldPool => VfxAssetProvider.Current.WeaponProfileCount * 3;

    [Test]
    public void ConsecutiveLaunchesVaryTheClipOrPitchAndReuseVoices()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var nodes = effects.GetChildCount();
            foreach (var profile in GameplayDefinitions.Current.WeaponPresentations.All)
            {
                effects.Clear(0, session);
                var sound = VfxAssetProvider.Current.GetSound(profile.FireSound);
                AudioStream? previous = null;
                var pitch = 0f;
                for (var i = 0; i < 12; i++)
                {
                    if (profile.Projectile != null)
                        effects.EnqueueProjectile(Flight(session) with { Profile = profile.Index, Sequence = i + 1, Tick = 10 + i });
                    else
                        effects.Enqueue(Shot(session, profile.Index, false, false) with { Sequence = i + 1, Tick = 10 + i });
                    effects.Advance(10 + i);
                    var voice = effects.GetNode<AudioStreamPlayer2D>("ShotVoice" + i);
                    Assert.That(sound.Streams, Does.Contain(voice.Stream));
                    if (sound.Streams.Count > 1)
                        Assert.That(voice.Stream, Is.Not.SameAs(previous), profile.Id);
                    else
                    {
                        Assert.That(profile.FireSound.PitchScales, Does.Contain(voice.PitchScale));
                        Assert.That(voice.PitchScale, Is.Not.EqualTo(pitch), profile.Id);
                    }
                    previous = voice.Stream;
                    pitch = voice.PitchScale;
                }
            }
            Assert.That(effects.GetChildCount(), Is.EqualTo(nodes));
            Assert.That(effects.ShotAudioMetrics.Dropped, Is.Zero);
            Assert.That(effects.ImpactAudioMetrics.Dropped, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void PositionalSoundsPreferIdleVoicesBeforeInterruptingOlderSounds()
    {
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        try
        {
            var pool = new PositionalSoundPool(parent, "Voice", AudioSettings.WeaponsBus);
            var sound = VfxAssetProvider.Current.GetWeaponProfile(0).FireSound;
            for (var i = 0; i < PositionalSoundPool.Capacity; i++) pool.Play(sound, Vector2.Zero, 0);
            pool.Play(sound, Vector2.Up, 14);
            Assert.That(pool.Metrics.Dropped, Is.EqualTo(1));

            var free = parent.GetNode<AudioStreamPlayer2D>("Voice1");
            free.Stop();
            pool.Play(sound, Vector2.Right, 15);
            Assert.That(parent.GetNode<AudioStreamPlayer2D>("Voice0").GlobalPosition, Is.EqualTo(Vector2.Zero));
            Assert.That(free.GlobalPosition, Is.EqualTo(Vector2.Right));
            Assert.That(free.Playing, Is.True);

            pool.Play(sound, Vector2.Down, 15);
            Assert.That(parent.GetNode<AudioStreamPlayer2D>("Voice2").GlobalPosition, Is.EqualTo(Vector2.Down));
            Assert.That(pool.Metrics.Dropped, Is.EqualTo(1));
        }
        finally { parent.Free(); }
    }

    [Test]
    public void IdenticalDistantShotsShareAudioOnlyWithinTheSameVolley()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var origin = PositionalSoundPool.ListenerPosition(effects.GetViewport()) + Vector2.Right * 800;
            var shot = Shot(session) with { Origin = origin, Endpoint = origin + Vector2.Right * 100 };
            effects.Enqueue(shot);
            effects.Enqueue(shot with { Item = 2 });
            effects.Enqueue(shot with { Item = 3 }, local: true);
            effects.Advance(10);
            Assert.That(effects.ShotAudioMetrics.Combined, Is.EqualTo(1));
            Assert.That(effects.ImpactAudioMetrics.Combined, Is.EqualTo(1));
            Assert.That(effects.ShotAudioMetrics.HighWater, Is.EqualTo(2));
            Assert.That(effects.ImpactAudioMetrics.HighWater, Is.EqualTo(2));
            Assert.That(effects.MuzzleMetrics(shot.Profile).Active, Is.EqualTo(3));
            Assert.That(effects.ImpactMetrics(shot.Profile).Active, Is.EqualTo(3));

            effects.Enqueue(shot with { Tick = 11, Sequence = 2 });
            effects.Advance(11);
            Assert.That(effects.ShotAudioMetrics.HighWater, Is.EqualTo(3));
            Assert.That(effects.ImpactAudioMetrics.HighWater, Is.EqualTo(3));
        }
        finally { effects.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NearbyGroupingKeepsLeftAndRightSourcesAndEveryLocalCue(bool grouped)
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var (weapons, impacts) = effects.AudioPools;
            if (grouped)
            {
                weapons.IncludeNearbyRemoteCues();
                impacts.IncludeNearbyRemoteCues();
            }
            var listener = PositionalSoundPool.ListenerPosition(effects.GetViewport());
            var left = listener + Vector2.Left * 200;
            var right = listener + Vector2.Right * 200;
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("smg_standard").Index;
            var shot = Shot(session, profile) with { Origin = left, Endpoint = right };
            effects.Enqueue(shot);
            effects.Enqueue(shot with { Item = 2 });
            effects.Enqueue(shot with { Item = 3, Origin = right, Endpoint = left });
            effects.Enqueue(shot with { Item = 4 }, local: true);
            effects.Enqueue(shot with { Item = 5 }, local: true);
            effects.Advance(10);

            var gains = AudioSettings.GetWeaponGainsDb("smg_standard");
            Check(weapons, "ShotVoice0", left, AudioSettings.WeaponsBus, gains.Fire);
            Check(impacts, "ImpactVoice0", right, AudioSettings.ImpactsBus, gains.Impact);
            Assert.That(effects.MuzzleMetrics(profile).Active, Is.EqualTo(5));
            Assert.That(effects.ImpactMetrics(profile).Active, Is.EqualTo(5));

            effects.Enqueue(shot with { Tick = 11, Sequence = 2 });
            effects.Advance(11);
            Assert.That(weapons.Metrics.HighWater, Is.EqualTo(grouped ? 5 : 6));
            Assert.That(impacts.Metrics.HighWater, Is.EqualTo(grouped ? 5 : 6));

            void Check(PositionalSoundPool pool, string name, Vector2 origin, StringName bus, float gain)
            {
                Assert.That(pool.Metrics.Combined, Is.EqualTo(grouped ? 1 : 0));
                Assert.That(pool.Metrics.LocalStarted, Is.EqualTo(2));
                var positions = new Vector2[PositionalSoundPool.Capacity];
                var count = pool.CopyRemoteOrigins(10, positions);
                Assert.That(positions[..count], Is.EquivalentTo(grouped ? new[] { left, right } : new[] { left, right, origin }));
                var voice = effects.GetNode<AudioStreamPlayer2D>(name);
                Assert.That(voice.GlobalPosition, Is.EqualTo(origin));
                Assert.That(voice.PanningStrength, Is.EqualTo(1f));
                Assert.That(voice.Bus, Is.EqualTo(bus));
                Assert.That(voice.VolumeDb, Is.EqualTo(-16 + gain).Within(.001f));
            }
        }
        finally { effects.Free(); }
    }

    [Test]
    public void NearbyGroupingMatchesSoundRoutingAndGainAndPreservesLocalPriority()
    {
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        try
        {
            var pool = new PositionalSoundPool(parent, "Voice", AudioSettings.WeaponsBus);
            pool.IncludeNearbyRemoteCues();
            var weapon = VfxAssetProvider.Current.GetWeaponProfile(0);
            var origin = PositionalSoundPool.ListenerPosition(parent.GetViewport());
            pool.Play(weapon.FireSound, origin, 10);
            pool.Play(weapon.FireSound, origin, 10, AudioSettings.AbilitiesBus);
            pool.Play(weapon.FireSound, origin, 10, gainDb: 2);
            pool.Play(weapon.ShieldImpactSound, origin, 10);
            Assert.That(pool.Metrics.HighWater, Is.EqualTo(4));
            Assert.That(pool.Metrics.Combined, Is.Zero);

            pool.Clear();
            var distant = origin + Vector2.Right * 800;
            for (var i = 0; i < PositionalSoundPool.Capacity; i++)
                pool.Play(weapon.FireSound, distant, 10, local: true);
            pool.Play(weapon.FireSound, origin, 24);
            Assert.That(pool.Metrics.LocalStarted, Is.EqualTo(24));
            Assert.That(pool.Metrics.Dropped, Is.EqualTo(1));
            pool.Play(weapon.FireSound, origin, 25);
            Assert.That(pool.Metrics.Dropped, Is.EqualTo(1));
            Assert.That(pool.Metrics.Preempted, Is.Zero);
            Assert.That(parent.GetNode<AudioStreamPlayer2D>("Voice0").GlobalPosition, Is.EqualTo(origin));
        }
        finally { parent.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OnlyLocalTargetContactsKeepTheirImpactSoundBeyondNormalRange(bool projectile)
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var origin = PositionalSoundPool.ListenerPosition(effects.GetViewport());
            var endpoint = origin + Vector2.Right * 3000;
            var laser = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard").Index;
            var shot = Shot(session, laser) with { Origin = origin, Endpoint = endpoint, TargetContact = true };
            var impact = Flight(session) with
            {
                Kind = ProjectileEventKind.Impact, Normal = Vector2.Left, Position = endpoint, TargetContact = true
            };
            if (projectile)
            {
                effects.EnqueueProjectile(impact, local: true);
                effects.EnqueueProjectile(impact, local: true);
                effects.EnqueueProjectile(impact with { Item = 2 });
                effects.EnqueueProjectile(impact with { Item = 3, TargetContact = false }, local: true);
            }
            else
            {
                effects.Enqueue(shot, local: true);
                effects.Enqueue(shot, local: true);
                effects.Enqueue(shot with { Item = 2 });
                effects.Enqueue(shot with { Item = 3, TargetContact = false, ShieldContact = false }, local: true);
            }
            effects.Advance(10);
            var voice = effects.GetNode<AudioStreamPlayer2D>("ImpactVoice0");
            Assert.That(effects.ImpactAudioMetrics.Culled, Is.EqualTo(2));
            Assert.That(effects.ImpactAudioMetrics.LocalStarted, Is.EqualTo(1));
            Assert.That(voice.Bus, Is.EqualTo(AudioSettings.TargetHitsBus));
            Assert.That(voice.GlobalPosition, Is.EqualTo(endpoint));
            Assert.That(voice.MaxDistance, Is.GreaterThanOrEqualTo(4 * origin.DistanceTo(endpoint)));
            Assert.That(voice.PanningStrength, Is.InRange(.1f, 1f));

            effects.Clear(0, session);
            effects.Enqueue(Shot(session) with { Origin = origin, Endpoint = origin + Vector2.Right, TargetContact = true });
            effects.Advance(10);
            Assert.That(voice.Bus, Is.EqualTo(AudioSettings.ImpactsBus));
            Assert.That(voice.MaxDistance, Is.EqualTo(PositionalSoundPool.MaxDistance));
            Assert.That(voice.PanningStrength, Is.EqualTo(1f));
            Assert.That(voice.VolumeDb, Is.EqualTo(-16 + AudioSettings.GetWeaponGainsDb("smg_standard").Impact).Within(.001f));
        }
        finally { effects.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FullVoicePoolsAdmitLocalFireAndProtectItsDistantImpact(bool projectile)
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var listener = PositionalSoundPool.ListenerPosition(effects.GetViewport());
            var remote = Shot(session) with { Origin = listener, Endpoint = listener + Vector2.Right * 50 };
            for (var i = 1; i <= PositionalSoundPool.Capacity; i++)
                effects.Enqueue(remote with { Sequence = i });
            effects.Advance(10);
            Assert.That(effects.ShotAudioMetrics.HighWater, Is.EqualTo(PositionalSoundPool.Capacity));
            Assert.That(effects.ImpactAudioMetrics.HighWater, Is.EqualTo(PositionalSoundPool.Capacity));

            var origin = listener + Vector2.Right * 20;
            var impact = listener + Vector2.Right * 820;
            if (projectile)
            {
                var launch = Flight(session) with { Item = 2, Tick = 11, Origin = origin };
                effects.EnqueueProjectile(launch, local: true);
                effects.EnqueueProjectile(launch with { Tick = 12, Kind = ProjectileEventKind.Impact,
                    Position = impact, Normal = Vector2.Left }, local: true);
            }
            else
                effects.Enqueue(remote with { Item = 2, Tick = 11, Origin = origin, Endpoint = impact }, local: true);
            effects.Advance(12);
            effects.Enqueue(remote with { Tick = 13, Sequence = PositionalSoundPool.Capacity + 1 });
            effects.Advance(13);

            var fire = effects.GetNode<AudioStreamPlayer2D>("ShotVoice0");
            var hit = effects.GetNode<AudioStreamPlayer2D>("ImpactVoice0");
            Assert.That(fire.Playing, Is.True);
            Assert.That(fire.GlobalPosition, Is.EqualTo(origin));
            Assert.That(hit.Playing, Is.True);
            Assert.That(hit.GlobalPosition, Is.EqualTo(impact));
            Assert.That(effects.ShotAudioMetrics.Preempted, Is.EqualTo(1));
            Assert.That(effects.ImpactAudioMetrics.Preempted, Is.EqualTo(1));
            Assert.That(effects.ShotAudioMetrics.WeaponsDropped, Is.EqualTo(1));
            Assert.That(effects.ImpactAudioMetrics.ImpactsDropped, Is.EqualTo(1));
        }
        finally { effects.Free(); }
    }

    [Test]
    public void DistantVolleyYieldsToNearbySoundAndTracksDropsByRoutedBus()
    {
        var viewport = new SubViewport { Size = new(800, 600), AudioListenerEnable2D = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        try
        {
            var listener = new AudioListener2D { Position = new(10400, 20200) };
            viewport.AddChild(listener);
            listener.MakeCurrent();
            var pool = new PositionalSoundPool(viewport, "Voice", AudioSettings.WeaponsBus);
            var sound = VfxAssetProvider.Current.GetWeaponProfile(0).FireSound;
            pool.Play(sound, Vector2.Zero, 10);
            Assert.That(pool.Metrics.Culled, Is.EqualTo(1));
            Assert.That(pool.Metrics.HighWater, Is.Zero);

            var distant = listener.Position + Vector2.Right * 1400;
            for (var i = 0; i < PositionalSoundPool.Capacity; i++) pool.Play(sound, distant, 10);
            pool.Play(sound, listener.Position, 10, AudioSettings.AbilitiesBus);
            var nearest = viewport.GetNode<AudioStreamPlayer2D>("Voice0");
            Assert.That(nearest.GlobalPosition, Is.EqualTo(listener.Position));
            Assert.That(nearest.Bus, Is.EqualTo(AudioSettings.AbilitiesBus));
            Assert.That(pool.Metrics.HighWater, Is.EqualTo(pool.Metrics.Capacity));
            Assert.That(pool.Metrics.Preempted, Is.EqualTo(1));
            Assert.That(pool.Metrics.Dropped, Is.Zero);

            pool.Play(sound, distant, 10);
            pool.Play(sound, distant, 10, AudioSettings.AbilitiesBus);
            pool.Play(sound, distant, 10, AudioSettings.ExplosionsBus);
            pool.Play(sound, distant, 10, AudioSettings.ImpactsBus);
            Assert.That(pool.Metrics.Dropped, Is.EqualTo(4));
            Assert.That(pool.Metrics.WeaponsDropped, Is.EqualTo(1));
            Assert.That(pool.Metrics.AbilitiesDropped, Is.EqualTo(1));
            Assert.That(pool.Metrics.ExplosionsDropped, Is.EqualTo(1));
            Assert.That(pool.Metrics.ImpactsDropped, Is.EqualTo(1));
            Assert.That(nearest.GlobalPosition, Is.EqualTo(listener.Position));
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void ShieldRipplesFollowAcceptedImpactTimingWithoutRepeatingOrReplacingProjectileEffects()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        var hits = new List<ShieldImpact>();
        effects.ShieldHit += hits.Add;
        try
        {
            var shot = Shot(session) with { ShieldImpact = new(7, new(-10, 5)) { Revision = 100 } };
            var impact = Flight(session) with
            {
                Tick = 12, Item = 2, Kind = ProjectileEventKind.Impact, Normal = Vector2.Up,
                ShieldContact = true, ShieldImpact = new(9, new(5, -15)) { Revision = 101 }
            };
            effects.Enqueue(shot);
            effects.Enqueue(shot);
            effects.EnqueueProjectile(impact);
            effects.EnqueueProjectile(impact);
            effects.Enqueue(Shot(session, shield: false) with { Item = 3 });
            effects.Enqueue(Shot(session) with { Item = 4 });
            effects.Advance(9);
            Assert.That(hits, Is.Empty);
            effects.Advance(10);
            Assert.That(hits, Is.EqualTo(new[] { shot.ShieldImpact }));
            effects.Advance(12);
            Assert.That(hits, Is.EqualTo(new[] { shot.ShieldImpact, impact.ShieldImpact }));
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(3));
            Assert.That(effects.ImpactMetrics(impact.Profile).Active, Is.EqualTo(1));
        }
        finally { effects.Free(); }
    }

    private static ShotPresentationController Create(Guid session, VfxAssetProvider? provider = null)
    {
        var effects = new ShotPresentationController();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(effects);
        effects.Initialize(provider ?? VfxAssetProvider.Current);
        effects.Clear(0, session);
        return effects;
    }

    [Test]
    public void EditedPresentationSpritesShareTheSheetAndRespectTheirOwnGridsAndLifetimes()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document["WeaponPresentations"]!;
            var smg = GameplayTestData.Find(rows, "smg_standard");
            var heavy = GameplayTestData.Find(rows, "heavy_canon_standard");
            var sprite = new JObject
            {
                ["TexturePath"] = smg["Impact"]!["TexturePath"],
                ["Region"] = new JArray(4, 8, 96, 64),
                ["Columns"] = 3, ["Rows"] = 2, ["FrameCount"] = 5,
                ["FramesPerSecond"] = 12.5, ["Offset"] = new JArray(-2.5, 3)
            };
            heavy["Projectile"] = sprite;
            heavy["ProjectileShaderPath"] = "res://assets/shaders/tool_beam.gdshader";
            smg["Tracer"] = sprite.DeepClone();
            smg.Remove("TracerShaderPath");
            smg["TracerDurationMs"] = 600;
            smg["Muzzle"]!["FramesPerSecond"] = 4;
            smg["Impact"]!["Offset"] = new JArray(-6, 2);
        });
        var provider = new VfxAssetProvider([], data.WeaponPresentations.All, []);
        var session = Guid.NewGuid();
        var effects = Create(session, provider);
        try
        {
            var flight = Flight(session);
            effects.EnqueueProjectile(flight);
            effects.Enqueue(Shot(session) with { Item = 2 });
            effects.Advance(10);
            var projectile = (Sprite2D)FindVisible(effects, flight.Profile * 3 + 1)!;
            var tracer = (Sprite2D)FindVisible(effects, 1)!;
            var impact = (Sprite2D)FindVisible(effects, 2)!;
            Assert.That(projectile.Texture, Is.SameAs(impact.Texture));
            Assert.That(projectile.Material, Is.TypeOf<ShaderMaterial>());
            Assert.That(projectile.GetRect().Size, Is.EqualTo(new Vector2(32, 32)));
            Assert.That(projectile.Offset, Is.EqualTo(new Vector2(-2.5f, 3)));
            Assert.That(impact.Offset, Is.EqualTo(new Vector2(-6, 2)));
            Assert.That(impact.GetRect().Size, Is.EqualTo(new Vector2(72, 64)));
            Assert.That(tracer.RegionEnabled, Is.True);
            Assert.That(tracer.RegionRect, Is.EqualTo(new Rect2(4, 8, 96, 64)));
            effects.Advance(30);
            Assert.That(projectile.FrameCoords, Is.EqualTo(new Vector2I(1, 1)));
            Assert.That(provider.GetWeaponProfile(flight.Profile).Projectile!.GetFrameRegion(4),
                Is.EqualTo(new Rect2I(36, 40, 32, 32)));
            Assert.That(tracer.Frame, Is.EqualTo(4));
            Assert.That(impact.Visible, Is.False);
            Assert.That(((Sprite2D)FindVisible(effects, 0)!).Frame, Is.EqualTo(1));
            effects.Advance(34);
            Assert.That(tracer.Frame, Is.Zero);
            Assert.That(projectile.Frame, Is.Zero);
            effects.Advance(46);
            Assert.That(tracer.Visible, Is.False);
            Assert.That(projectile.Visible, Is.True);
            Assert.That(effects.MuzzleMetrics(0).Active, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void ThirdProfileMixesSpritesSoundAndShadersAndKeepsTheSharedShield()
    {
        var data = GameplayDefinitions.Current;
        var smg = data.WeaponPresentations.All[0];
        var laser = data.WeaponPresentations.All[1];
        const string shader = "res://assets/world/parallax/baked_layer.gdshader";
        var custom = smg with
        {
            Id = "custom",
            Index = 2,
            FireSound = laser.FireSound,
            Tracer = laser.Tracer,
            TracerDurationMs = 200,
            MuzzleShaderPath = shader,
            TracerShaderPath = "res://assets/shaders/tool_beam.gdshader",
            ImpactShaderPath = shader,
            MuzzleCapacity = 1,
            TracerCapacity = 2,
            ImpactCapacity = 3
        };
        var provider = new VfxAssetProvider([], [smg, laser, custom], data.ToolPresentations.All);
        var profile = provider.GetWeaponProfile(2);
        Assert.That(profile.Id, Is.EqualTo("custom"));
        Assert.That(profile.Muzzle.Texture, Is.SameAs(provider.GetWeaponProfile(0).Muzzle.Texture));
        Assert.That(profile.Tracer!.Texture, Is.SameAs(provider.GetWeaponProfile(1).Tracer!.Texture));
        Assert.That(profile.Impact!.Texture, Is.SameAs(provider.GetWeaponProfile(0).Impact!.Texture));
        Assert.That(profile.FireSound, Is.SameAs(provider.GetWeaponProfile(1).FireSound));

        var session = Guid.NewGuid();
        var effects = Create(session, provider);
        try
        {
            effects.Enqueue(Shot(session, -1));
            effects.Enqueue(Shot(session, 3));
            Assert.That(effects.PendingCount, Is.Zero);
            effects.Enqueue(Shot(session, 2));
            effects.Advance(10);
            Assert.That(effects.MuzzleMetrics(2).Capacity, Is.EqualTo(1));
            Assert.That(effects.TracerMetrics(2).Capacity, Is.EqualTo(2));
            Assert.That(effects.ImpactMetrics(2).Capacity, Is.EqualTo(3));
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(1));
            Assert.That(profile.FireSound.Streams, Does.Contain(effects.GetNode<AudioStreamPlayer2D>("ShotVoice0").Stream));
            Assert.That(ShaderPath(6), Is.EqualTo(custom.MuzzleShaderPath));
            Assert.That(ShaderPath(7), Is.EqualTo(custom.TracerShaderPath));
            Assert.That(ShaderPath(8), Is.EqualTo(custom.ImpactShaderPath));
            effects.Enqueue(Shot(session, 0) with { Sequence = 2 });
            effects.Advance(10);
            Assert.That(FindVisible(effects, 0)!.Material, Is.Null);
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(2));
            effects.Advance(16);
            Assert.That(effects.TracerMetrics(0).Active, Is.Zero);
            Assert.That(effects.TracerMetrics(2).Active, Is.EqualTo(1));
            Assert.That(FindVisible(effects, 7)!.GlobalPosition.X, Is.EqualTo(50).Within(.001));
            effects.Advance(22);
            Assert.That(effects.TracerMetrics(2).Active, Is.Zero);

            string ShaderPath(int pool) =>
                ((ShaderMaterial)FindVisible(effects, pool)!.Material).Shader.ResourcePath;
        }
        finally { effects.Free(); }
    }

    [TestCase("smg_standard", 9, false, false)]
    [TestCase("smg_standard", 9, true, true)]
    [TestCase("laser_standard", 5, true, false)]
    [TestCase("plasma_standard", 5, true, true)]
    public void EveryContactHasOneProfileImpactAndIndependentShieldLayer(string id, int frames, bool hit, bool shield)
    {
        var profile = GameplayDefinitions.Current.WeaponPresentations.GetById(id).Index;
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var shot = Shot(session, profile, hit, shield);
            effects.Enqueue(shot);
            effects.Enqueue(shot);
            effects.Advance(10);
            Assert.That(effects.MuzzleMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(effects.TracerMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(effects.ImpactMetrics(profile).Active, Is.EqualTo(hit ? 1 : 0));
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(shield ? 1 : 0));
            var art = VfxAssetProvider.Current.GetWeaponProfile(profile);
            var shotVoice = effects.GetNode<AudioStreamPlayer2D>("ShotVoice0");
            Assert.That(shotVoice.Bus.ToString(), Is.EqualTo("Weapons"));
            var gains = AudioSettings.GetWeaponGainsDb(id);
            Assert.That(shotVoice.VolumeDb, Is.EqualTo(-16 + gains.Fire).Within(.001f));
            Assert.That(art.FireSound.Streams, Does.Contain(shotVoice.Stream));
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("ShotVoice1").Stream, Is.Null);
            var impactVoice = effects.GetNode<AudioStreamPlayer2D>("ImpactVoice0");
            if (hit)
            {
                var sound = shield ? art.ShieldImpactSound : art.MetalImpactSound;
                Assert.That(impactVoice.Bus.ToString(), Is.EqualTo("Impacts"));
                Assert.That(impactVoice.VolumeDb, Is.EqualTo(-16 + gains.Impact).Within(.001f));
                Assert.That(sound.Streams, Does.Contain(impactVoice.Stream));
                Assert.That(impactVoice.GlobalPosition, Is.EqualTo(shot.Endpoint));
                Assert.That(effects.GetNode<AudioStreamPlayer2D>("ImpactVoice1").Stream, Is.Null);
            }
            else Assert.That(impactVoice.Stream, Is.Null);
            for (var i = 0; i < VfxAssetProvider.Current.WeaponProfileCount; i++)
                if (i != profile) Assert.That(effects.ImpactMetrics(i).Active, Is.Zero);
            var activeImpact = FindVisible(effects, profile * 3 + 2);
            if (hit)
            {
                Assert.That(activeImpact!.GlobalPosition, Is.EqualTo(shot.Endpoint));
                Assert.That(Mathf.Abs(Mathf.AngleDifference(activeImpact.GlobalRotation, shot.Normal.Angle())), Is.LessThan(.00001));
                var sprite = (Sprite2D)activeImpact;
                Assert.That(sprite.Hframes * sprite.Vframes, Is.EqualTo(frames));
            }
            effects.Advance(40);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void LocalPlasmaHitsImmediatelyWhileRemoteGunAndCannonFollowTheirOwnTimeline()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var plasma = GameplayDefinitions.Current.WeaponPresentations.GetById("plasma_standard").Index;
            var smg = GameplayDefinitions.Current.WeaponPresentations.GetById("smg_standard").Index;
            var flight = Flight(session) with { Item = 3 };
            var shot = Shot(session, plasma) with { Endpoint = new Vector2(0, 100), Normal = Vector2.Up };
            effects.Enqueue(shot, local: true);
            effects.Enqueue(Shot(session, smg, false, false) with { Item = 2 });
            effects.EnqueueProjectile(flight);
            effects.Advance(10, 9);
            Assert.That(effects.PendingCount, Is.EqualTo(2));
            Assert.That(FindVisible(effects, plasma * 3 + 2)!.GlobalPosition, Is.EqualTo(shot.Endpoint));
            var flash = (Sprite2D)FindVisible(effects, plasma * 3)!;
            Assert.That(flash.Hframes, Is.EqualTo(4));
            var tracer = FindVisible(effects, plasma * 3 + 1)!;
            Assert.That(tracer.GlobalPosition, Is.EqualTo(shot.Origin));
            Assert.That(tracer.GlobalRotation, Is.EqualTo(Vector2.Down.Angle()).Within(.00001));
            effects.Advance(12.4, 10);
            Assert.That(tracer.GlobalPosition.Y, Is.EqualTo(50).Within(.001));
            Assert.That(effects.TracerMetrics(smg).Active, Is.EqualTo(1));
            Assert.That(effects.ProjectileMetrics(flight.Profile).Active, Is.EqualTo(1));
            effects.Advance(14.8, 11);
            Assert.That(tracer.Visible, Is.False);
            Assert.That(effects.ImpactMetrics(plasma).Active, Is.EqualTo(1));
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(1));
        }
        finally { effects.Free(); }
    }

    [Test]
    public void AuthoredAnimationsAndShieldAgeShareTimelineWithoutFadingSpriteArtwork()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var smg = VfxAssetProvider.Current.GetWeaponProfile(0);
            var laser = VfxAssetProvider.Current.GetWeaponProfile(1);
            Assert.That(smg.MuzzleDuration, Is.EqualTo(.05).Within(.00001));
            Assert.That(smg.ImpactDuration, Is.EqualTo(.225).Within(.00001));
            Assert.That(laser.MuzzleDuration, Is.EqualTo(.1).Within(.00001));
            Assert.That(laser.ImpactDuration, Is.EqualTo(.125).Within(.00001));
            effects.Enqueue(Shot(session, 1));
            effects.Advance(14.5);
            Assert.That(((Sprite2D)FindVisible(effects, 3)!).Frame, Is.EqualTo(3));
            Assert.That(((Sprite2D)FindVisible(effects, 5)!).Frame, Is.EqualTo(3));
            Assert.That(FindVisible(effects, 5)!.Modulate.A, Is.EqualTo(1));
            var arc = FindVisible(effects, ShieldPool)!;
            Assert.That(arc.Modulate.A, Is.EqualTo(.5f).Within(.00001));
            Assert.That(arc.ZIndex, Is.GreaterThan(FindVisible(effects, 5)!.ZIndex));
            effects.Advance(16);
            Assert.That(effects.MuzzleMetrics(1).Active, Is.Zero);
            Assert.That(effects.ImpactMetrics(1).Active, Is.EqualTo(1));
            effects.Advance(17.5);
            Assert.That(effects.ImpactMetrics(1).Active, Is.Zero);
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(1));
            effects.Advance(19);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void ImpactAndShieldExhaustionAreIndependentAndReusable()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var shot = Shot(session);
            for (var i = 1; i <= 320; i++) effects.Enqueue(shot with { Sequence = i });
            effects.Advance(10);
            effects.Enqueue(shot with { Profile = 1, Sequence = 321 });
            effects.Advance(10);
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(320));
            Assert.That(effects.ShieldMetrics.Dropped, Is.EqualTo(1));
            Assert.That(effects.ImpactMetrics(1).Active, Is.EqualTo(1));
            effects.Clear(10, session);
            shot = shot with { Tick = 20, Profile = 1 };
            for (var i = 1; i <= 225; i++) effects.Enqueue(shot with { Sequence = i });
            effects.Advance(20);
            Assert.That(effects.ImpactMetrics(1).Active, Is.EqualTo(224));
            Assert.That(effects.ImpactMetrics(1).Dropped, Is.EqualTo(1));
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(225));
            effects.Advance(60);
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.Enqueue(shot with { Tick = 61, Sequence = 226 });
            effects.Advance(61);
            Assert.That(FindVisible(effects, ShieldPool)!.Modulate.A, Is.EqualTo(1));
            Assert.That(((Sprite2D)FindVisible(effects, 5)!).Frame, Is.Zero);
            Assert.That(effects.ActiveEffects, Is.EqualTo(4));
        }
        finally { effects.Free(); }
    }

    [Test]
    public void RecoverySessionAndRemoteTimelineRejectHistoricalReplayAndQueueOverflowIsBounded()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var shot = Shot(session, 1);
            effects.Enqueue(shot);
            effects.Advance(10, 9);
            Assert.That(effects.PendingCount, Is.EqualTo(1));
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.Advance(20, 18);
            Assert.That(effects.ActiveEffects, Is.EqualTo(1));
            effects.Clear(20, session);
            effects.Enqueue(shot);
            effects.Enqueue(shot with { Session = Guid.NewGuid(), Tick = 21 });
            Assert.That(effects.PendingCount, Is.Zero);
            for (var i = 1; i <= ShotPresentationController.QueueCapacity + 1; i++)
                effects.Enqueue(shot with { Tick = 21, Sequence = i });
            Assert.That(effects.PendingCount, Is.EqualTo(ShotPresentationController.QueueCapacity));
            Assert.That(effects.QueueDrops, Is.EqualTo(1));
            effects.Clear(21, session);
            Assert.That(effects.PendingCount, Is.Zero);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally { effects.Free(); }
    }

    private static Node2D? FindVisible(ShotPresentationController effects, int pool)
    {
        foreach (var child in effects.GetChildren())
            if (child is Node2D node && node.Visible && node.Name.ToString().StartsWith("Effect" + pool + "_", StringComparison.Ordinal)) return node;
        return null;
    }

    [Test]
    public void MuzzleFollowsDisplayedFixtureWhileImpactRemainsInWorldSpace()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            var spawn = world.ApproveSpawn(1, new("fighter"));
            var ship = world.Entities[spawn.EntityId];
            effects.Enqueue(Shot(session, 1), ship);
            effects.Advance(10);
            ship.ShipPresentation.Present(new Vector2(200, 300), .7f);
            effects.Advance(11);
            var visual = ship.GetNode<Node2D>("ShipVisuals");
            Assert.That(FindVisible(effects, 3)!.GlobalPosition.IsEqualApprox(visual.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0]), Is.True);
            Assert.That(FindVisible(effects, 3)!.GlobalRotation, Is.EqualTo(.7f).Within(.00001));
            Assert.That(FindVisible(effects, 5)!.GlobalPosition, Is.EqualTo(new Vector2(100, 0)));
            Assert.That(FindVisible(effects, ShieldPool)!.GlobalPosition, Is.EqualTo(new Vector2(100, 0)));
            world.Free();
            effects.Advance(12);
            effects.Clear(12, session);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally
        {
            effects.Free();
            if (GodotObject.IsInstanceValid(world)) world.Free();
        }
    }

    [Test]
    public void AbilityLaunchAndGunfireUseDifferentBusesOnTheSameVoice()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var flight = Flight(session);
            effects.EnqueueProjectile(flight with { Item = ProjectileEvent.AbilityFlag | 1 });
            effects.Advance(10);
            var voice = effects.GetNode<AudioStreamPlayer2D>("ShotVoice0");
            Assert.That(voice.Bus.ToString(), Is.EqualTo("Abilities"));
            effects.Clear(0, session);
            effects.EnqueueProjectile(Flight(session));
            effects.Advance(10);
            Assert.That(voice.Playing, Is.True);
            Assert.That(voice.Bus.ToString(), Is.EqualTo("Weapons"));
        }
        finally { effects.Free(); }
    }

    [Test]
    public void ProjectileLaunchLoopsInWorldSpaceUntilOneConfirmedImpact()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var flight = Flight(session);
            var profile = flight.Profile;
            var art = VfxAssetProvider.Current.GetWeaponProfile(profile);
            effects.EnqueueProjectile(flight);
            effects.EnqueueProjectile(flight);
            effects.Advance(10, 9);
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.Advance(10);
            Assert.That(effects.MuzzleMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(effects.ProjectileMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(effects.TracerMetrics(profile).Active, Is.Zero);
            Assert.That(effects.ImpactMetrics(profile).Active, Is.Zero);
            Assert.That(art.FireSound.Streams, Does.Contain(effects.GetNode<AudioStreamPlayer2D>("ShotVoice0").Stream));
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("ImpactVoice0").Stream, Is.Null);
            Assert.That(((Sprite2D)FindVisible(effects, profile * 3)!).Hframes, Is.EqualTo(4));
            var dummy = (Sprite2D)FindVisible(effects, profile * 3 + 1)!;
            Assert.That(dummy.Hframes, Is.EqualTo(11));
            Assert.That(dummy.Vframes, Is.EqualTo(1));
            Assert.That(dummy.GetRect().Size, Is.EqualTo(new Vector2(32, 32)));
            Assert.That(dummy.ToGlobal(dummy.GetRect().Position + new Vector2(21, 16)), Is.EqualTo(flight.Origin));
            for (var i = 0; i <= 11; i++)
            {
                effects.Advance(10 + i * 60d / 25);
                Assert.That(dummy.Frame, Is.EqualTo(i % 11));
            }
            effects.Advance(40);
            Assert.That(dummy.GlobalPosition, Is.EqualTo(new Vector2(410, 20)));
            Assert.That(dummy.Frame, Is.EqualTo(1));
            var impact = flight with { Tick = 53, Kind = ProjectileEventKind.Impact, Position = new(575, 20),
                Normal = Vector2.Left, ShieldContact = true };
            effects.EnqueueProjectile(impact);
            effects.EnqueueProjectile(impact);
            effects.Advance(53);
            Assert.That(dummy.Visible, Is.False);
            Assert.That(effects.ProjectileMetrics(profile).Active, Is.Zero);
            Assert.That(effects.ImpactMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(art.ShieldImpactSound.Streams, Does.Contain(effects.GetNode<AudioStreamPlayer2D>("ImpactVoice0").Stream));
            Assert.That(effects.ShieldMetrics.Active, Is.EqualTo(1));
            var hit = FindVisible(effects, profile * 3 + 2)!;
            Assert.That(hit.GlobalPosition, Is.EqualTo(impact.Position));
            Assert.That(((Sprite2D)hit).Hframes, Is.EqualTo(19));
            Assert.That(art.ImpactDuration, Is.EqualTo(.76).Within(.00001));
            effects.Advance(99);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void RocketCorrectionsTurnOneSpriteWithoutRestartingTheFlightOrReplayingLaunch()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("rocket_standard").Index;
            var launch = Flight(session) with { Profile = profile, Velocity = Vector2.Right * 750 };
            effects.EnqueueProjectile(launch, local: true);
            effects.Advance(10);
            var rocket = (Sprite2D)FindVisible(effects, profile * 3 + 1)!;
            Assert.That(rocket.Material, Is.Null);
            Assert.That(rocket.Texture, Is.SameAs(VfxAssetProvider.Current.GetWeaponProfile(profile).Projectile!.Texture));
            Assert.That(rocket.Hframes, Is.EqualTo(16));
            Assert.That(rocket.GetRect().Size, Is.EqualTo(new Vector2(120, 36)));
            Assert.That(rocket.ToGlobal(rocket.GetRect().Position + new Vector2(102, 18)), Is.EqualTo(launch.Origin));
            Assert.That(VfxAssetProvider.Current.GetWeaponProfile(profile).FireSound.Streams,
                Does.Contain(effects.GetNode<AudioStreamPlayer2D>("ShotVoice0").Stream));

            var correction = launch with { Kind = ProjectileEventKind.Correction, Tick = 22,
                Origin = new Vector2(130, 40), Velocity = Vector2.Down * 750, DurationTicks = 48 };
            effects.EnqueueProjectile(correction);
            effects.EnqueueProjectile(correction with { Item = 2 });
            effects.EnqueueProjectile(correction with { Sequence = 2 });
            effects.Advance(24, 22);
            Assert.That(FindVisible(effects, profile * 3 + 1), Is.SameAs(rocket));
            Assert.That(rocket.GlobalPosition.IsEqualApprox(new Vector2(130, 65)), Is.True);
            Assert.That(rocket.GlobalRotation, Is.EqualTo(Vector2.Down.Angle()).Within(.00001));
            Assert.That(rocket.Frame, Is.EqualTo(5));
            Assert.That(effects.MuzzleMetrics(profile).Active, Is.Zero);
            Assert.That(effects.ProjectileMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("ShotVoice1").Stream, Is.Null);

            effects.EnqueueProjectile(correction with { Tick = 21, Origin = Vector2.Zero });
            effects.Advance(26);
            Assert.That(rocket.GlobalPosition.IsEqualApprox(new Vector2(130, 90)), Is.True);
            Assert.That(rocket.Frame, Is.EqualTo(6));
            effects.Advance(70);
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.EnqueueProjectile(correction with { Tick = 71 });
            effects.Advance(72);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void ActiveBaselineSkipsLaunchAndLateImpactSurvivesVisualExpiry()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var flight = Flight(session);
            var profile = flight.Profile;
            effects.Clear(13, session);
            effects.EnqueueProjectile(flight with { Kind = ProjectileEventKind.Baseline });
            effects.EnqueueProjectile(flight);
            effects.Advance(13);
            Assert.That(FindVisible(effects, profile * 3 + 1)!.GlobalPosition.X, Is.EqualTo(50).Within(.001));
            Assert.That(effects.MuzzleMetrics(profile).Active, Is.Zero);
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("ShotVoice0").Stream, Is.Null);
            effects.Advance(71);
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.EnqueueProjectile(flight with { Tick = 69, Kind = ProjectileEventKind.Impact, Normal = Vector2.Left });
            effects.Advance(120);
            Assert.That(effects.ImpactMetrics(profile).Active, Is.EqualTo(1));
            Assert.That(effects.ShieldMetrics.Active, Is.Zero);
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("ImpactVoice0").Stream, Is.Null);
            effects.Clear(120, session);
            effects.EnqueueProjectile(flight with { Tick = 125, Kind = ProjectileEventKind.Expire });
            effects.EnqueueProjectile(flight with { Tick = 123 });
            effects.Advance(126);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void SaturatedFlightPoolPreservesExistingDummyAndStillPlaysOtherImpacts()
    {
        var session = Guid.NewGuid();
        var heavy = GameplayDefinitions.Current.WeaponPresentations.GetById("heavy_canon_standard");
        var provider = new VfxAssetProvider([], [heavy with { Index = 0, ProjectileCapacity = 1 }], []);
        var effects = Create(session, provider);
        try
        {
            var first = Flight(session) with { Profile = 0 };
            var second = first with { Item = 2, Origin = new Vector2(500, 300) };
            effects.EnqueueProjectile(first);
            effects.EnqueueProjectile(second);
            effects.Advance(10);
            var original = FindVisible(effects, 1)!;
            Assert.That(original.GlobalPosition, Is.EqualTo(first.Origin));
            Assert.That(effects.ProjectileMetrics(0).Dropped, Is.EqualTo(1));
            effects.EnqueueProjectile(second with { Tick = 15, Kind = ProjectileEventKind.Impact, Normal = Vector2.Up });
            effects.Advance(15);
            Assert.That(effects.ProjectileMetrics(0).Active, Is.EqualTo(1));
            Assert.That(effects.ImpactMetrics(0).Active, Is.EqualTo(1));
            effects.EnqueueProjectile(first with { Tick = 20, Kind = ProjectileEventKind.Expire });
            effects.EnqueueProjectile(second with { Tick = 20, Sequence = 2 });
            effects.Advance(20);
            Assert.That(FindVisible(effects, 1), Is.SameAs(original));
            Assert.That(original.GlobalPosition, Is.EqualTo(second.Origin));
            Assert.That(effects.ImpactMetrics(0).Active, Is.EqualTo(1));
        }
        finally { effects.Free(); }
    }

    [Test]
    public void TenShipsCanDisplayOverlappingHeavySalvosUntilLifetimeExpiry()
    {
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var plan = WeaponDefinitionCompiler.Prepare(GameplayDefinitions.Current.Items.GetById("hercules_mk1"))!;
            var flight = Flight(session) with { DurationTicks = plan.FlightDurationTicks };
            const int weapons = 10 * 3;
            for (var sequence = 1; sequence <= 11; sequence++)
            {
                var tick = sequence * 30;
                for (var item = 1; item <= weapons; item++)
                    effects.EnqueueProjectile(flight with { Tick = tick, Item = (ulong)item, Sequence = sequence });
                effects.Advance(tick);
            }
            var metrics = effects.ProjectileMetrics(flight.Profile);
            Assert.That(metrics.Active, Is.EqualTo(300));
            Assert.That(metrics.Dropped, Is.Zero);
            effects.Advance(330 + plan.FlightDurationTicks);
            Assert.That(effects.ProjectileMetrics(flight.Profile).Active, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void WarmedHeavyWeaponBurstsReuseVisualsWithoutAllocations()
    {
        const int players = 10;
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var flight = Flight(session);
            var count = players * 3;
            void Burst(int sequence)
            {
                var tick = sequence * 30;
                for (var item = 1; item <= count; item++)
                    effects.EnqueueProjectile(flight with { Tick = tick, Item = (ulong)item, Sequence = sequence });
                effects.Advance(tick);
                for (var item = 1; item <= count; item++)
                    effects.EnqueueProjectile(flight with { Tick = tick + 29, Item = (ulong)item, Sequence = sequence,
                        Kind = ProjectileEventKind.Impact, Normal = Vector2.Left });
                effects.Advance(tick + 29);
            }
            for (var i = 1; i <= 5; i++) Burst(i);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 6; i <= 25; i++) Burst(i);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            var projectiles = effects.ProjectileMetrics(flight.Profile);
            Assert.That(allocated, Is.Zero);
            Assert.That(projectiles.Active, Is.Zero);
            Assert.That(projectiles.HighWater, Is.EqualTo(count));
            Assert.That(projectiles.Dropped, Is.Zero);
            Assert.That(effects.ImpactMetrics(flight.Profile).Dropped, Is.Zero);
            Assert.That(effects.QueueDrops, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [TestCase("smg_standard", 9, 15)]
    [TestCase("smg_standard", 9, 60)]
    [TestCase("laser_standard", 3, 15)]
    [TestCase("plasma_standard", 3, 15)]
    public void SynchronizedPlayerBurstsStayBounded(string id, int weapons, int shotsPerSecond)
    {
        const int players = 10;
        var profile = GameplayDefinitions.Current.WeaponPresentations.GetById(id).Index;
        var cadence = new WeaponCadence();
        var session = Guid.NewGuid();
        var effects = Create(session);
        try
        {
            var template = Shot(session, profile);
            void Advance(int tick)
            {
                if (cadence.TryAccept(tick, shotsPerSecond, true))
                    for (var item = 1; item <= players * weapons; item++)
                        effects.Enqueue(template with { Tick = tick, Item = (ulong)item, Sequence = cadence.Sequence });
                effects.Advance(tick);
            }

            for (var tick = 1; tick <= 120; tick++) Advance(tick);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 121; tick <= 240; tick++) Advance(tick);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
            var muzzle = effects.MuzzleMetrics(profile);
            var tracer = effects.TracerMetrics(profile);
            var impact = effects.ImpactMetrics(profile);
            var shield = effects.ShieldMetrics;
            Assert.That(effects.QueueHighWater, Is.EqualTo(players * weapons));
            Assert.That(muzzle.HighWater, Is.LessThanOrEqualTo(muzzle.Capacity));
            Assert.That(tracer.HighWater, Is.LessThanOrEqualTo(tracer.Capacity));
            Assert.That(impact.HighWater, Is.LessThanOrEqualTo(impact.Capacity));
            Assert.That(shield.HighWater, Is.LessThanOrEqualTo(shield.Capacity));
            Assert.That(effects.QueueDrops, Is.Zero);
            Assert.That(effects.IdentityDrops, Is.Zero);
            if (shotsPerSecond == 60) Assert.That(impact.Dropped, Is.GreaterThan(0));
            else
            {
                Assert.That(muzzle.Dropped, Is.Zero);
                Assert.That(tracer.Dropped, Is.Zero);
                Assert.That(impact.Dropped, Is.Zero);
                Assert.That(shield.Dropped, Is.Zero);
            }
        }
        finally { effects.Free(); }
    }
}
