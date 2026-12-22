using Newtonsoft.Json.Linq;

namespace sMPGWM.Tests.MovementSystem;

public sealed class MassClassDefinitionTests
{
    [Test]
    public void BoundariesUseTheSamePrecisionAsMovementSnapshots()
    {
        var classes = GameplayTestData.Load().MassClasses;
        var veryLight = classes.Resolve(0, out var light);
        Assert.That(veryLight.Id, Is.EqualTo("very_light"));
        Assert.That(classes.Resolve(float.BitDecrement(460)), Is.SameAs(veryLight));
        Assert.That(classes.Resolve(460, out var medium), Is.SameAs(light));
        Assert.That(light!.Id, Is.EqualTo("light"));
        Assert.That(classes.Resolve(float.BitDecrement(500)), Is.SameAs(light));
        Assert.That(classes.Resolve(500, out var heavy), Is.SameAs(medium));
        Assert.That(classes.Resolve(float.BitDecrement(540)), Is.SameAs(medium));
        Assert.That(classes.Resolve(540, out var veryHeavy), Is.SameAs(heavy));
        Assert.That(classes.Resolve(float.BitDecrement(580)), Is.SameAs(heavy));
        Assert.That(classes.Resolve(580, out var last), Is.SameAs(veryHeavy));
        Assert.That(last, Is.Null);
        Assert.That(classes.Resolve(float.MaxValue / 2), Is.SameAs(veryHeavy));
    }

    [Test]
    public void ModsCanChooseClassCountNamesFractionalThresholdsAndIndependentFactors()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "mass_classes.yml") return;
            var rows = (JArray)document["MassClasses"]!;
            rows.Add(new JObject
            {
                ["Id"] = "ultra_heavy", ["MinMass"] = 600.25, ["RotationFactor"] = .12,
                ["AccelerationFactor"] = .67, ["BrakingFactor"] = .73
            });
        });
        var current = data.MassClasses.Resolve(600.24f, out var next);
        Assert.That(current.Id, Is.EqualTo("very_heavy"));
        Assert.That(data.MassClasses.Resolve(600.25f), Is.SameAs(next));
        Assert.That(next!.DisplayName, Is.EqualTo("Ultra Heavy"));
        Assert.That(next.RotationFactor, Is.EqualTo(.12f));
        Assert.That(next.AccelerationFactor, Is.EqualTo(.67f));
        Assert.That(next.BrakingFactor, Is.EqualTo(.73f));
    }

    [Test]
    public void InvalidThresholdsAndFactorsIdentifyTheSourceFile()
    {
        Reject(0, "MinMass", 1);
        Reject(3, "MinMass", 499);
        Reject(3, "MinMass", 500.000001); // Collides with 500 at snapshot precision.
        Reject(1, "RotationFactor", 0);
        Reject(1, "AccelerationFactor", 1.01);
        Reject(1, "BrakingFactor", 1e-50);
        Reject(1, "Id", "very_light");

        static void Reject(int index, string field, object value)
        {
            var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
            {
                if (file == "mass_classes.yml") document["MassClasses"]![index]![field] = JToken.FromObject(value);
            }), $"{field} = {value}");
            Assert.That(error!.Message, Does.Contain("mass_classes.yml"));
        }
    }
}
