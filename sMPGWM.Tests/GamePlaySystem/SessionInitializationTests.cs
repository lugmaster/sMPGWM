using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Tests.GamePlaySystem;

public class SessionInitializationTests
{
    [Test]
    public void ReportsUpdateDetailsAndRetainDistinctStepsInFirstSeenOrder()
    {
        var initialization = new SessionInitialization(() => { }, Assert.Fail, (_, _) => { });
        initialization.Report(10, "Asteroid appearances", "Loading collider cache: 1/208");
        initialization.Report(20, "Asteroid appearances", "Loading collider cache: 208/208");
        Assert.That(initialization.LoadingSteps, Has.Count.EqualTo(1));
        Assert.That(initialization.LoadingSteps[0], Does.Contain("208/208"));
        initialization.Report(30, "Asteroid fields", "Placing field 1/10");
        initialization.Report(25, "Asteroid appearances", "Checksum verified");
        Assert.That(initialization.Progress.Percent, Is.EqualTo(30));
        Assert.That(initialization.Progress.Text, Does.Contain("Checksum verified"));
        Assert.That(initialization.LoadingSteps, Has.Count.EqualTo(2));
        Assert.That(initialization.LoadingSteps[0], Does.StartWith("Asteroid appearances").And.Contain("Checksum verified"));
        Assert.That(initialization.LoadingSteps[1], Does.StartWith("Asteroid fields"));
    }

    [Test]
    public void RepeatedFieldStepsUpdateCountersWithoutMovingRows()
    {
        var initialization = new SessionInitialization(() => { }, Assert.Fail, (_, _) => { });
        string[] steps = ["Generating populations", "Placing asteroids", "Enclosing fields", "Placing boundaries"];
        for (var field = 1; field <= 10; field++)
        {
            for (var current = 0; current < steps.Length; current++)
            {
                initialization.Report(40 + field, steps[current], $"{field}/10");
                Assert.That(initialization.LoadingSteps, Has.Count.EqualTo(field == 1 ? current + 1 : steps.Length));
                for (var row = 0; row < initialization.LoadingSteps.Count; row++)
                {
                    var completed = row <= current ? field : field - 1;
                    Assert.That(initialization.LoadingSteps[row], Is.EqualTo($"{steps[row]} - {completed}/10"));
                }
            }
        }
    }

    [Test]
    public void ReportsClampProgressAndBoundHistoryToRecentSteps()
    {
        var initialization = new SessionInitialization(() => { }, Assert.Fail, (_, _) => { });
        initialization.Report(-5, "Starting");
        Assert.That(initialization.Progress.Percent, Is.Zero);
        for (var step = 0; step < 140; step++) initialization.Report(step, $"Step {step}");
        Assert.That(initialization.Progress.Percent, Is.EqualTo(100));
        Assert.That(initialization.LoadingSteps, Has.Count.EqualTo(128));
        Assert.That(initialization.LoadingSteps[0], Is.EqualTo("Step 12"));
        Assert.That(initialization.LoadingSteps[^1], Is.EqualTo("Step 139"));
    }

