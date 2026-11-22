using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using RandomNumberGenerator = System.Security.Cryptography.RandomNumberGenerator;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class DevelopmentResourceFixture
{
    private const int CorridorMargin = 128;
    private const int FieldGap = 128;

    public static bool IsEnabled(bool isHost) => isHost && GameConfig.Development && GameConfig.UseDevResourceFixture;

    public static ulong CreateSeed()
    {
        ulong seed;
        if (GameConfig.DevResourceFixtureSeed is { } configured) seed = configured;
        else
        {
            Span<byte> bytes = stackalloc byte[8];
            RandomNumberGenerator.Fill(bytes);
            seed = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        }
        Logger.Info($"Development asteroid fixture seed={seed} algorithm={AsteroidFieldGenerator.Algorithm}");
        return seed;
    }

    public static Task<AsteroidFieldLayout> GenerateAsync(AsteroidCatalogue catalogue,
        IReadOnlyList<ShipDefinition> supportedShips, ulong seed, long nextInstanceId, Func<Task> yieldToFrame,
        CancellationToken cancellation = default) => AsteroidFieldGenerator.GenerateAsync(catalogue, seed,
            CreateRequests(catalogue, supportedShips), nextInstanceId, yieldToFrame, cancellation);

    public static AsteroidFieldRequest[] CreateRequests(AsteroidCatalogue catalogue, IReadOnlyList<ShipDefinition> supportedShips)
    {
        var reach = MaximumShipReach(supportedShips);
        var left = FindPreset(catalogue, "development_resources");
        var right = FindPreset(catalogue, "development_resources_green_b");
        return new[]
        {
            new AsteroidFieldRequest(1, left.CatalogueIndex,
                new Vector2(MathF.BitDecrement((float)(PlayerSpawnPolicy.MinColumnX - reach - CorridorMargin - FieldGap - left.Radius)), PlayerSpawnPolicy.InitialPosition.Y)),
            new AsteroidFieldRequest(2, right.CatalogueIndex,
                new Vector2(MathF.BitIncrement((float)(PlayerSpawnPolicy.MaxColumnX + reach + CorridorMargin + FieldGap + right.Radius)), PlayerSpawnPolicy.InitialPosition.Y))
        };
    }

    public static double MaximumShipReach(IReadOnlyList<ShipDefinition> supportedShips)
    {
        if (supportedShips.Count == 0) throw new ArgumentException("At least one starting ship definition is required.");
        var maximumSquared = 0.0;
        foreach (var ship in supportedShips)
        {
            if (ship.ColliderPoints.Count == 0) throw new ArgumentException($"Ship '{ship.Id}' has no collider points.");
            foreach (var point in ship.ColliderPoints)
            {
                if (!point.IsFinite()) throw new ArgumentException($"Ship '{ship.Id}' has a nonfinite collider point.");
                maximumSquared = Math.Max(maximumSquared, (double)point.X * point.X + (double)point.Y * point.Y);
            }
        }
        return Math.Sqrt(maximumSquared);
    }

    private static AsteroidFieldDefinition FindPreset(AsteroidCatalogue catalogue, string id)
    {
        foreach (var field in catalogue.Fields)
            if (field.Id == id) return field;
        throw new ArgumentException($"Required development asteroid preset '{id}' is missing.");
    }
}
