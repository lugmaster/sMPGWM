using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public partial class AlertModal: GameOverlayMenu
{
    private string _title = "";
    private bool _confirmed;
    private bool _requireConfirmation;
    protected override string ScreenTitle => _title;

    public void Configure(Texture2D titleIcon, string titleLabel, string message)
    {
        _title = titleLabel;
        GetNode<TextureRect>("CenterContainer/MenuPanel/MarginContainer/RootContent/HeaderContainer/TitleIcon").Texture = titleIcon;
        GetNode<Label>("%TitleLabel").Text = titleLabel;
        GetNode<Label>("%ContentContainer/MessageLabel").Text = message;
    }

    public void ConfigureConfirmation(string buttonTitle, bool required)
    {
        _requireConfirmation = required;
        GetNode<Button>("%ContentContainer/OkButton").Text = buttonTitle;
        GetNode<Button>("%CloseButton").Visible = !required;
    }

    public void Dismiss()
    {
        if (_confirmed) return;
        _confirmed = true;
        Hide();
        QueueFree();
    }

    protected override void OnReady()
    {
        base.OnReady();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        GetNode<Button>("%CloseButton").Text = "X";
        var okButton = GetNode<Button>("%ContentContainer/OkButton");
        okButton.Pressed += Confirm;
        okButton.FocusMode = FocusModeEnum.All;
        ReleaseExternalFocus();
        okButton.GrabFocus();
    }

    protected override void RequestClose()
    {
        if (!_requireConfirmation) Confirm();
    }

    private void Confirm()
    {
        if (_confirmed) return;
        _confirmed = true;
        Hide();
        QueueFree();
        base.RequestClose();
    }
}
