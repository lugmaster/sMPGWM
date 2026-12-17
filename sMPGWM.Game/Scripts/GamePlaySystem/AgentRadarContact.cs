using sMPGWM.Scripts.SensorSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

internal readonly record struct AgentRadarContact(string Entity, CloakRadarSample Sample, bool CanFire);
