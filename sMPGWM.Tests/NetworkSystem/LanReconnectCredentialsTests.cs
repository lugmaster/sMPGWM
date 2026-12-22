using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class LanReconnectCredentialsTests
{
    private string _path = null!;

    [SetUp]
    public void SetUp() => _path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    [TearDown]
    public void TearDown() => File.Delete(_path);

    [Test]
    public void OnePrivateIdPersistsAcrossWorldsAndRejoins()
    {
        var world = Guid.NewGuid();
        var first = LanReconnectCredentials.ForWorld(_path, world);
        var saved = File.ReadAllText(_path);
        Assert.That(saved, Has.Length.EqualTo(64));
        Assert.That(first, Is.Not.EqualTo(Convert.FromHexString(saved)));
        Assert.That(LanReconnectCredentials.AccountKey(first), Does.Not.Contain(Convert.ToHexString(first)));
        for (var i = 0; i < 20; i++)
            Assert.That(LanReconnectCredentials.ForWorld(_path, Guid.NewGuid()), Is.Not.EqualTo(first));
        Assert.That(LanReconnectCredentials.ForWorld(_path, world), Is.EqualTo(first));
        Assert.That(File.ReadAllText(_path), Is.EqualTo(saved));
        File.Delete(_path);
        Assert.That(LanReconnectCredentials.ForWorld(_path, world), Is.Not.EqualTo(first));
    }

    [Test]
    public void ConcurrentFirstJoinsUseTheSameId()
    {
        var world = Guid.NewGuid();
        var credentials = new byte[8][];
        Parallel.For(0, credentials.Length, i => credentials[i] = LanReconnectCredentials.ForWorld(_path, world));
        var saved = LanReconnectCredentials.ForWorld(_path, world);
        foreach (var credential in credentials) Assert.That(credential, Is.EqualTo(saved));
    }

    [TestCase(0, '0', typeof(InvalidDataException))]
    [TestCase(63, 'A', typeof(InvalidDataException))]
    [TestCase(64, 'Z', typeof(FormatException))]
    [TestCase(65, 'B', typeof(IOException))]
    public void MalformedIdentityIsNeverOverwritten(int length, char value, Type failure)
    {
        var original = new string(value, length);
        File.WriteAllText(_path, original);
        Assert.Throws(failure, () => LanReconnectCredentials.ForWorld(_path, Guid.NewGuid()));
        Assert.That(File.ReadAllText(_path), Is.EqualTo(original));
    }

    [TestCase(0)]
    [TestCase(31)]
    [TestCase(33)]
    public void HostRejectsMissingOrWrongSizedCredentials(int length) =>
        Assert.Throws<InvalidOperationException>(() => LanReconnectCredentials.AccountKey(new byte[length]));

    [Test]
    public void MissingWorldDoesNotCreateAnIdentity()
    {
        Assert.Throws<ArgumentException>(() => LanReconnectCredentials.ForWorld(_path, Guid.Empty));
        Assert.That(File.Exists(_path), Is.False);
    }
}
