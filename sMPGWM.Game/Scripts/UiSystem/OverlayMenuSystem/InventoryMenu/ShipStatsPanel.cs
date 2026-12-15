using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.Items;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class ShipStatsPanel : ScrollContainer
{
    [Export] public PackedScene SectionScene { get; set; } = null!;
    [Export] public PackedScene EntryScene { get; set; } = null!;

    private readonly ShipStatOverview _overview = new();
    private VBoxContainer _sections = null!;
    private ShipController? _ship;

    public override void _Ready()
    {
        _sections = GetNode<VBoxContainer>("Sections");
        SetProcess(false);
    }

    internal void Bind(ShipController? ship)
    {
        if (ReferenceEquals(ship, _ship)) return;
        _ship = ship;
        _overview.Clear();
        _sections.Hide();
        UpdateVisibility();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationVisibilityChanged && IsNodeReady()) UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var active = _ship != null && IsVisibleInTree();
        SetProcess(active);
        if (active) Refresh();
    }

    public override void _Process(double delta) => Refresh();

    private void Refresh()
    {
        if (_ship == null || !_overview.Refresh(_ship.Definition, _ship.ShipRuntime,
                _ship.EquipmentController.EquipmentSnapshot, _ship.ShipInputState)) return;
        var rows = _overview.Rows;
        var sectionIndex = 0;
        var rowIndex = 0;
        while (rowIndex < rows.Count)
        {
            if (sectionIndex == _sections.GetChildCount()) _sections.AddChild(SectionScene.Instantiate());
            var section = _sections.GetChild<VBoxContainer>(sectionIndex++);
            var heading = section.GetNode<Label>("Heading");
            var name = rows[rowIndex].Section;
            heading.Text = name;
            var grid = section.GetNode<GridContainer>("Grid");
            var cell = 0;
            while (rowIndex < rows.Count && rows[rowIndex].Section == name)
            {
                if (cell == grid.GetChildCount()) grid.AddChild(EntryScene.Instantiate());
                grid.GetChild<ShipStatEntry>(cell++).Render(_overview, rowIndex++);
            }
            for (; cell < grid.GetChildCount(); cell++) grid.GetChild<ShipStatEntry>(cell).Hide();
            section.Show();
        }
        for (; sectionIndex < _sections.GetChildCount(); sectionIndex++) _sections.GetChild<Control>(sectionIndex).Hide();
        _sections.Show();
    }

    internal void DismissTooltips()
    {
        if (!IsVisibleInTree()) return;
        for (var section = 0; section < _sections.GetChildCount(); section++)
        {
            var grid = _sections.GetChild(section).GetNode<GridContainer>("Grid");
            for (var i = 0; i < grid.GetChildCount(); i++) grid.GetChild<ShipStatEntry>(i).DismissTooltip();
        }
    }
}
