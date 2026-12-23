using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class StationFineTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var network = session.Network;
        var world = network.GameWorld;
        var station = world.SpaceStations[0];
        var clientDone = Path.Combine(output, "client.done");
        var serverDone = Path.Combine(output, "server.done");
        var warnings = new List<long>();
        network.StationCeaseFire += warnings.Add;
        const TargetCategories both = TargetCategories.Neutral | TargetCategories.Allied;
        if (mode == "server")
        {
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => world.Players.Count == 2, "client spawn");
            var peer = 0;
            foreach (var id in world.Players.Keys) if (id != 1) peer = id;
            var remote = world.Players[peer];
            var ship = remote.ControlledShip!;
            var account = remote.Account!;
            var balance = account.Balance;
            var local = world.LocalParticipant!.ControlledShip!.ShipRuntime;
            await session.Until(() => ship.ShipRuntime.AttackPermissions == both && !ship.ShipRuntime.WeaponSystemsEnabled,
                "host application of both checkboxes and weapon shutdown");
            if (local.AttackPermissions != TargetCategories.None || !local.WeaponSystemsEnabled)
                throw new InvalidOperationException("Remote weapon settings affected the host ship.");
            ship.Position = station.Position + new Vector2(400, 0);
            await session.Until(() => station.Active, "station activation");
            if (world.RequestLandingPermission(ship, station.Id, network.SynchronizationCoordinator!.CompletedTick) != StationDockingResult.Granted)
                throw new InvalidOperationException("Initial landing permission denied.");
            await session.Until(() => ship.ShipRuntime.WeaponSystemsEnabled &&
                ship.ShipRuntime.AttackPermissions == TargetCategories.Neutral, "host weapon restart and independent allied protection");
            for (var hit = 0; hit <= station.Definition.ToleratedHits; hit++)
                ProjectileBlast.Apply(world, station.Position, 0, ship.EntityId, ship.ShipRuntime.FactionId,
                    ship.ShipRuntime.AllowedWeaponTargets(), TargetCategories.None, null, station.Id, DamageRequest.Neutral(1),
                    network.SynchronizationCoordinator.CompletedTick, Array.Empty<ShipController>(), out _, account.RuntimeId);
            if (warnings.Count != 0 || ship.Docking.HasPermission || account.Balance != balance)
                throw new InvalidOperationException("Invalid host warning, docking or payment state after attack.");
            await session.Until(() => File.Exists(clientDone), "client payment and landing clearance");
            if (account.Balance != balance - station.Definition.LandingFine || !ship.Docking.HasPermission)
                throw new InvalidOperationException("Host payment or landing permission did not converge.");
            File.WriteAllText(serverDone, "");
            return;
        }

        var owner = world.LocalParticipant!;
        var runtime = owner.ControlledShip!.ShipRuntime;
        var startingBalance = owner.Account!.Balance;
        if (!network.SendWeaponSetting(TargetCategories.Neutral, true) || !network.SendWeaponSetting(TargetCategories.Allied, true))
            throw new InvalidOperationException("Could not request attack permissions.");
        network.ToggleWeaponSystems();
        await session.Until(() => runtime.AttackPermissions == both && !runtime.WeaponSystemsEnabled &&
            owner.ControlledShip.Docking.HasPermission, "replicated attack permissions, power and docking");
        await session.Until(() => network.SynchronizationCoordinator!.HostEstimate >= runtime.WeaponReactivationTick + 5,
            "weapon cooldown");
        if (!network.SendWeaponSetting(TargetCategories.Allied, false)) throw new InvalidOperationException("Could not protect allies.");
        network.ToggleWeaponSystems();
        await session.Until(() => warnings.Count > 0 && !owner.ControlledShip.Docking.HasPermission &&
            runtime.WeaponSystemsEnabled && runtime.AttackPermissions == TargetCategories.Neutral, "private warning and revocation");
        if (warnings.Count != 1 || warnings[0] != station.Id) throw new InvalidOperationException("Wrong warning station or count.");
        StationDockingResult? answer = null;
        network.StationRequestFinished += result => answer = result;
        if (!network.PayStationFine(station.Id)) throw new InvalidOperationException("Fine request failed.");
        await session.Until(() => answer == StationDockingResult.WeaponsActive, "armed fine payment rejected");
        network.ToggleWeaponSystems();
        await session.Until(() => !runtime.WeaponSystemsEnabled, "weapon shutdown before payment");
        if (!network.RequestStationPermission(station.Id)) throw new InvalidOperationException("Permission request failed.");
        await session.Until(() => answer == StationDockingResult.FineDue, "landing denial");
        if (owner.Account.Balance != startingBalance || !network.PayStationFine(station.Id))
            throw new InvalidOperationException("Unexpected charge or fine request failed.");
        await session.Until(() => answer == StationDockingResult.FinePaid &&
            owner.Account.Balance == startingBalance - station.Definition.LandingFine, "fine payment and wallet replication");
        if (!network.RequestStationPermission(station.Id)) throw new InvalidOperationException("New permission request failed.");
        await session.Until(() => answer == StationDockingResult.Granted && owner.ControlledShip.Docking.HasPermission, "restored clearance");
        File.WriteAllText(clientDone, "");
        await session.Until(() => File.Exists(serverDone), "host verification");
    }
}
