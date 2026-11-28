using System.Text;
using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

// TEMPORARY-TEST: UNIVERSE-PRECISION-EXPLORATION-001
// Remove once universe size and parallax settings are stable.
[Category("UniverseExploration")]
public sealed class UniversePrecisionExplorationTests
{
    [Test]
    public void FloatCoordinateAndPresenterArithmeticPrecisionSweep()
    {
        var report = new StringBuilder("coordinate,factor,coordinate_ulp,one_unit_actual,slow_frame_actual,flight_frame_actual,flight_tick_actual,slow_frame_error,flight_frame_error,flight_tick_error,max_relative_projection_error,max_camera_inverse_error,max_screen_error\n");
        var screenCenter = new Vector2(640, 360);
        var basis = new Transform2D(0.7f, Vector2.Zero).Scaled(new Vector2(1.5f, 0.8f));
        for (var exponent = 16; exponent <= 29; exponent++)
        {
            var coordinate = MathF.Pow(2, exponent);
            var ulp = MathF.BitIncrement(coordinate) - coordinate;
            var one = (coordinate + 1) - coordinate;
            var slow = (coordinate + 1f / 60) - coordinate;
            var flight = (coordinate + 700f / 60) - coordinate;
            var tick = (coordinate + 700f / 30) - coordinate;
            Assert.That(ulp, Is.EqualTo(MathF.Pow(2, exponent - 23)));
            if (exponent <= 23) Assert.That(one, Is.EqualTo(1));
            if (exponent >= 24) Assert.That(one, Is.Zero);
            if (exponent >= 19) Assert.That(slow, Is.Zero);
            if (exponent >= 28) Assert.That(flight, Is.Zero);
            foreach (var factor in new[] { 0.4f, 0.41f, 0.6f, 1f })
            {
                var relativeError = 0d;
                var inverseError = 0d;
                var screenError = 0d;
                foreach (var offset in new[] { 0d, 0.125, 0.5, 1, 7.25, 127.75 })
                {
                    var camera = new Vector2((float)(coordinate + offset), (float)(coordinate + offset * 0.7));
                    var body = new Vector2((float)(coordinate + offset + 3260), (float)(coordinate + offset * 0.7 + 125.25));
                    var transform = basis;
                    transform.Origin = screenCenter - basis.BasisXform(camera);
                    var recoveredCamera = transform.AffineInverse() * screenCenter;
                    var relative = body * factor - recoveredCamera * factor;
                    var expectedX = ((double)body.X - camera.X) * factor;
                    var expectedY = ((double)body.Y - camera.Y) * factor;
                    relativeError = Math.Max(relativeError, Distance(relative.X - expectedX, relative.Y - expectedY));
                    inverseError = Math.Max(inverseError, Distance((double)recoveredCamera.X - camera.X, (double)recoveredCamera.Y - camera.Y));
                    var screen = screenCenter + transform.BasisXform(relative);
                    var idealX = screenCenter.X + (double)basis.X.X * expectedX + (double)basis.Y.X * expectedY;
                    var idealY = screenCenter.Y + (double)basis.X.Y * expectedX + (double)basis.Y.Y * expectedY;
                    screenError = Math.Max(screenError, Distance(screen.X - idealX, screen.Y - idealY));
                    Assert.That(screen.IsFinite(), Is.True, "Loss of precision is distinct from float overflow.");
                }
                report.AppendLine(FormattableString.Invariant($"{coordinate:R},{factor:R},{ulp:R},{one:R},{slow:R},{flight:R},{tick:R},{Math.Abs(slow - 1d / 60):F9},{Math.Abs(flight - 700d / 60):F9},{Math.Abs(tick - 700d / 30):F9},{relativeError:F9},{inverseError:F9},{screenError:F9}"));
            }
        }
        SaveReport("precision-exploration.csv", report);
    }

