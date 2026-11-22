using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using Loader = sMPGWM.Scripts.FileLoadingSystem.FileLoader;

namespace sMPGWM.Tests.FileLoader;

[Category("Godot")]
public sealed class BoundedYamlTests
{
    [TestCase("default")]
    [TestCase("override")]
    [TestCase("schema")]
    public void EveryActualSourceReadEnforcesTheByteLimit(string oversized)
    {
        var folder = "res://bounded-yaml-" + Guid.NewGuid().ToString("N");
        var directory = ProjectSettings.GlobalizePath(folder);
        Directory.CreateDirectory(directory);
        var defaults = folder + "/defaults.yml";
        var schema = folder + "/schema.yml";
        var user = "user://bounded-yaml-" + Guid.NewGuid().ToString("N") + "/override.yml";
        var userDirectory = Path.GetDirectoryName(ProjectSettings.GlobalizePath(user))!;
        Directory.CreateDirectory(userDirectory);
        var reload = typeof(GameConfig).GetProperty(nameof(GameConfig.ReloadConfigOnStart))!;
        var previous = GameConfig.ReloadConfigOnStart;
        try
        {
            reload.SetValue(null, oversized != "override");
            File.WriteAllText(ProjectSettings.GlobalizePath(defaults), oversized == "default" ? new string('x', 129) : "value: 7");
            File.WriteAllText(ProjectSettings.GlobalizePath(schema), oversized == "schema" ? new string('x', 129) : "type: object");
            File.WriteAllText(ProjectSettings.GlobalizePath(user), oversized == "override" ? new string('x', 129) : "value: 3");
            var error = Assert.Throws<InvalidOperationException>(() => Loader.LoadYamlBounded(user, defaults, schema, 128));
            Assert.That(error!.Message, Does.Contain("128 bytes"));
            Assert.That(error.Message, Does.Contain(oversized == "default" ? defaults : oversized == "schema" ? schema : user));
        }
        finally
        {
            reload.SetValue(null, previous);
            File.Delete(ProjectSettings.GlobalizePath(defaults));
            File.Delete(ProjectSettings.GlobalizePath(schema));
            File.Delete(ProjectSettings.GlobalizePath(user));
            Directory.Delete(directory);
            Directory.Delete(userDirectory);
        }
    }

    [Test]
    public void BoundedLoaderKeepsOverrideAndForcedReloadConventions()
    {
        var folder = "user://bounded-yaml-" + Guid.NewGuid().ToString("N");
        var directory = ProjectSettings.GlobalizePath(folder);
        Directory.CreateDirectory(directory);
        var defaults = folder + "/defaults.yml";
        var schema = folder + "/schema.yml";
        var user = folder + "/override.yml";
        var reload = typeof(GameConfig).GetProperty(nameof(GameConfig.ReloadConfigOnStart))!;
        var previous = GameConfig.ReloadConfigOnStart;
        try
        {
            File.WriteAllText(ProjectSettings.GlobalizePath(defaults), "value: 7");
            File.WriteAllText(ProjectSettings.GlobalizePath(schema), "type: object");
            reload.SetValue(null, false);
            Assert.That((int)Loader.LoadYamlBounded(user, defaults, schema, 128)["value"]!, Is.EqualTo(7));
            File.WriteAllText(ProjectSettings.GlobalizePath(user), "value: 3");
            Assert.That((int)Loader.LoadYamlBounded(user, defaults, schema, 128)["value"]!, Is.EqualTo(3));
            reload.SetValue(null, true);
            Assert.That((int)Loader.LoadYamlBounded(user, defaults, schema, 128)["value"]!, Is.EqualTo(7));
        }
        finally
        {
            reload.SetValue(null, previous);
            File.Delete(ProjectSettings.GlobalizePath(defaults));
            File.Delete(ProjectSettings.GlobalizePath(schema));
            File.Delete(ProjectSettings.GlobalizePath(user));
            Directory.Delete(directory);
        }
    }
}
