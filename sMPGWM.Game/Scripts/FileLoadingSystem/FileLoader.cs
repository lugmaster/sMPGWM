using Godot;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameConfigSystem;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.FileLoadingSystem;

public static class FileLoader
{
    private static readonly ContextLogger Log = new(nameof(FileLoader));
    public static JObject LoadYamlBounded(string userPath, string defaultPath, string schemaPath, int maximumBytes)
    {
        if (maximumBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        var reloadConfig = GameConfig.ReloadConfigOnStart;
        if (reloadConfig || !AtomicTextFile.Exists(ProjectSettings.GlobalizePath(userPath)))
        {
            var defaults = ReadBoundedTextFile(defaultPath, maximumBytes);
            var directory = userPath.GetBaseDir();
            var error = DirAccess.MakeDirRecursiveAbsolute(directory);
            if (error is not Error.Ok and not Error.AlreadyExists)
                throw new InvalidOperationException(new DataLoadError("Directory creation failed", $"Godot error: {error}", directory).ToDisplayString());
            try { AtomicTextFile.WriteAllText(ProjectSettings.GlobalizePath(userPath), defaults); }
            catch (Exception failure) when (failure is System.IO.IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException(new DataLoadError("User file could not be written",
                    failure.Message, userPath, Exception: failure).ToDisplayString(), failure);
            }
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Copied default YAML: source={defaultPath}, destination={userPath}, forced={reloadConfig}.");
        }
        var document = ReadBoundedTextFile(userPath, maximumBytes);
        var schema = ReadBoundedTextFile(schemaPath, maximumBytes);
        var result = YamlParser.ValidateAndReturn(document, schema, userPath, schemaPath);
        if (!result.IsSuccess) throw new InvalidOperationException(result.Error!.ToDisplayString());
        return (JObject)result.Value!;
    }

    private static string ReadBoundedTextFile(string path, int maximumBytes)
    {
        try
        {
            string content;
            if (!path.StartsWith("res://", StringComparison.Ordinal))
                content = AtomicTextFile.ReadAllText(ProjectSettings.GlobalizePath(path), maximumBytes);
            else
            {
                using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                if (file == null) throw new System.IO.IOException($"Cannot open required source ({FileAccess.GetOpenError()}).");
                var length = file.GetLength();
                if (length > (ulong)maximumBytes) throw new System.IO.IOException($"Source exceeds {maximumBytes} bytes.");
                var bytes = file.GetBuffer((long)length);
                if ((ulong)bytes.LongLength != length || file.GetLength() != length)
                    throw new System.IO.IOException("Source length changed while reading.");
                using var reader = new System.IO.StreamReader(new System.IO.MemoryStream(bytes, false),
                    System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                content = reader.ReadToEnd();
            }
            if (string.IsNullOrWhiteSpace(content)) throw new System.IO.IOException("Required source is empty.");
            return content;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(new DataLoadError("YAML source could not be read", error.Message,
                path, Exception: error).ToDisplayString(), error);
        }
    }

    public static JObject LoadYaml(string userPath, string defaultPath, string schemaPath)
    {
        return LoadYaml(userPath, defaultPath, schemaPath, null, out _);
    }

    internal static JObject LoadYaml(string userPath, string defaultPath, string schemaPath,
        Dictionary<string, string>? capture, out bool copiedDefault)
    {
        var filesResult = PrepareAndReadFiles(userPath, defaultPath, schemaPath, "YAML", "YAML schema");
        if (!filesResult.IsSuccess) throw new InvalidOperationException(filesResult.Error!.ToDisplayString());
        var files = filesResult.Value!;
        copiedDefault = files.CopiedDefault;
        var result = YamlParser.ValidateAndReturn(files.DefinitionText, files.SchemaText, userPath, schemaPath);
        if (!result.IsSuccess) throw new InvalidOperationException(result.Error!.ToDisplayString());
        if (capture != null)
        {
            capture[defaultPath.GetFile()] = files.DefinitionText;
            capture[schemaPath.GetFile()] = files.SchemaText;
        }
        else if (copiedDefault && Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"Copied default YAML: source={defaultPath}, destination={userPath}, forced={GameConfig.ReloadConfigOnStart}.");
        return (JObject)result.Value!;
    }

    

    private static LoadResult<DefinitionFileContents> PrepareAndReadFiles(
        string userPath,
        string defaultPath,
        string schemaPath,
        string dataFormat,
        string schemaFormat)
    {
        var reloadConfig = GameConfig.ReloadConfigOnStart;
        var copiedDefault = false;

        if (reloadConfig || !AtomicTextFile.Exists(ProjectSettings.GlobalizePath(userPath)))
        {
            var copyResult = CopyDefaultFile(defaultPath, userPath, dataFormat);
            if (!copyResult.IsSuccess)
                return LoadResult<DefinitionFileContents>.Failure(copyResult.Error!);
            copiedDefault = true;
        }

        var definitionResult = ReadTextFile(userPath, $"{dataFormat} definition file");
        if (!definitionResult.IsSuccess)
            return LoadResult<DefinitionFileContents>.Failure(definitionResult.Error!);

        var schemaResult = ReadTextFile(schemaPath, $"{schemaFormat} file");
        if (!schemaResult.IsSuccess)
            return LoadResult<DefinitionFileContents>.Failure(schemaResult.Error!);

        return LoadResult<DefinitionFileContents>.Success(
            new DefinitionFileContents(definitionResult.Value!, schemaResult.Value!, copiedDefault));
    }

    private static LoadResult<bool> CopyDefaultFile(
        string defaultPath,
        string userPath,
        string dataFormat)
    {
        if (!FileAccess.FileExists(defaultPath))
        {
            return LoadResult<bool>.Failure(new DataLoadError(
                "Default file not found",
                $"The packaged default {dataFormat} file does not exist.",
                defaultPath));
        }

        var userDirectory = userPath.GetBaseDir();
        var directoryError = DirAccess.MakeDirRecursiveAbsolute(userDirectory);
        if (directoryError is not Error.Ok and not Error.AlreadyExists)
        {
            return LoadResult<bool>.Failure(new DataLoadError(
                "Directory creation failed",
                $"Godot error: {directoryError}",
                userDirectory));
        }

        using var sourceFile = FileAccess.Open(defaultPath, FileAccess.ModeFlags.Read);
        if (sourceFile is null)
        {
            return LoadResult<bool>.Failure(new DataLoadError(
                "Default file could not be opened",
                $"Godot error: {FileAccess.GetOpenError()}",
                defaultPath));
        }

        var content = sourceFile.GetAsText();
        var sourceReadError = sourceFile.GetError();
        if (sourceReadError != Error.Ok)
        {
            return LoadResult<bool>.Failure(new DataLoadError(
                "Default file could not be read",
                $"Godot error: {sourceReadError}",
                defaultPath));
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return LoadResult<bool>.Failure(new DataLoadError(
                "Default file is empty",
                $"The packaged default {dataFormat} file contains no usable data.",
                defaultPath));
        }

        try
        {
            AtomicTextFile.WriteAllText(ProjectSettings.GlobalizePath(userPath), content);
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            return LoadResult<bool>.Failure(new DataLoadError(
                "User file could not be written",
                error.Message, userPath, Exception: error));
        }

        return LoadResult<bool>.Success(true);
    }

    private static LoadResult<string> ReadTextFile(string path, string description)
    {
        if (path.StartsWith("res://", StringComparison.Ordinal) && !FileAccess.FileExists(path))
        {
            return LoadResult<string>.Failure(new DataLoadError(
                $"{description} not found",
                "The requested file does not exist.",
                path));
        }

        string content;
        if (!path.StartsWith("res://", StringComparison.Ordinal))
        {
            try { content = AtomicTextFile.ReadAllText(ProjectSettings.GlobalizePath(path)); }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
            {
                return LoadResult<string>.Failure(new DataLoadError(
                    $"{description} could not be read", error.Message, path, Exception: error));
            }
        }
        else
        {
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file is null)
                return LoadResult<string>.Failure(new DataLoadError(
                    $"{description} could not be opened", $"Godot error: {FileAccess.GetOpenError()}", path));
            content = file.GetAsText();
            var readError = file.GetError();
            if (readError != Error.Ok)
                return LoadResult<string>.Failure(new DataLoadError(
                    $"{description} could not be read", $"Godot error: {readError}", path));
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return LoadResult<string>.Failure(new DataLoadError(
                $"{description} is empty",
                "The file contains no usable content.",
                path));
        }

        return LoadResult<string>.Success(content);
    }

    private sealed record DefinitionFileContents(
        string DefinitionText,
        string SchemaText,
        bool CopiedDefault);
}
