using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;

namespace sMPGWM.Scripts.GamePlaySystem;

/// <summary>The sole owner of a session lifetime. Presentation reacts to its outcomes.</summary>
internal sealed class SessionCoordinator
{
    private static readonly ContextLogger Log = new(nameof(SessionCoordinator));

    private readonly SessionScope _scope;
    private readonly Action _ready;
    private readonly Action<string> _failed;
    private readonly Action<string, Exception> _reportError;
    public SessionState State { get; private set; }
    public SessionInitialization SessionInitialization { get; }

    public SessionCoordinator(Action ready, Action<string> failed, Action<Exception> cleanupError, Action<string, Exception> reportError)
    {
        _ready = ready;
        _failed = failed;
        _reportError = reportError;
        _scope = new SessionScope(cleanupError);
        SessionInitialization = new SessionInitialization(CompleteLoading, Fail, reportError);
    }

    public void Start(Action<SessionScope> initialize)
    {
        if (State != SessionState.Created) return;
        State = SessionState.Starting;
        Log.Debug("Constructing session resources.");
        try { SessionInitialization.Construct(() => initialize(_scope)); }
        catch (Exception error)
        {
            _reportError("Session initialization failed.", error);
            Fail($"Session initialization failed: {error.Message}");
        }
    }

    public void CompleteLoading()
    {
        if (State != SessionState.Starting || SessionInitialization.Stage != SessionInitializationStage.Ready) return;
        State = SessionState.Active;
        Log.Debug("Session activated after readiness checks.");
        _ready();
    }

    public void Fail(string reason)
    {
        if (State == SessionState.Stopped) return;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Stopping unsuccessful session: state={State}, reason={reason}.");
        Stop();
        _failed(reason);
    }

    public void Stop()
    {
        if (State == SessionState.Stopped) return;
        // Close the gate before cleanup can trigger disconnect callbacks.
        State = SessionState.Stopped;
        Log.Debug("Releasing session resources.");
        SessionInitialization.Stop();
        _scope.Dispose();
    }
}