    [Test]
    [Category("Godot")]
    public void ActualCameraLimitsAndCanvasTransformPrecisionSweep()
    {
        var viewport = new SubViewport { Size = new Vector2I(1280, 720) };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        var report = new StringBuilder("limits,coordinate,zoom_x,zoom_y,rotation,factor,camera_center_error,inverse_center_error,body_center_screen_error,presenter_center_screen_error,limit_right,limit_bottom\n");
        try
        {
            var camera = new Camera2D { IgnoreRotation = false };
            viewport.AddChild(camera);
            camera.MakeCurrent();
            var center = (Vector2)viewport.Size / 2;
            foreach (var expanded in new[] { false, true })
            {
                if (expanded)
                {
                    camera.LimitLeft = int.MinValue;
                    camera.LimitTop = int.MinValue;
                    camera.LimitRight = int.MaxValue;
                    camera.LimitBottom = int.MaxValue;
                }
                foreach (var coordinate in new[] { 65536f, 262144f, 524288f, 1048576f, 2097152f, 4194304f, 8388608f, 9999000f, 10001000f, 16777216f, 33554432f, 67108864f, 134217728f, 268435456f, 536870912f })
                foreach (var rotated in new[] { false, true })
                {
                    camera.Position = new Vector2(coordinate, coordinate);
                    camera.Zoom = rotated ? new Vector2(1.5f, 0.8f) : Vector2.One;
                    camera.Rotation = rotated ? 0.7f : 0;
                    camera.ForceUpdateScroll();
                    var transform = viewport.CanvasTransform;
                    var actualCenter = camera.GetScreenCenterPosition();
                    var recoveredCenter = transform.AffineInverse() * center;
                    var cameraError = Distance((double)actualCenter.X - coordinate, (double)actualCenter.Y - coordinate);
                    var inverseError = Distance((double)recoveredCenter.X - actualCenter.X, (double)recoveredCenter.Y - actualCenter.Y);
                    var centeredScreen = transform * camera.Position;
                    var bodyError = Distance((double)centeredScreen.X - center.X, (double)centeredScreen.Y - center.Y);
                    Assert.That(transform.IsFinite(), Is.True);
                    if (!rotated && !expanded && coordinate > camera.LimitRight)
                        Assert.That(actualCenter.X, Is.LessThan(coordinate), "Default camera limits clamp before float overflow.");
                    if (!rotated && expanded)
                        Assert.That(cameraError, Is.LessThanOrEqualTo(64), "Expanded limits isolate arithmetic precision from clamping.");
                    foreach (var factor in new[] { 0.4f, 0.41f, 0.6f, 1f })
                    {
                        var relative = camera.Position * factor - recoveredCenter * factor;
                        var presenterScreen = center + transform.BasisXform(relative);
                        var presenterError = Distance((double)presenterScreen.X - center.X, (double)presenterScreen.Y - center.Y);
                        report.AppendLine(FormattableString.Invariant($"{(expanded ? "expanded" : "default")},{coordinate:R},{camera.Zoom.X:R},{camera.Zoom.Y:R},{camera.Rotation:R},{factor:R},{cameraError:F9},{inverseError:F9},{bodyError:F9},{presenterError:F9},{camera.LimitRight},{camera.LimitBottom}"));
                    }
                }
            }
            SaveReport("precision-camera-exploration.csv", report);
        }
        finally { viewport.Free(); }
    }

    private static double Distance(double x, double y) => Math.Sqrt(x * x + y * y);

    [Test]
    [Category("Godot")]
    public void NetworkCoordinateBudgetIsSeparateFromFloatAndCameraLimits()
    {
        var generated = UniverseGenerator.GenerateDefault();
        const float boundary = 100_000_000;
        foreach (var width in new[] { MathF.BitDecrement(boundary), boundary, MathF.BitIncrement(boundary) })
        {
            var source = generated with { Bounds = new Vector2(width, generated.Bounds.Y) };
            using var payload = UniverseManifestCodec.Encode(source);
            var accepted = UniverseManifestCodec.TryRead(payload, source, out _);
            Assert.That(accepted, Is.EqualTo(width <= boundary));
            TestContext.Progress.WriteLine(FormattableString.Invariant($"Network bounds probe: {width:R} units, accepted={accepted}."));
        }
    }

    private static void SaveReport(string name, StringBuilder report)
    {
        var repository = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var artifacts = Path.Combine(repository, "artifacts/universe");
        Directory.CreateDirectory(artifacts);
        var path = Path.Combine(artifacts, name);
        File.WriteAllText(path, report.ToString());
        TestContext.Progress.WriteLine("Exploratory precision measurements: " + path);
        TestContext.AddTestAttachment(path);
    }
}
