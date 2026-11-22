#if TOOLS
using System;
using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AsteroidSystem.Export;

[Tool]
public partial class AsteroidExportInputs : EditorExportPlugin
{
    public override string _GetName() => "Asteroid CPU inputs";

    public override void _ExportBegin(string[] features, bool isDebug, string path, uint flags)
    {
        var images = new HashSet<string>(StringComparer.Ordinal);
        IncludeDefinition(AsteroidTypeLoader.Source);
        IncludeDefinition(AsteroidCatalogueLoader.FieldSource);
        foreach (var source in AsteroidCatalogueLoader.FamilySources)
        {
            var document = IncludeDefinition(source);
            foreach (var image in (JArray)document["images"]!) images.Add((string)image["path"]!);
        }
        foreach (var image in images) AddFile(image + ".bytes", AsteroidSourceReader.ReadImage(image), false);
    }

    private JObject IncludeDefinition(CatalogueSource source)
    {
        var definition = FileAccess.GetFileAsBytes(source.DefaultPath);
        var schema = FileAccess.GetFileAsBytes(source.SchemaPath);
        if (definition.Length > AsteroidSourceReader.MaximumDocumentBytes || schema.Length > AsteroidSourceReader.MaximumDocumentBytes)
            throw new InvalidOperationException($"{source.DefaultPath}: exported asteroid document exceeds admission limit.");
        var result = YamlParser.ValidateAndReturn(System.Text.Encoding.UTF8.GetString(definition),
            System.Text.Encoding.UTF8.GetString(schema), source.DefaultPath, source.SchemaPath);
        if (!result.IsSuccess) throw new InvalidOperationException(result.Error!.ToDisplayString());
        AddFile(source.DefaultPath, definition, false);
        AddFile(source.SchemaPath, schema, false);
        return (JObject)result.Value!;
    }
}
#endif
