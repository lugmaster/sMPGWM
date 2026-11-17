namespace sMPGWM.Scripts.AbilitySystem;
public sealed class AbilityAdmissionSystem
{
    internal static bool Allows(AbilityDefinition definition, AbilityGrants grants) =>
        definition.Availability == AbilityAvailability.AllShips || grants.Contains(definition.Id);
}
