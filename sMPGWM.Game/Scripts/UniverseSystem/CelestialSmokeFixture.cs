using Godot;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Scripts.UniverseSystem;

// TEST-SUPPORT-CLASS: UNIVERSE-CELESTIAL-GRAPHICS-001
// Tests: sMPGWM.Tests.UniverseSystem.CelestialProcessTests
// Tests: sMPGWM.Tests/UniverseSystem/celestial_smoke.gd
public partial class CelestialSmokeFixture : Node
{
    private UniverseManifest _manifest = null!;

    public override void _Ready()
    {
        _manifest = UniverseGenerator.GenerateDefault();
        var presenter = new CelestialPresenter
        {
            Name = "Presenter",
            LayerOrder = new SpaceLayerOrder(new SpaceLayer { Name = "Celestials", IsCelestial = true })
        };
        presenter.Configure(_manifest);
        AddChild(presenter);
    }

    public int BodyCount() => _manifest.Bodies.Length;
    public Vector2 BodyPosition(int index) => _manifest.Bodies[index].Position;
}
