using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem;

public abstract partial class AbstractSingleton<TSelf> : Node
    where TSelf : AbstractSingleton<TSelf>
{
    private static readonly ContextLogger LifecycleLog = new(typeof(TSelf).Name);

    public static TSelf Instance { get; private set; } = null!;

    public sealed override void _EnterTree()
    {
        if (LifecycleLog.IsEnabled(LogLevel.Debug)) LifecycleLog.Debug("Registering autoload.");

        if (Instance != null)
        {
            LifecycleLog.Error($"Duplicate autoload instance: {typeof(TSelf).Name}.");
            throw new InvalidOperationException($"{typeof(TSelf).Name} autoload already exists.");
        }

        Instance = (TSelf)this;
        OnEnterTree();
    }

    public sealed override void _Ready()
    {
        if (LifecycleLog.IsEnabled(LogLevel.Debug)) LifecycleLog.Debug("Initializing autoload.");
        OnReady();
    }

    public sealed override void _ExitTree()
    {
        if (LifecycleLog.IsEnabled(LogLevel.Debug)) LifecycleLog.Debug("Releasing autoload.");
        OnExitTree();

        if (Instance == this)
            Instance = null!;
    }

    protected virtual void OnEnterTree()
    {
    }

    protected virtual void OnReady()
    {
    }

    protected virtual void OnExitTree()
    {
    }
}
