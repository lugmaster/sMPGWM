using Godot;

namespace sMPGWM.Scripts.InputSystem;

internal static class StationInputBindings
{
    internal static string Label(string action)
    {
        var events = InputMap.ActionGetEvents(action);
        return events.Count == 0 ? "Unbound" : KeyBindingSettings.Format(events[0]);
    }
}
