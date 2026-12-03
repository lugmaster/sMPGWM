using System;
using Godot;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class StationCommunications : PanelContainer
{
    public event Action? PermissionRequested;
    private Label _station = null!;
    private Label _dialogue = null!;
    private Button _first = null!;
    private Button _second = null!;
    private bool _pending;
    private double _remaining;
    internal long StationId { get; private set; }
    internal bool IsRetraction { get; private set; }

    public override void _Ready()
    {
        _station = GetNode<Label>("%StationName");
        _dialogue = GetNode<Label>("%Dialogue");
        _first = GetNode<Button>("%FirstOption");
        _second = GetNode<Button>("%SecondOption");
        _first.Pressed += SelectFirst;
        _second.Pressed += Close;
        KeyBindingSettings.BindingsChanged += RefreshBindings;
        RefreshBindings();
        Hide();
    }

    internal void Open(long stationId, string name)
    {
        StationId = stationId;
        _station.Text = name;
        _dialogue.Text = "Communications established.";
        IsRetraction = false;
        _pending = false;
        _remaining = 0;
        RefreshBindings();
        Show();
    }

    internal void Retract(long stationId, string name)
    {
        Open(stationId, name);
        IsRetraction = true;
        _remaining = 5;
        _dialogue.Text = "Landing permission retracted";
        RefreshBindings();
    }

    internal void SetPending()
    {
        _pending = true;
        _dialogue.Text = "Asking for landing permission";
        RefreshBindings();
    }

    internal void SetAnswer(string answer)
    {
        _pending = false;
        _dialogue.Text = "Asking for landing permission\n" + answer;
        RefreshBindings();
    }

    internal void SelectFirst()
    {
        if (!Visible) return;
        if (IsRetraction) Close();
        else if (!_pending) PermissionRequested?.Invoke();
    }

    internal void SelectSecond()
    {
        if (Visible && !IsRetraction) Close();
    }

    internal void Close()
    {
        Hide();
        _remaining = 0;
        _pending = false;
        IsRetraction = false;
        StationId = 0;
    }

    private void RefreshBindings()
    {
        _first.Text = "1. " + (IsRetraction ? "Dismiss" : "Ask Landing Permission") +
            " [" + StationInputBindings.Label("CommunicationsOption1") + "]";
        _first.Disabled = _pending;
        _second.Text = "2. End [" + StationInputBindings.Label("CommunicationsOption2") + "]";
        _second.Visible = !IsRetraction;
    }

    public override void _Process(double delta)
    {
        if (!Visible || !IsRetraction) return;
        _remaining -= delta;
        if (_remaining <= 0) Close();
    }

    public override void _ExitTree()
    {
        KeyBindingSettings.BindingsChanged -= RefreshBindings;
        if (_first != null) _first.Pressed -= SelectFirst;
        if (_second != null) _second.Pressed -= Close;
    }
}
