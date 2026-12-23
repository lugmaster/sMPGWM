using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class UpgradeStatPreview
{
    private static readonly Color Muted = new(0.75f, 0.75f, 0.75f);
    private static readonly Color Changed = new(0.5f, 0.85f, 1f);

    internal static void Render(GridContainer grid, ItemDefinition current, ItemDefinition upgraded)
    {
        var index = 0;
        var cells = grid.GetChildCount();
        void Cell(string text, Color color)
        {
            Label label;
            if (index < cells)
                label = grid.GetChild<Label>(index);
            else
            {
                var heading = index % 3 == 0;
                label = new Label
                {
                    HorizontalAlignment = heading ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    SizeFlagsHorizontal = heading ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill
                };
                if (heading) label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                label.AddThemeFontSizeOverride("font_size", 13);
                grid.AddChild(label);
            }
            label.Text = text;
            label.SelfModulate = color;
            label.Show();
            index++;
        }

        void Row(string name, double before, double after, string unit = "")
        {
            Cell(name, Colors.White);
            var currentValue = ItemDisplayFormatter.FormatStat(before);
            var upgradedValue = ItemDisplayFormatter.FormatStat(after);
            Cell(currentValue + unit, Muted);
            Cell(upgradedValue + unit, currentValue != upgradedValue ? Changed : Muted);
        }

        Cell("Attribute", Muted);
        Cell("Current", Muted);
        Cell("Upgraded", Muted);
        switch (current, upgraded)
        {
            case (WeaponItemDefinition a, WeaponItemDefinition b):
                var first = WeaponValueResolver.Resolve(a);
                var second = WeaponValueResolver.Resolve(b);
                Row("Damage", first.Damage, second.Damage);
                Row("Shield damage", first.ShieldDamageMultiplier * 100, second.ShieldDamageMultiplier * 100, "%");
                Row("Hull damage", first.HullDamageMultiplier * 100, second.HullDamageMultiplier * 100, "%");
                Row("Armor penetration", first.ArmorPenetrationPercent, second.ArmorPenetrationPercent, "%");
                Row("Fire rate", first.AttackSpeed, second.AttackSpeed, "/s");
                Row("Sustained DPS", first.SustainedDps, second.SustainedDps);
                if (a.Supply is EnergySupplyDefinition energy && b.Supply is EnergySupplyDefinition nextEnergy)
                {
                    Row("Energy / shot", energy.EnergyPerShot, nextEnergy.EnergyPerShot);
                    Row("Firing energy", energy.EnergyPerShot * first.AttackSpeed, nextEnergy.EnergyPerShot * second.AttackSpeed, "/s");
                }
                else if (a.Supply is AmmunitionSupplyDefinition ammo && b.Supply is AmmunitionSupplyDefinition nextAmmo)
                {
                    Row("Magazine", ammo.AmmoCapacity, nextAmmo.AmmoCapacity);
                    Row("Reload", ammo.ReloadDurationMs, nextAmmo.ReloadDurationMs, " ms");
                }
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                if (a.DeliveryType == WeaponDeliveryType.HitScan) Row("Range", a.Range, b.Range);
                Row("Spread", a.SpreadDegrees, b.SpreadDegrees, "°");
                if (a.Projectile is { } projectile && b.Projectile is { } nextProjectile)
                {
                    Row("Projectile speed", projectile.Flight.Speed, nextProjectile.Flight.Speed, "/s");
                    Row("Max lifetime", projectile.Flight.MaxLifetimeMs, nextProjectile.Flight.MaxLifetimeMs, " ms");
                    if (projectile.BlastRadius > 0)
                        Row("Blast radius", projectile.BlastRadius, nextProjectile.BlastRadius);
                    if (projectile.Flight.Guidance is { } guidance && nextProjectile.Flight.Guidance is { } nextGuidance)
                    {
                        Row("Turn rate", guidance.TurnRateDegreesPerSecond, nextGuidance.TurnRateDegreesPerSecond, "°/s");
                        Row("Lock break angle", guidance.BreakAngleDegrees, nextGuidance.BreakAngleDegrees, "°");
                    }
                }
                break;
            case (EngineItemDefinition a, EngineItemDefinition b):
                Row("Speed", a.Speed, b.Speed);
                Row("Boost speed", a.AfterBurnerSpeed, b.AfterBurnerSpeed);
                Row("Rotation speed", a.RotationSpeed, b.RotationSpeed);
                Row("Acceleration", a.Acceleration, b.Acceleration);
                Row("Boost acceleration", a.AfterBurnerAcceleration, b.AfterBurnerAcceleration);
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                Row("Extra boost energy", a.AfterBurnerEnergyConsumption, b.AfterBurnerEnergyConsumption, "/s");
                break;
            case (HullItemDefinition a, HullItemDefinition b):
                Row("Armor", a.Armor, b.Armor);
                break;
            case (ShieldGeneratorItemDefinition a, ShieldGeneratorItemDefinition b):
                Row("Shield capacity", a.ShieldCapacity, b.ShieldCapacity);
                Row("Shield regeneration", a.ShieldRegenerationPerSecond, b.ShieldRegenerationPerSecond, "/s");
                Row("Shield recovery", a.ShieldRecoveryPerSecond, b.ShieldRecoveryPerSecond, "/s");
                Row("Energy per shield point", a.EnergyPerShieldPoint, b.EnergyPerShieldPoint);
                Row("Downtime", a.DownTime, b.DownTime, " ms");
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                break;
            case (ReactorItemDefinition a, ReactorItemDefinition b):
                Row("Energy output", a.EnergyProduction, b.EnergyProduction, "/s");
                break;
            case (BatteryItemDefinition a, BatteryItemDefinition b):
                Row("Energy storage", a.EnergyStorage, b.EnergyStorage);
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                break;
            case (RadarScannerItemDefinition a, RadarScannerItemDefinition b):
                Row("Radar range", a.Range, b.Range);
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                break;
            case (HightechItemDefinition a, HightechItemDefinition b):
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                break;
            case (ToolFixtureItemDefinition a, ToolFixtureItemDefinition b):
                Row("Tool slots", a.ToolSlots, b.ToolSlots);
                break;
            case (ToolItemDefinition a, ToolItemDefinition b):
                if (a is MiningLaserItemDefinition mining && b is MiningLaserItemDefinition nextMining)
                {
                    Row("Mining impact", mining.Impact, nextMining.Impact, "/s");
                    Row("Efficiency", mining.EfficiencyPercent, nextMining.EfficiencyPercent, "%");
                }
                if (a is RepairingLaserItemDefinition repair && b is RepairingLaserItemDefinition nextRepair)
                    Row("Repair rate", repair.Repaired, nextRepair.Repaired, "/s");
                Row("Firing energy", a.EnergyPerSec, b.EnergyPerSec, "/s");
                Row("Passive energy", a.EnergyConsumption, b.EnergyConsumption, "/s");
                Row("Range", a.Range, b.Range);
                break;
        }
        Row("Mass", current.Mass, upgraded.Mass);
        while (index < cells) grid.GetChild<Label>(index++).Hide();
    }
}
