using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidFieldAdmissionHistoryTests
{
    [Test]
    public void AdmissionCannotExpandOrRelocateAnAdvertisedField()
    {
        var descriptor = new AsteroidFieldRecord(7, 0, new(100, 200), 150) { Radius = 5000, SystemId = 0 };
        AsteroidFieldRecord[] expected = [descriptor];
        Assert.That(AsteroidPopulationValidator.MatchesDescriptor(descriptor, expected), Is.True);
        Assert.That(AsteroidPopulationValidator.MatchesDescriptor(descriptor with { Radius = float.MaxValue }, expected), Is.False);
        Assert.That(AsteroidPopulationValidator.MatchesDescriptor(descriptor with { Center = new(0, 0) }, expected), Is.False);
        Assert.That(AsteroidPopulationValidator.MatchesDescriptor(descriptor with { InstanceCount = 151 }, expected), Is.False);
        Assert.That(AsteroidPopulationValidator.MatchesDescriptor(descriptor with { FieldId = 8 }, expected), Is.False);
    }

    [Test]
    public void DelayedBeginCannotRecreateFieldAfterLeave()
    {
        var history = new AsteroidFieldAdmissionHistory();
        Assert.That(history.TryBegin(7, 1, 10, 0, true), Is.True);
        history.Leave(7, 12);
        Assert.That(history.TryBegin(7, 1, 10, 0, true), Is.False);
        Assert.That(history.TryBegin(7, 1, 11, 0, true), Is.False);
        Assert.That(history.TryBegin(7, 1, 13, 0, true), Is.True);
    }

    [Test]
    public void ReplacementRejectsOldGenerationEvenWithNewerEpoch()
    {
        var history = new AsteroidFieldAdmissionHistory();
        Assert.That(history.TryBegin(7, 2, 10, 0, true), Is.True);
        Assert.That(history.TryBegin(7, 2, 10, 0, true), Is.False);
        Assert.That(history.TryBegin(7, 1, 11, 0, true), Is.False);
        history.Leave(7, 12);
        Assert.That(history.TryBegin(7, 1, 13, 0, true), Is.False);
        Assert.That(history.TryBegin(7, 2, 13, 0, true), Is.True);
        history.Clear();
        Assert.That(history.TryBegin(7, 1, 1, 0, true), Is.True);
    }

    [Test]
    public void DelayedFirstBeginCannotRecreateFieldExcludedByNewerInterest()
    {
        var history = new AsteroidFieldAdmissionHistory();
        Assert.That(history.TryBegin(7, 1, 10, 12, false), Is.False);
        Assert.That(history.TryBegin(7, 1, 12, 12, false), Is.False);
        Assert.That(history.TryBegin(7, 1, 13, 12, false), Is.True,
            "A new admission can precede its interest declaration.");
    }

    [Test]
    public void ExpectedFieldCanArriveAfterItsInterestDeclaration()
    {
        var history = new AsteroidFieldAdmissionHistory();
        Assert.That(history.TryBegin(7, 1, 10, 12, true), Is.True);
        history.Leave(7, 14);
        Assert.That(history.TryBegin(7, 1, 10, 16, true), Is.False);
        Assert.That(history.TryBegin(7, 1, 15, 16, true), Is.True);
    }

}
