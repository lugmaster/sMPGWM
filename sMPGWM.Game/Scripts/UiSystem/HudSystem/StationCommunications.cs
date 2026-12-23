using System;
using Godot;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class StationCommunications : PanelContainer
{
    internal const string ClearanceGranted = "Landing permission granted. Move into the green landing area.";
    internal event Action? PrimaryRequested;
    internal event Action? TakeOffRequested;
    private Label _station = null!;
    private Label _dialogue = null!;
    private Button _first = null!;
    private Button _second = null!;
    private bool _pending;
    private int _fine;
    private double _remaining;
    internal long StationId { get; private set; }
    internal StationDialogue Dialogue { get; private set; }
    internal bool IsNotice => Dialogue is StationDialogue.Retraction or StationDialogue.CeaseFire or StationDialogue.WeaponsActive;

    public override void _Ready()
    {
        _station = GetNode<Label>("%StationName");
        _dialogue = GetNode<Label>("%Dialogue");
        _first = GetNode<Button>("%FirstOption");
        _second = GetNode<Button>("%SecondOption");
        _first.Pressed += SelectFirst;
        _second.Pressed += SelectSecond;
        KeyBindingSettings.BindingsChanged += RefreshBindings;
        RefreshBindings();
        Hide();
    }

    internal void Open(long stationId, string name, StationDialogue dialogue = StationDialogue.RequestPermission)
    {
        StationId = stationId;
        _station.Text = name;
        Dialogue = dialogue;
        _dialogue.Text = dialogue switch
        {
            StationDialogue.Land => ClearanceGranted,
            StationDialogue.Board => "Landing complete. You may now board.",
            StationDialogue.Retraction => "Landing permission retracted",
            _ => "Communications established."
        };
        _fine = 0;
        _pending = false;
        _remaining = dialogue is StationDialogue.Retraction or StationDialogue.WeaponsActive ? 5 : 0;
        RefreshBindings();
        Show();
    }

    internal void Warn(long stationId, string name, int fine)
    {
        Open(stationId, name, StationDialogue.CeaseFire);
        _dialogue.Text = $"Cease fire! Landing denied. Pay {fine} credits when you request clearance.";
    }

    internal void SetPending()
    {
        _pending = true;
        _dialogue.Text = Dialogue switch
        {
            StationDialogue.PayFine => "Paying landing fine",
            StationDialogue.Land => "Requesting landing...",
            StationDialogue.Board => "Requesting takeoff...",
            _ => "Asking for landing permission"
        };
        RefreshBindings();
    }

    internal void SetAnswer(string answer, int fine = 0)
    {
        _pending = false;
        _dialogue.Text = answer;
        if (fine > 0) Dialogue = StationDialogue.PayFine;
        else if (Dialogue == StationDialogue.PayFine) Dialogue = StationDialogue.RequestPermission;
        _fine = fine;
        RefreshBindings();
    }

    internal void SelectFirst()
    {
        if (!Visible || _pending || !_first.Visible) return;
        if (IsNotice) Close();
        else PrimaryRequested?.Invoke();
    }

    internal void SelectSecond()
    {
        if (!Visible || _second.Disabled) return;
        if (Dialogue == StationDialogue.Board) TakeOffRequested?.Invoke();
        else Close();
    }

    internal void Close()
    {
        Hide();
        _remaining = 0;
        _pending = false;
        Dialogue = StationDialogue.RequestPermission;
        _fine = 0;
        StationId = 0;
    }

    private void RefreshBindings()
    {
        if (Dialogue == StationDialogue.WeaponsActive)
            _dialogue.Text = $"Please deactivate your weapon systems [{StationInputBindings.Label("ToggleWeaponSystems")}] and contact us again. Goodbye.";
        var action = Dialogue switch
        {
            StationDialogue.RequestPermission => "Ask Landing Permission",
            StationDialogue.PayFine => $"Pay fine ({_fine} credits)",
            StationDialogue.Land => "Land",
            StationDialogue.Board => "Board",
            _ => "Dismiss"
        };
        _first.Text = $"[{StationInputBindings.Label("CommunicationsOption1")}] {action}";
        _first.Visible = Dialogue != StationDialogue.WeaponsActive;
        _first.Disabled = _pending;
        var cancel = Dialogue == StationDialogue.Board ? "Cancel (Take Off)" : "Cancel";
        _second.Text = $"[{StationInputBindings.Label("Communications")}] {cancel}";
        _second.Disabled = _pending && Dialogue == StationDialogue.Board;
        _second.Visible = Dialogue is not (StationDialogue.CeaseFire or StationDialogue.Retraction);
    }

    public override void _Process(double delta)
    {
        if (_remaining <= 0) return;
        _remaining -= delta;
        if (_remaining <= 0) Close();
    }

    public override void _ExitTree()
    {
        KeyBindingSettings.BindingsChanged -= RefreshBindings;
        if (_first != null) _first.Pressed -= SelectFirst;
        if (_second != null) _second.Pressed -= SelectSecond;
    }
}
