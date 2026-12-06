using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EconomySystem;

public sealed class CurrencyTransferTests
{
    [Test]
    public void TransferPublishesBothBalancesTogetherAndRejectsObserverReentrancy()
    {
        var service = new CurrencyTransferService(new ItemStore());
        var payer = new CurrencyAccount(1, 25);
        var receiver = new CurrencyAccount(2, 0);
        var observed = 0;
        payer.Changed += () =>
        {
            observed++;
            Assert.That(payer.Balance, Is.Zero);
            Assert.That(receiver.Balance, Is.EqualTo(25));
            Assert.That(payer.Revision, Is.EqualTo(1));
            Assert.That(receiver.Revision, Is.EqualTo(1));
            Assert.That(service.Transfer(receiver, payer, 1), Is.False);
        };
        Assert.That(service.Transfer(payer, receiver, 25), Is.True);
        Assert.That(observed, Is.EqualTo(1));
    }

    [Test]
    public void InvalidTransfersNeverChangeEitherAccount()
    {
        var service = new CurrencyTransferService(new ItemStore());
        var payer = new CurrencyAccount(1, 25);
        var receiver = new CurrencyAccount(2, long.MaxValue);
        Assert.That(service.Transfer(payer, receiver, 1), Is.False);
        Assert.That(service.Transfer(payer, receiver, 26), Is.False);
        Assert.That(service.Transfer(payer, receiver, 0), Is.False);
        Assert.That(service.Transfer(payer, receiver, -1), Is.False);
        Assert.That(service.Transfer(payer, payer, 1), Is.False);
        Assert.That(payer.Balance, Is.EqualTo(25));
        Assert.That(receiver.Balance, Is.EqualTo(long.MaxValue));
        Assert.That(payer.Revision, Is.Zero);
        Assert.That(receiver.Revision, Is.Zero);
    }

    [Test]
    public void ReplicaRejectsOlderConflictingAndNegativeValues()
    {
        var account = new CurrencyAccount(1, 1000);
        Assert.That(account.CanApply(1000, 0), Is.True);
        Assert.That(account.CanApply(0, 0), Is.False);
        Assert.That(account.CanApply(-1, 1), Is.False);
        Assert.That(account.CanApply(0, long.MaxValue), Is.False);
        Assert.That(account.CanApply(0, 1), Is.True);
        account.InstallReplica(0, 1);
        Assert.That(account.CanApply(1000, 0), Is.False);
        Assert.That(account.CanApply(1000, 1), Is.False);
    }
    [Test]
    public void ObserverFailureKeepsCommittedBalancesAndPublishesTheOtherAccount()
    {
        var service = new CurrencyTransferService(new ItemStore());
        var payer = new CurrencyAccount(1, 25);
        var receiver = new CurrencyAccount(2, 0);
        var observed = false;
        payer.Changed += () => throw new InvalidOperationException("Observer failure");
        receiver.Changed += () => observed = true;
        Assert.Throws<InvalidOperationException>(() => service.Transfer(payer, receiver, 10));
        Assert.That(observed, Is.True);
        Assert.That(payer.Balance, Is.EqualTo(15));
        Assert.That(receiver.Balance, Is.EqualTo(10));
        Assert.That(payer.Revision, Is.EqualTo(1));
        Assert.That(receiver.Revision, Is.EqualTo(1));
    }

}
