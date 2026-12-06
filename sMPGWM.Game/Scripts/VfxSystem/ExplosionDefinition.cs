using System;
using Newtonsoft.Json.Linq;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record ExplosionDefinition(string TexturePath, int Columns, int Rows, int FrameCount, double FramesPerSecond, float Scale)
{
    internal static ExplosionDefinition? Parse(JToken? token, Func<string, bool> textureAvailable)
    {
        if (token == null) return null;
        if (token is not JObject row) throw new ArgumentException("Invalid Explosion.");
        foreach (var property in row.Properties())
            if (property.Name is not ("TexturePath" or "Columns" or "Rows" or "FrameCount" or "FramesPerSecond" or "Scale"))
                throw new ArgumentException("Unknown Explosion field: " + property.Name);
        double Number(string name, double maximum, bool integer = false)
        {
            var value = row[name];
            if (value?.Type is not (JTokenType.Integer or JTokenType.Float) || integer && value.Type != JTokenType.Integer)
                throw new ArgumentException("Invalid Explosion." + name);
            var number = (double)value;
            if (!double.IsFinite(number) || number <= 0 || number > maximum)
                throw new ArgumentException("Invalid Explosion." + name);
            return number;
        }
        if (row["TexturePath"]?.Type != JTokenType.String || (string?)row["TexturePath"] is not { } path ||
            !path.StartsWith("res://", StringComparison.Ordinal) || !textureAvailable(path))
            throw new ArgumentException("Invalid Explosion.TexturePath.");
        var columns = (int)Number("Columns", 4096, true);
        var rows = (int)Number("Rows", 4096, true);
        return new(path, columns, rows, (int)Number("FrameCount", columns * rows, true),
            Number("FramesPerSecond", 1000), (float)Number("Scale", 1000));
    }
}
