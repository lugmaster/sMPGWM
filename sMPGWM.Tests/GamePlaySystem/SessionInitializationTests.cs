using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Tests.GamePlaySystem;

public class SessionInitializationTests
{
    [Test]
    public async Task StoppedPreparationCannotPublishReadiness()
    {
        var completion = new TaskCompletionSource();
        var coordinator = new SessionCoordinator(() => Assert.Fail("Stopped preparation activated"), Assert.Fail, _ => { });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        var token = default(System.Threading.CancellationToken);
        var preparation = coordinator.SessionInitialization.PrepareAsteroidAssets((progress, cancellation) =>
        {
            token = cancellation;
            progress(12, 208);
            return completion.Task;
        });
        Assert.That(coordinator.SessionInitialization.Stage, Is.EqualTo(SessionInitializationStage.PreparingAsteroidAssets));
        Assert.That(coordinator.SessionInitialization.Progress.Text, Does.Contain("12/208"));
        coordinator.Stop();
        Assert.That(token.IsCancellationRequested, Is.True);
        completion.SetResult();
        await preparation;
        Assert.That(coordinator.SessionInitialization.Stage, Is.EqualTo(SessionInitializationStage.Stopped));
    }

    [Test]
    public void ConstructionRequiresPreparedAsteroidAssets()
    {
        var failures = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, failures.Add, _ => { });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.Start(_ => Assert.Fail("World constructed before asteroid readiness"));
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Stopped));
    }

    [Test]
    public void ActivationRequiresDefinitionsConstructionAndLocalBindings()
    {
        var activations = 0;
        var coordinator = new SessionCoordinator(() => activations++, Assert.Fail, error => Assert.Fail(error.Message));
        coordinator.CompleteLoading();
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Early network report must be ignored"));
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        coordinator.Start(_ => coordinator.CompleteLoading());
        coordinator.CompleteLoading();
        Assert.That(activations, Is.Zero);
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Starting));
        var bound = false;
        coordinator.SessionInitialization.Synchronize(() => bound = true);
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Duplicate readiness must be ignored"));
        Assert.That(bound, Is.True);
        Assert.That(activations, Is.EqualTo(1));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Active));
        coordinator.Stop();
    }

    [Test]
    public void FailedPreparationStopsAndNewAttemptCanSucceed()
    {
        var failures = new List<string>();
        var failed = new SessionCoordinator(() => Assert.Fail("Failed preparation activated"), failures.Add, _ => { });
        failed.SessionInitialization.PrepareDefinitions(() => throw new ArgumentException("Invalid item reference"));
        failed.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        failed.Start(_ => Assert.Fail("Failed attempt constructed a world"));
        failed.SessionInitialization.Synchronize(() => Assert.Fail("Stale readiness ran"));
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(failures[0], Does.Contain("Invalid item reference"));
        Assert.That(failed.State, Is.EqualTo(SessionState.Stopped));
        var fresh = new SessionCoordinator(() => { }, Assert.Fail, _ => { });
        fresh.SessionInitialization.PrepareDefinitions(() => { });
        fresh.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        fresh.Start(_ => { });
        fresh.SessionInitialization.Synchronize(() => { });
        Assert.That(fresh.State, Is.EqualTo(SessionState.Active));
        fresh.Stop();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReadinessFailureOrCancellationReleasesScopeWithoutActivating(bool cancel)
    {
        var failures = new List<string>();
        var disposed = 0;
        var coordinator = new SessionCoordinator(() => Assert.Fail("Incomplete bindings activated"), failures.Add, _ => { });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        coordinator.Start(scope => scope.Defer(() => disposed++));
        coordinator.SessionInitialization.Synchronize(() =>
        {
            if (cancel) coordinator.Stop();
            else throw new InvalidOperationException("Missing bindings");
        });
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Stale completion ran"));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Stopped));
        Assert.That(disposed, Is.EqualTo(1));
        Assert.That(failures.Count, Is.EqualTo(cancel ? 0 : 1));
    }
}
