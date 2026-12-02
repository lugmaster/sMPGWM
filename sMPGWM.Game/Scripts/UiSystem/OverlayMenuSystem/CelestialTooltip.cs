using System.Text;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

internal static class CelestialTooltip
{
    internal static string Format(UniverseBody body, UniverseManifest universe)
    {
        var definition = universe.Celestials[body.CelestialIndex];
        var text = new StringBuilder();
        text.Append(definition.Name).Append(" (").Append(body.Role).Append(")\nSize: ")
            .Append((body.Radius * 2).ToString("N0")).Append("\nResources: ");
        var resources = universe.Resources.GetResources(definition.GameType);
        if (resources.Count == 0) text.Append("None");
        for (var i = 0; i < resources.Count; i++)
        {
            if (i != 0) text.Append(", ");
            text.Append(universe.Resources.ResourceDisplayName(resources[i]));
        }
        return text.ToString();
    }
}
