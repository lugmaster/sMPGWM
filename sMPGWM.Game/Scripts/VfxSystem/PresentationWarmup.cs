using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal static class PresentationWarmup
{
    // Draw once behind the loading screen without advancing live pools or playing sounds.
    internal static SubViewport Start(Node parent, ShipPresentation? ship)
    {
        var viewport = new SubViewport
        {
            Size = new(64, 64), World2D = new World2D(), Disable3D = true, TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once
        };
        try
        {
            var layer = new Node2D { Position = new(32, 32) };
            viewport.AddChild(layer);
            if (ship != null)
            {
                layer.AddChild(new Sprite2D { Texture = ship.Sprite.Texture, Material = ship.Sprite.Material });
                layer.AddChild(new Sprite2D { Texture = ship.Shield.Texture, Material = ship.Shield.Material });
            }
            var engine = GamePlayProvider.CreateThruster();
            layer.AddChild(engine);
            var flame = engine.GetNode<ColorRect>("Flame");
            flame.Show();
            flame.SetInstanceShaderParameter("throttle", Vector3.Right);
            engine.GetNode<GpuParticles2D>("Sparks").Emitting = true;
            layer.AddChild(new ShieldFlash());

            var assets = VfxAssetProvider.Current;
            var drones = new DroneBatch(layer, assets, 1);
            drones.Add(new(16, 0), Vector2.Right, 32, Colors.Green, 1, .3f, 0);
            drones.Flush();
            var kit = assets.KitParticles.CreateEmitter();
            kit.Preprocess = .3;
            layer.AddChild(kit);
            kit.Emitting = true;
            var cloud = assets.DisruptiveExplosion.CreateCloud();
            cloud.Scale = Vector2.One * 64;
            layer.AddChild(cloud);
            var lightning = assets.DisruptiveExplosion.CreateLightning();
            layer.AddChild(lightning);
            lightning.Emitting = true;
            layer.AddChild(new Sprite2D { Texture = assets.PurgeSparkle, Hframes = PurgePresentation.Frames });
            for (var i = 0; i < assets.WeaponProfileCount; i++)
            {
                var profile = assets.GetWeaponProfile(i);
                AddSprite(profile.Muzzle);
                AddSprite(profile.Tracer ?? profile.Projectile!);
                if (profile.Impact != null) AddSprite(profile.Impact);
            }
            foreach (var explosion in assets.Explosions)
                layer.AddChild(new Sprite2D { Texture = explosion.Texture });
            for (var i = 0; i < assets.ToolProfileCount; i++)
                layer.AddChild(new Polygon2D
                {
                    Material = assets.GetToolProfile(i).Material,
                    Polygon = [new(-16, -6), new(16, -6), new(16, 6), new(-16, 6)]
                });
            parent.AddChild(viewport);
            return viewport;

            void AddSprite(PreparedWeaponSprite sprite)
            {
                var sample = sprite.CreateSprite();
                sample.Offset = Vector2.Zero;
                layer.AddChild(sample);
            }
        }
        catch { viewport.Free(); throw; }
    }
}
