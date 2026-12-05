using System.Reflection;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Tests.Support;

internal sealed class SynchronousAsteroidPreparation : IDisposable
{
    private static readonly PropertyInfo Budget = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidPreparationBudgetMs))!;
    private readonly double _previous = GameConfig.AsteroidPreparationBudgetMs;

    internal SynchronousAsteroidPreparation()
    {
        // NUnit's synchronous sensor fixtures do not advance engine frames during their tiny population setup.
        Budget.SetValue(null, double.MaxValue);
    }

    public void Dispose() => Budget.SetValue(null, _previous);
}