    [Test]
    public void FastConstructionStepsRemainReadableAfterConstructionReturns()
    {
        var initialization = new SessionInitialization(() => { }, Assert.Fail, (_, _) => { });
        initialization.PrepareDefinitions(() => { });
        initialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        initialization.Construct(() =>
        {
            initialization.Report(65, "Universe: preparing celestial regions and resources");
            initialization.Report(66, "Population: preparing player and agent loadouts");
            initialization.Report(67, "Stations: installing population and trading state");
        });
        Assert.That(initialization.Stage, Is.EqualTo(SessionInitializationStage.AwaitingSynchronization));
        Assert.That(initialization.LoadingSteps, Does.Contain("Universe: preparing celestial regions and resources"));
        Assert.That(initialization.LoadingSteps, Does.Contain("Population: preparing player and agent loadouts"));
        Assert.That(initialization.LoadingSteps, Does.Contain("Stations: installing population and trading state"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LateReportsCannotChangeStoppedOrCompletedLoading(bool stop)
    {
        var coordinator = StartSession(() => { }, Assert.Fail);
        if (stop) coordinator.Stop();
        else
        {
            await coordinator.SessionInitialization.PrepareInventory(_ => Task.CompletedTask);
            coordinator.SessionInitialization.Synchronize(() => { });
        }
        var initialization = coordinator.SessionInitialization;
        var progress = initialization.Progress;
        var history = new List<string>(initialization.LoadingSteps);
        initialization.Report(80, "Late callback", "Stale progress");
        Assert.That(initialization.Progress, Is.EqualTo(progress));
        Assert.That(initialization.LoadingSteps, Is.EqualTo(history));
        coordinator.Stop();
    }

    [Test]
    public async Task InventoryPreparationKeepsLoadingUntilCompletedAndActivatesOnce()
    {
        var completions = 0;
        var coordinator = StartSession(() => completions++, Assert.Fail);
        var completion = new TaskCompletionSource();
        var preparation = coordinator.SessionInitialization.PrepareInventory(_ => completion.Task);
        Assert.That(coordinator.SessionInitialization.Stage, Is.EqualTo(SessionInitializationStage.PreparingInventory));
        Assert.That(coordinator.SessionInitialization.Progress.Text, Is.EqualTo("Preparing inventory..."));
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Pending inventory activated"));
        coordinator.CompleteLoading();
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Starting));
        Assert.That(completions, Is.Zero);
        await coordinator.SessionInitialization.PrepareInventory(_ => throw new AssertionException("Duplicate preparation ran"));
        completion.SetResult();
        await preparation;
        Assert.That(coordinator.SessionInitialization.Stage, Is.EqualTo(SessionInitializationStage.InventoryReady));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Starting));
        coordinator.SessionInitialization.Synchronize(() => { });
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Duplicate activation ran"));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Active));
        Assert.That(completions, Is.EqualTo(1));
        coordinator.Stop();
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public async Task CancelledInventoryPreparationCannotActivateOrAffectFreshSession(int cancelAt)
    {
        var completions = 0;
        var old = StartSession(() => Assert.Fail("Cancelled inventory activated"), Assert.Fail);
        var completion = new TaskCompletionSource();
        var cancellation = default(CancellationToken);
        if (cancelAt == 0) old.Stop();
        var preparation = old.SessionInitialization.PrepareInventory(token =>
        {
            cancellation = token;
            if (cancelAt == 2)
            {
                old.Stop();
                return Task.CompletedTask;
            }
            return completion.Task;
        });
        if (cancelAt == 1) old.Stop();
        if (cancelAt != 0) Assert.That(cancellation.IsCancellationRequested, Is.True);
        var fresh = StartSession(() => completions++, Assert.Fail);
        await fresh.SessionInitialization.PrepareInventory(_ => Task.CompletedTask);
        completion.SetResult();
        await preparation;
        old.SessionInitialization.Synchronize(() => Assert.Fail("Stale readiness ran"));
        fresh.SessionInitialization.Synchronize(() => { });
        Assert.That(old.SessionInitialization.Stage, Is.EqualTo(SessionInitializationStage.Stopped));
        Assert.That(fresh.State, Is.EqualTo(SessionState.Active));
        Assert.That(completions, Is.EqualTo(1));
        fresh.Stop();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InventoryPreparationFailureStopsAndReleasesResources(bool afterYield)
    {
        var failures = new List<string>();
        var disposed = 0;
        var coordinator = StartSession(() => Assert.Fail("Failed inventory activated"), failures.Add,
            scope => scope.Defer(() => disposed++));
        var completion = new TaskCompletionSource();
        var preparation = coordinator.SessionInitialization.PrepareInventory(_ => afterYield
            ? completion.Task : throw new InvalidOperationException("Inventory construction failed"));
        if (afterYield) completion.SetException(new InvalidOperationException("Inventory rendering failed"));
        await preparation;
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Failed preparation published readiness"));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Stopped));
        Assert.That(disposed, Is.EqualTo(1));
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(failures[0], Does.StartWith("Inventory preparation failed:"));
    }

    private static SessionCoordinator StartSession(Action complete, Action<string> fail, Action<SessionScope>? construct = null)
    {
        var coordinator = new SessionCoordinator(complete, fail, error => Assert.Fail(error.Message), (_, _) => { });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        coordinator.Start(construct ?? (_ => { }));
        return coordinator;
    }

    [Test]
    public async Task StoppedPreparationCannotPublishReadiness()
    {
        var completion = new TaskCompletionSource();
        var coordinator = new SessionCoordinator(() => Assert.Fail("Stopped preparation activated"), Assert.Fail, _ => { }, (_, _) => { });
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
        var coordinator = new SessionCoordinator(() => { }, failures.Add, _ => { }, (_, _) => { });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.Start(_ => Assert.Fail("World constructed before asteroid readiness"));
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Stopped));
    }

    [Test]
    public void ActivationRequiresDefinitionsConstructionAndLocalBindings()
    {
        var activations = 0;
        var coordinator = new SessionCoordinator(() => activations++, Assert.Fail, error => Assert.Fail(error.Message), (_, _) => { });
        coordinator.CompleteLoading();
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Early network report must be ignored"));
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        coordinator.Start(_ => coordinator.CompleteLoading());
        coordinator.CompleteLoading();
        Assert.That(activations, Is.Zero);
        Assert.That(coordinator.State, Is.EqualTo(SessionState.Starting));
        coordinator.SessionInitialization.Synchronize(() => Assert.Fail("Unprepared inventory activated"));
        coordinator.SessionInitialization.PrepareInventory(_ => Task.CompletedTask).GetAwaiter().GetResult();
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
        var failed = new SessionCoordinator(() => Assert.Fail("Failed preparation activated"), failures.Add, _ => { }, (_, _) => { });
        failed.SessionInitialization.PrepareDefinitions(() => throw new ArgumentException("Invalid item reference"));
        failed.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        failed.Start(_ => Assert.Fail("Failed attempt constructed a world"));
        failed.SessionInitialization.Synchronize(() => Assert.Fail("Stale readiness ran"));
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(failures[0], Does.Contain("Invalid item reference"));
        Assert.That(failed.State, Is.EqualTo(SessionState.Stopped));
        var fresh = new SessionCoordinator(() => { }, Assert.Fail, _ => { }, (_, _) => { });
        fresh.SessionInitialization.PrepareDefinitions(() => { });
        fresh.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        fresh.Start(_ => { });
        fresh.SessionInitialization.PrepareInventory(_ => Task.CompletedTask).GetAwaiter().GetResult();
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
        var coordinator = new SessionCoordinator(() => Assert.Fail("Incomplete bindings activated"), failures.Add, _ => { }, (_, _) => { });
        coordinator.SessionInitialization.PrepareDefinitions(() => { });
        coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
        coordinator.Start(scope => scope.Defer(() => disposed++));
        coordinator.SessionInitialization.PrepareInventory(_ => Task.CompletedTask).GetAwaiter().GetResult();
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
