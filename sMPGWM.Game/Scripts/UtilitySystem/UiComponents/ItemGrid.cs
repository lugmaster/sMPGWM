using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public partial class ItemGrid : ScrollContainer
{
    [Export] public IconSize CellSize { get; set; } = IconSize.Compact;
    private const int DenseSlotLimit = 256;
    private const int OverscanRows = 2;
    private GridContainer _slotGrid = null!;
    private Control? _extent;
    private readonly List<ClickableIcon> _cells = new();
    private Action<ClickableIcon, int>? _render;
    private int _logicalCount;
    private int _firstIndex = -1;
    private int _displayCount;
    private bool _updating;
    private bool _preparing;
    // TEST-SUPPORT: INVENTORY-GRID-BINDING-LOOKUP-STATE-1
    // Tests: sMPGWM.Tests.UiSystem.InventoryOpeningTests
    // Tests: sMPGWM.Tests.UiSystem.ItemGridVirtualizationTests
    // Tests: sMPGWM.Tests.UiSystem.StationBoardingMenuTests
    private Func<int, object?>? _bindingAt;
    private float _rowStride;
    internal IReadOnlyList<ClickableIcon> Cells => _cells;
    // TEST-SUPPORT: INVENTORY-GRID-LOGICAL-COUNT-1
    // Tests: sMPGWM.Tests.UiSystem.InventoryOpeningTests
    // Tests: sMPGWM.Tests.UiSystem.ItemGridVirtualizationTests
    // Tests: sMPGWM.Tests.UiSystem.StationBoardingMenuTests
    internal int LogicalCount => _logicalCount;
    internal event Action<ClickableIcon>? CellCreated;
    internal event Action? MappingChanging;
    internal Func<Variant, bool>? DropValidated { get; set; }
    internal Action<Variant>? DropRequested { get; set; }

    public override bool _CanDropData(Vector2 atPosition, Variant data) => DropValidated?.Invoke(data) == true;
    public override void _DropData(Vector2 atPosition, Variant data) => DropRequested?.Invoke(data);

    public override void _Ready()
    {
        _slotGrid = GetNode<GridContainer>("%SlotGrid");
        foreach (var preview in _slotGrid.GetChildren())
        {
            _slotGrid.RemoveChild(preview);
            preview.QueueFree();
        }
        GetVScrollBar().ValueChanged += OnScrollChanged;
        Resized += OnResized;
    }

    public override void _ExitTree()
    {
        GetVScrollBar().ValueChanged -= OnScrollChanged;
        Resized -= OnResized;
    }

    internal void Render<TBinding>(IReadOnlyList<TBinding> bindings, Action<ClickableIcon, TBinding> render)
    {
        _logicalCount = bindings.Count;
        // TEST-SUPPORT: INVENTORY-GRID-BINDING-LOOKUP-CAPTURE-1
        // Tests: sMPGWM.Tests.UiSystem.InventoryOpeningTests
        // Tests: sMPGWM.Tests.UiSystem.ItemGridVirtualizationTests
        // Tests: sMPGWM.Tests.UiSystem.StationBoardingMenuTests
        _bindingAt = index => bindings[index];
        if (_extent == null && bindings.Count <= DenseSlotLimit)
        {
            while (_cells.Count > bindings.Count)
            {
                var last = _cells[^1];
                _cells.RemoveAt(_cells.Count - 1);
                _slotGrid.RemoveChild(last);
                last.QueueFree();
            }
            for (var index = 0; index < bindings.Count; index++)
            {
                if (index == _cells.Count) CreateCell();
                _cells[index].Binding = bindings[index];
                render(_cells[index], bindings[index]);
            }
            return;
        }

        _render = (cell, index) =>
        {
            var binding = bindings[index];
            cell.Binding = binding;
            render(cell, binding);
        };
        if (_extent == null)
        {
            _extent = new Control
            {
                Name = "ScrollExtent", MouseFilter = MouseFilterEnum.Ignore,
                SizeFlagsHorizontal = _slotGrid.SizeFlagsHorizontal
            };
            var owner = _slotGrid.Owner;
            RemoveChild(_slotGrid);
            AddChild(_extent);
            _extent.AddChild(_slotGrid);
            _slotGrid.Owner = owner;
            foreach (var cell in _cells) CellCreated?.Invoke(cell);
            _slotGrid.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
        }
        _firstIndex = -1;
        UpdateVirtualWindow();
    }

    // TEST-SUPPORT: INVENTORY-GRID-BINDING-LOOKUP-1
    // Tests: sMPGWM.Tests.UiSystem.InventoryOpeningTests
    // Tests: sMPGWM.Tests.UiSystem.ItemGridVirtualizationTests
    // Tests: sMPGWM.Tests.UiSystem.StationBoardingMenuTests
    internal object? BindingAt(int index) => _bindingAt == null || index < 0 || index >= _logicalCount
        ? throw new ArgumentOutOfRangeException(nameof(index)) : _bindingAt(index);

    internal async Task PrepareAsync<TBinding>(IReadOnlyList<TBinding> bindings,
        Action<ClickableIcon, TBinding> render, Func<Task> yield)
    {
        _preparing = true;
        try
        {
            if (_cells.Count == 0 && bindings.Count > 0) CreateCell();
            var count = PreparedCellCount(bindings.Count);
            var slice = Stopwatch.GetTimestamp();
            while (_cells.Count < count)
            {
                CreateCell();
                if (Stopwatch.GetElapsedTime(slice).TotalMilliseconds < 4) continue;
                await yield();
                slice = Stopwatch.GetTimestamp();
            }
        }
        finally { _preparing = false; }
        Render(bindings, render);
    }

    internal bool NeedsPreparation(int count) => _cells.Count < PreparedCellCount(count);

    private int PreparedCellCount(int count)
    {
        if (count <= DenseSlotLimit && _extent == null) return count;
        var stride = _cells.Count > 0
            ? _cells[0].GetCombinedMinimumSize().Y + _slotGrid.GetThemeConstant("v_separation")
            : CellSize.Pixels() + _slotGrid.GetThemeConstant("v_separation");
        var rows = Math.Max(1, (int)Math.Ceiling(Math.Max(Size.Y, CustomMinimumSize.Y) / stride));
        return Math.Min(count, (rows + OverscanRows * 2) * _slotGrid.Columns);
    }

    private void CreateCell()
    {
        var cell = HudProvider.CreateClickableIcon();
        cell.IconSize = CellSize;
        _cells.Add(cell);
        _slotGrid.AddChild(cell);
        CellCreated?.Invoke(cell);
    }

    // TEST-SUPPORT: INVENTORY-GRID-SCROLL-TO-INDEX-1
    // Tests: sMPGWM.Tests.UiSystem.BoardingInventoryScaleTests
    // Tests: sMPGWM.Tests.UiSystem.ItemGridVirtualizationTests
    // Tests: sMPGWM.Tests.UiSystem.StationBoardingMenuTests
    internal void ScrollToIndex(int index)
    {
        if (index < 0 || index >= _logicalCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (_extent == null)
        {
            EnsureControlVisible(_cells[index]);
            return;
        }
        ScrollVertical = (int)(index / _slotGrid.Columns * _rowStride);
        UpdateVirtualWindow();
    }

    private void OnScrollChanged(double value) => UpdateVirtualWindow();
    private void OnResized() => UpdateVirtualWindow();

    private void UpdateVirtualWindow()
    {
        if (_extent == null || _render == null || _updating || _preparing) return;
        _updating = true;
        try
        {
            if (_cells.Count == 0 && _logicalCount > 0) CreateCell();
            var columns = _slotGrid.Columns;
            var gap = _slotGrid.GetThemeConstant("v_separation");
            var cellSize = _cells.Count > 0 ? _cells[0].GetCombinedMinimumSize() : CellSize.Vector();
            _rowStride = cellSize.Y + gap;
            var rows = (_logicalCount + columns - 1) / columns;
            _extent.CustomMinimumSize = new Vector2(
                cellSize.X * columns + _slotGrid.GetThemeConstant("h_separation") * (columns - 1),
                Math.Max(0, rows * _rowStride - gap));
            var viewportHeight = Math.Max(Size.Y, CustomMinimumSize.Y);
            var scrollbar = GetVScrollBar();
            scrollbar.MaxValue = Math.Max(_extent.CustomMinimumSize.Y, viewportHeight);
            scrollbar.Page = viewportHeight;
            var visibleRows = Math.Max(1, (int)Math.Ceiling(Math.Max(Size.Y, CustomMinimumSize.Y) / _rowStride));
            var pooledRows = visibleRows + OverscanRows * 2;
            var firstRow = Math.Clamp((int)(ScrollVertical / _rowStride) - OverscanRows, 0, Math.Max(0, rows - pooledRows));
            var firstIndex = firstRow * columns;
            var count = Math.Min(_logicalCount - firstIndex, pooledRows * columns);
            if (_firstIndex == firstIndex && _displayCount == count) return;
            MappingChanging?.Invoke();
            _firstIndex = firstIndex;
            _displayCount = count;
            while (_cells.Count < count) CreateCell();
            _slotGrid.Position = new Vector2(0, firstRow * _rowStride);
            _slotGrid.Size = new Vector2(_extent.CustomMinimumSize.X, Math.Max(0, ((count + columns - 1) / columns) * _rowStride - gap));
            for (var index = 0; index < _cells.Count; index++)
            {
                var cell = _cells[index];
                if (index < count)
                {
                    cell.Show();
                    _render(cell, firstIndex + index);
                }
                else
                {
                    cell.DismissTooltip();
                    cell.Binding = null;
                    cell.Hide();
                }
            }
        }
        finally { _updating = false; }
    }
}
