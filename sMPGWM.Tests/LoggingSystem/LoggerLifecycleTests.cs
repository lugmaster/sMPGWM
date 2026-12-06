using System.Reflection;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using GodotAdvancedLogger.addons.godot_advanced_logger.writers;
using FileAccess = System.IO.FileAccess;

namespace sMPGWM.Tests.LoggingSystem;

[TestFixture, Category("Godot"), NonParallelizable]
public class LoggerLifecycleTests
{
    private static readonly string[] OutputSettings =
    [
        LoggerSettings.EnableConsole.Path, LoggerSettings.EnableFile.Path,
        LoggerSettings.EnableJson.Path, LoggerSettings.EnableSeq.Path,
        LoggerSettings.EnableOverlay.Path
    ];

    private readonly Dictionary<string, Variant> _savedSettings = new();
    private LogManager _original = null!;
    private LogManager _manager = null!;
    private LogLevel _originalLevel;
    private bool _originalEnabled;

    [SetUp]
    public void SetUp()
    {
        _original = LogManager.Instance;
        Assert.That(_original, Is.Not.Null);
        _originalLevel = _original.MinLogLevel;
        _originalEnabled = _original.IsGlobalEnabled;
        _original._ExitTree();
        foreach (var path in OutputSettings)
        {
            if (ProjectSettings.HasSetting(path)) _savedSettings.Add(path, ProjectSettings.GetSetting(path));
            ProjectSettings.SetSetting(path, false);
        }
        _manager = new LogManager();
        _manager._EnterTree();
        _manager.MinLogLevel = LogLevel.Info;
    }

    [TearDown]
    public void TearDown()
    {
        _manager._ExitTree();
        _manager.Free();
        _manager.Dispose();
        foreach (var path in OutputSettings)
        {
            if (_savedSettings.TryGetValue(path, out var value)) ProjectSettings.SetSetting(path, value);
            else ProjectSettings.Clear(path);
        }
        _savedSettings.Clear();
        _original._EnterTree();
        _original.MinLogLevel = _originalLevel;
        _original.IsGlobalEnabled = _originalEnabled;
    }

    [Test]
    public void ErrorsReachGodotOnceWithConsoleDisabledAndAcrossManagerLifecycle()
    {
        using var capture = new ErrorCapture();
        var token = Guid.NewGuid().ToString("N");
        _manager.IsGlobalEnabled = false;
        _manager.MuteChannel(nameof(LoggerLifecycleTests));
        LogManager.Error(token + "-disabled", channel: nameof(LoggerLifecycleTests));
        _manager._ExitTree();
        Assert.That(LogManager.Instance, Is.Null);
        LogManager.Error(token + "-after-shutdown", channel: nameof(LoggerLifecycleTests));
        _manager._EnterTree();
        LogManager.Error(token + "-restarted", channel: nameof(LoggerLifecycleTests));
        _manager._ExitTree();
        LogManager.Error(token + "-before-initialization", channel: nameof(LoggerLifecycleTests));
        _manager._EnterTree();
        Assert.That(capture.Count(token), Is.EqualTo(4));
        foreach (var suffix in new[] { "-disabled", "-after-shutdown", "-restarted", "-before-initialization" })
            Assert.That(capture.Count(token + suffix), Is.EqualTo(1));
    }

    [Test]
    public void FailedWriterInitializationReportsExceptionAndCleansUpWithoutRegistering()
    {
        using var capture = new ErrorCapture();
        var writer = new FailingWriter(failInitialization: true);
        Assert.DoesNotThrow(() => _manager.AddWriter(writer));
        LogManager.Info("A failed initializer must not receive entries.");
        Assert.Multiple(() =>
        {
            Assert.That(writer.ShutdownCount, Is.EqualTo(1));
            Assert.That(writer.WriteCount, Is.Zero);
            Assert.That(_manager.RemoveWriter(writer), Is.False);
            Assert.That(capture.Count("expected-initialization-failure"), Is.EqualTo(1));
        });
    }

