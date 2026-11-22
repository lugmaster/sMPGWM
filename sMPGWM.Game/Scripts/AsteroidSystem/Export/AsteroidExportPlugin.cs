#if TOOLS
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem.Export;

[Tool]
public partial class AsteroidExportPlugin : EditorPlugin
{
    private AsteroidExportInputs? _inputs;

    public override void _EnterTree()
    {
        _inputs = new AsteroidExportInputs();
        AddExportPlugin(_inputs);
    }

    public override void _ExitTree()
    {
        if (_inputs == null) return;
        RemoveExportPlugin(_inputs);
        _inputs.Dispose();
        _inputs = null;
    }
}
#endif
