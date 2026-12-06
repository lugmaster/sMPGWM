using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using GodotAdvancedLogger.addons.godot_advanced_logger.writers;

namespace sMPGWM.Tests.LoggingSystem;

[TestFixture, Category("Godot"), NonParallelizable]
public class LoggerTests
{
    private const string Channel = "LoggerTests";
    private readonly ContextLogger _log = new(Channel);
    private LogManager _manager = null!;
    private RecordingWriter _writer = null!;
    private LogLevel _previousLevel;
    private bool _previousEnabled;

    [SetUp]
    public void SetUp()
    {
        _manager = LogManager.Instance;
        Assert.That(_manager, Is.Not.Null, "Logging must initialize before game autoloads.");
        _previousLevel = _manager.MinLogLevel;
        _previousEnabled = _manager.IsGlobalEnabled;
        _manager.IsGlobalEnabled = true;
        _manager.MinLogLevel = LogLevel.Info;
        _writer = new RecordingWriter();
        _manager.AddWriter(_writer);
    }

    [TearDown]
    public void TearDown()
    {
        _manager.RemoveWriter(_writer);
        _manager.UnmuteChannel(Channel);
        _manager.MinLogLevel = _previousLevel;
        _manager.IsGlobalEnabled = _previousEnabled;
        Assert.That(_writer.Stopped, Is.True);
    }

    [Test]
    public void InfoFiltersDiagnosticsAndPreservesCallerAndException()
    {
        _log.Trace("tick");
        _log.Debug("details");
        _log.Info("session started");
        var exception = new InvalidOperationException("Expected test failure");
        _log.Error("operation failed", exception);
        Assert.That(_writer.Entries, Has.Count.EqualTo(2));
        Assert.That(_writer.Entries[0].CallerMemberName, Is.EqualTo(nameof(InfoFiltersDiagnosticsAndPreservesCallerAndException)));
        Assert.That(_writer.Entries[0].Channel, Is.EqualTo(Channel));
        Assert.That(_writer.Entries[1].Exception, Is.SameAs(exception));
    }

    [Test]
    public void ErrorsBypassChannelAndGlobalDisabling()
    {
        _manager.MuteChannel(Channel);
        _manager.IsGlobalEnabled = false;
        _manager.MinLogLevel = LogLevel.Error;
        _log.Warning("filtered");
        _log.Error("Expected failure while diagnostics are disabled");
        Assert.That(_writer.Entries, Has.Count.EqualTo(1));
        Assert.That(_writer.Entries[0].Level, Is.EqualTo(LogLevel.Error));
    }

    [Test]
    public void TraceRequiresExplicitOptInAndIsStrippedInRelease()
    {
        _manager.MinLogLevel = LogLevel.Debug;
        _log.Trace("filtered tick");
        Assert.That(_writer.Entries, Is.Empty);
        _manager.MinLogLevel = LogLevel.Trace;
        var evaluations = 0;
        _log.Trace((++evaluations).ToString());
#if DEBUG
        Assert.That(evaluations, Is.EqualTo(1));
        Assert.That(_writer.Entries, Has.Count.EqualTo(1));
        Assert.That(_writer.Entries[0].Level, Is.EqualTo(LogLevel.Trace));
#else
        Assert.That(evaluations, Is.Zero);
        Assert.That(_writer.Entries, Is.Empty);
#endif
    }

    [Test]
    public void DisabledTraceGuardDoesNotAllocateInTickLoop()
    {
        for (var tick = 0; tick < 1000; tick++)
            if (_log.IsEnabled(LogLevel.Trace)) _log.Trace($"tick={tick}");
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 0; tick < 10000; tick++)
            if (_log.IsEnabled(LogLevel.Trace)) _log.Trace($"tick={tick}");
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void ThrowingWriterDoesNotPreventDeliveryToFollowingWriter()
    {
        var broken = new ThrowingWriter();
        var following = new RecordingWriter();
        _manager.AddWriter(broken);
        _manager.AddWriter(following);
        try
        {
            Assert.DoesNotThrow(() => _log.Error("Expected writer isolation test failure"));
            Assert.That(following.Entries, Has.Count.EqualTo(1));
        }
        finally
        {
            _manager.RemoveWriter(broken);
            _manager.RemoveWriter(following);
        }
    }

    private sealed class RecordingWriter : ILogWriter
    {
        public readonly List<LogEntry> Entries = new();
        public bool Stopped;
        public void Initialize() { }
        public void Write(in LogEntry entry) => Entries.Add(entry);
        public void Shutdown() => Stopped = true;
    }

    private sealed class ThrowingWriter : ILogWriter
    {
        public void Initialize() { }
        public void Write(in LogEntry entry) => throw new InvalidOperationException("Expected writer failure");
        public void Shutdown() { }
    }
}
