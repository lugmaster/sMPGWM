using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

internal sealed class CelestialTextureBaker : IDisposable
{
    private readonly SubViewport _viewport;
    private readonly Control[] _sources;
    private readonly ShaderMaterial[][] _materials;
    private readonly UniverseOrbDefinition[] _orbs;
    private Control? _active;
    public long TextureBytes { get; private set; }

    public CelestialTextureBaker(Node parent, UniverseOrbDefinition[] orbs, int resolution)
    {
        TextureBytes = resolution * resolution * 4L;
        _orbs = orbs;
        _sources = new Control[orbs.Length];
        _materials = new ShaderMaterial[orbs.Length][];
        _viewport = new SubViewport
        {
            Size = new Vector2I(resolution, resolution), TransparentBg = true, Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest
        };
        try
        {
            parent.AddChild(_viewport);
            for (var index = 0; index < orbs.Length; index++)
            {
                var orb = orbs[index];
                var packed = ResourceLoader.Load<PackedScene>(orb.ScenePath)
                    ?? throw new InvalidOperationException("Missing celestial scene: " + orb.ScenePath);
                var planet = packed.Instantiate<Control>();
                var holder = new Node2D { Scale = Vector2.One * (resolution / (float)orb.SourceResolution) };
                _viewport.AddChild(holder);
                holder.AddChild(planet);
                _sources[index] = planet;
                var materials = new List<ShaderMaterial>();
                foreach (var child in planet.GetChildren())
                {
                    if (child is Control control) control.MouseFilter = Control.MouseFilterEnum.Ignore;
                    if (child is not CanvasItem item || item.Material == null) continue;
                    item.Material = (Material)item.Material.Duplicate();
                    if (item.Material is ShaderMaterial material) materials.Add(material);
                }
                _materials[index] = materials.ToArray();
                planet.Set("override_time", true);
                var extent = (float)planet.Get("relative_scale").AsDouble();
                var bodyPixels = orb.SourceResolution / extent;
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
                foreach (var layer in orb.Layers) planet.GetNode<CanvasItem>(layer.Key).Visible = layer.Value;
                planet.MouseFilter = Control.MouseFilterEnum.Ignore;
                planet.SetProcess(false);
                planet.Visible = false;
            }
        }
        catch { Dispose(); throw; }
    }

    public void Resize(int resolution)
    {
        if (resolution < 1) throw new ArgumentOutOfRangeException(nameof(resolution));
        if (_viewport.Size.X == resolution) return;
        _viewport.Size = new Vector2I(resolution, resolution);
        TextureBytes = resolution * resolution * 4L;
    }

    public void Begin(UniverseBody body)
    {
        if (_active != null) _active.Visible = false;
        _active = _sources[body.OrbIndex];
        _active.GetParent<Node2D>().Scale = Vector2.One * (_viewport.Size.X / (float)_orbs[body.OrbIndex].SourceResolution);
        _active.Visible = true;
        _active.Call("set_seed", body.SurfaceSeed);
        _active.Call("set_rotates", body.Rotation);
        _active.Call("set_light", body.FullLight ? Vector2.One * 0.5f : body.LightOrigin);
        _active.Call("set_custom_time", body.FrameIndex / 9.0);
        foreach (var material in _materials[body.OrbIndex])
            material.SetShaderParameter("smpgwm_full_light", body.FullLight);
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    public ImageTexture Complete()
    {
        using var image = _viewport.GetTexture().GetImage();
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        return ImageTexture.CreateFromImage(image);
    }

    public void Dispose()
    {
        _viewport.Free();
        foreach (var materials in _materials)
        {
            if (materials == null) continue;
            foreach (var material in materials) material.Dispose();
        }
    }
}
