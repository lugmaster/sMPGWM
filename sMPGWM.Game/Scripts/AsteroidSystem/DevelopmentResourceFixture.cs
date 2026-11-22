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
        CancellationToken cancellation = default) => WorldPopulation.GenerateAsteroidsAsync(
            DevelopmentWorldFixture.Create(false, false, true, catalogue, supportedShips, seed),
            catalogue, nextInstanceId, yieldToFrame, cancellation);

    public static AsteroidFieldRequest[] CreateRequests(AsteroidCatalogue catalogue, IReadOnlyList<ShipDefinition> supportedShips)
        => WorldPopulation.CreateAsteroidRequests(DevelopmentWorldFixture.CreateAsteroidSpawners(catalogue, supportedShips), catalogue);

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

}