    [Test]
    public void FailedWriterIsRemovedAfterOneFailureAndShutdownStillCompletes()
    {
        using var capture = new ErrorCapture();
        var writer = new FailingWriter(failInitialization: false);
        _manager.AddWriter(writer);
        LogManager.Info("First attempt.");
        LogManager.Info("Second attempt must not retry a broken writer.");
        _manager._ExitTree();
        Assert.Multiple(() =>
        {
            Assert.That(writer.WriteCount, Is.EqualTo(1));
            Assert.That(writer.ShutdownCount, Is.EqualTo(1));
            Assert.That(capture.Count("expected-write-failure"), Is.EqualTo(1));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FileInitializationFailureDoesNotLeaveAnActiveQueue(bool json)
    {
        using var capture = new ErrorCapture();
        var path = Path.GetTempFileName();
        try
        {
            var writer = CreateFileWriter(json, path);
            Assert.DoesNotThrow(() => _manager.AddWriter(writer));
            Assert.That(_manager.RemoveWriter(writer), Is.False);
            Assert.That(capture.Count("failed to initialize"), Is.EqualTo(1));
            var entry = new LogEntry(DateTime.Now, LogLevel.Info, nameof(LoggerLifecycleTests), "rejected",
                "", "", 0, null, null);
            Assert.Throws<InvalidOperationException>(() => writer.Write(in entry));
        }
        finally { File.Delete(path); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FileWritersUseDistinctFilesAndFlushQueuedEntriesAtShutdown(bool json)
    {
        var directory = Path.Combine(Path.GetTempPath(), "sMPGWM-logger-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var first = CreateFileWriter(json, directory);
            var second = CreateFileWriter(json, directory);
            _manager.AddWriter(first);
            _manager.AddWriter(second);
            for (var i = 0; i < 64; i++)
                LogManager.Info($"flush-entry-{i:D3}", new() { { "Entity", i } }, nameof(LoggerLifecycleTests));
            _manager._ExitTree();
            var firstPath = CurrentPath(first);
            var secondPath = CurrentPath(second);
            Assert.That(firstPath, Is.Not.EqualTo(secondPath));
            foreach (var path in new[] { firstPath, secondPath })
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                using var reader = new StreamReader(stream);
                var contents = reader.ReadToEnd();
                for (var i = 0; i < 64; i++)
                    Assert.That(contents, Does.Contain($"flush-entry-{i:D3}"));
                Assert.That(contents, Does.Contain(nameof(LoggerLifecycleTests)));
                Assert.That(contents, Does.Contain("Entity"));
            }
        }
        finally
        {
            _manager._ExitTree();
            var resolved = Path.GetFullPath(directory);
            var temporaryRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!resolved.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Log test cleanup target is outside temporary storage.");
            Directory.Delete(resolved, true);
        }
    }

    private static ILogWriter CreateFileWriter(bool json, string directory)
    {
        ILogWriter writer = json ? new JsonFileWriter(maxFiles: 0) : new FileWriter(maxFiles: 0);
        writer.GetType().GetField("_logDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(writer, directory);
        return writer;
    }

    private static string CurrentPath(ILogWriter writer) => writer switch
    {
        FileWriter text => text.CurrentFilePath,
        JsonFileWriter json => json.CurrentFilePath,
        _ => throw new InvalidOperationException("Expected a file writer.")
    };

    private sealed class FailingWriter(bool failInitialization) : ILogWriter
    {
        public int WriteCount;
        public int ShutdownCount;
        public void Initialize()
        {
            if (failInitialization) throw new IOException("expected-initialization-failure");
        }
        public void Write(in LogEntry entry)
        {
            WriteCount++;
            throw new IOException("expected-write-failure");
        }
        public void Shutdown() => ShutdownCount++;
    }

    private sealed class ErrorCapture : IDisposable
    {
        private readonly GDScript _script;
        private readonly Godot.Logger _logger;

        public ErrorCapture()
        {
            _script = new GDScript
            {
                SourceCode = """
                    extends Logger
                    var messages: PackedStringArray = []
                    var gate := Mutex.new()
                    func _log_error(_function, _file, _line, code, rationale, _editor_notify, _error_type, _script_backtraces) -> void:
                        gate.lock()
                        messages.append(str(code) + " " + str(rationale))
                        gate.unlock()
                    func snapshot() -> PackedStringArray:
                        gate.lock()
                        var result := messages.duplicate()
                        gate.unlock()
                        return result
                    """
            };
            Assert.That(_script.Reload(), Is.EqualTo(Error.Ok));
            _logger = (Godot.Logger)_script.New().AsGodotObject();
            OS.AddLogger(_logger);
        }

        public int Count(string token)
        {
            var count = 0;
            foreach (var message in _logger.Call("snapshot").AsStringArray())
                if (message.Contains(token, StringComparison.Ordinal)) count++;
            return count;
        }

        public void Dispose()
        {
            OS.RemoveLogger(_logger);
            _logger.Dispose();
            _script.Dispose();
        }
    }
}
