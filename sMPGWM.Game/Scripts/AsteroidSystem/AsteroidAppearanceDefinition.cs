using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidAppearanceDefinition
{
    public int CatalogueIndex { get; }
    public string AtlasId { get; }
    public string ArchetypeId { get; }
    public string TypeId { get; }
    public int AppearanceIndex { get; }
    public string ImagePath { get; }
    public Rect2I Rect { get; }
    public IReadOnlyList<Vector2I> FootprintCells { get; }
    public int PackingRotationDegrees { get; }
    public Vector2I CanonicalSize { get; }
    public string Identity => $"{AtlasId}/{ArchetypeId}/{TypeId}/{AppearanceIndex}";

    internal AsteroidAppearanceDefinition(int catalogueIndex, string atlasId, string archetypeId,
        string typeId, int appearanceIndex, string imagePath, Rect2I rect, Vector2I[] cells, int rotation)
    {
        CatalogueIndex = catalogueIndex;
        AtlasId = atlasId;
        ArchetypeId = archetypeId;
        TypeId = typeId;
        AppearanceIndex = appearanceIndex;
        ImagePath = imagePath;
        Rect = rect;
        FootprintCells = Array.AsReadOnly((Vector2I[])cells.Clone());
        PackingRotationDegrees = rotation;
        CanonicalSize = rotation % 180 == 0 ? rect.Size : new Vector2I(rect.Size.Y, rect.Size.X);
    }

    public Vector2I PackedCell(int index)
    {
        var cell = FootprintCells[index];
        var width = CanonicalSize.X / 64;
        var height = CanonicalSize.Y / 64;
        return PackingRotationDegrees switch
        {
            0 => cell,
            90 => new Vector2I(height - 1 - cell.Y, cell.X),
            180 => new Vector2I(width - 1 - cell.X, height - 1 - cell.Y),
            270 => new Vector2I(cell.Y, width - 1 - cell.X),
            _ => throw new InvalidOperationException("Invalid packing rotation.")
        };
    }
}
