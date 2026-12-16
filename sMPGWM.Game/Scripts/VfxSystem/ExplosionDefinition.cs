using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record ExplosionDefinition(string Id, string TexturePath, int Columns, int Rows, int FrameCount,
    double FramesPerSecond, float Scale, SoundEffectDefinition? Sound) : GameplayDefinition(Id, Id, "", null)
{
    internal static ExplosionDefinition Parse(JToken row, Func<string, bool> textureAvailable,
        DefinitionSet<SoundEffectDefinition> sounds)
    {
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
        return new(GameplayDefinitionParser.Text(row, "Id"), path, columns, rows, (int)Number("FrameCount", columns * rows, true),
            Number("FramesPerSecond", 1000), (float)Number("Scale", 1000),
            GameplayDefinitionParser.OptionalReference(row, "SoundId", sounds));
    }
}
