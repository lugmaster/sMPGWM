using System;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public static class CelestialTextureFactory
{
    public static int Resolution(UniverseBody body) => body.Role == UniverseBodyRole.Sun ? 1024 : 512;

    public static SubViewport Create(Node parent, UniverseBody body, UniverseOrbDefinition orb)
    {
        var resolution = Resolution(body);
        var viewport = new SubViewport
        {
            Name = "CelestialTexture" + body.Id,
            Size = new Vector2I(resolution, resolution),
            TransparentBg = true,
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest
        };
        Control? planet = null;
        try
        {
            var packed = ResourceLoader.Load<PackedScene>(orb.ScenePath) ?? throw new InvalidOperationException("Missing celestial scene: " + orb.ScenePath);
            planet = packed.Instantiate<Control>();
            // Packed scenes share materials unless each body owns its shader state.
            foreach (var child in planet.GetChildren())
                if (child is CanvasItem item && item.Material != null) item.Material = (Material)item.Material.Duplicate();
            planet.Set("override_time", true);
            var holder = new Node2D { Scale = Vector2.One * (resolution / (float)orb.SourceResolution) };
            parent.AddChild(viewport);
            viewport.AddChild(holder);
            holder.AddChild(planet);
            var extent = (float)planet.Get("relative_scale").AsDouble();
            var bodyPixels = orb.SourceResolution / extent;
            planet.Call("set_seed", body.SurfaceSeed);
            planet.Call("set_pixels", bodyPixels);
            planet.Position = Vector2.One * bodyPixels * 0.5f * (extent - 1);
            planet.Call("set_dither", orb.Dither);
            foreach (var group in orb.PaletteGroups)
            {
                var layer = planet.GetNode<CanvasItem>(group.Node);
                var colors = new Color[group.Count];
                for (var i = 0; i < colors.Length; i++) colors[i] = new Color(orb.Colors[group.Offset + i]);
                ((ShaderMaterial)layer.Material).SetShaderParameter(group.Uniform, colors);
            }
            planet.Call("set_rotates", body.Rotation);
            planet.Call("set_light", body.FullLight ? Vector2.One * 0.5f : body.LightOrigin);
            foreach (var layer in orb.Layers) planet.GetNode<CanvasItem>(layer.Key).Visible = layer.Value;
            foreach (var child in planet.GetChildren())
            {
                if (child is Control control) control.MouseFilter = Control.MouseFilterEnum.Ignore;
                if (child is CanvasItem item && item.Material is ShaderMaterial material)
                    material.SetShaderParameter("smpgwm_full_light", body.FullLight);
            }
            planet.MouseFilter = Control.MouseFilterEnum.Ignore;
            planet.SetProcess(false);
            planet.Call("set_custom_time", body.FrameIndex / 9.0);
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            return viewport;
        }
        catch
        {
            if (planet != null && planet.GetParent() == null) planet.Free();
            viewport.Free();
            throw;
        }
    }
}
