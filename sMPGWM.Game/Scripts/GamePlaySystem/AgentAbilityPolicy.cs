namespace sMPGWM.Scripts.GamePlaySystem;

public sealed record AgentAbilityPolicy(string AbilityId, bool TargetSelf = true, bool TargetCompanions = true);
