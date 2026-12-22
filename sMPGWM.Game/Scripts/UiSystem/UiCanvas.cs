using System.Threading;
using System.Threading.Tasks;
using sMPGWM.Scripts.NetworkSystem;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.MessageStackSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using GameOverlayMenu = sMPGWM.Scripts.UtilitySystem.UiComponents.GameOverlayMenu;

namespace sMPGWM.Scripts.UiSystem;

public partial class UiCanvas : CanvasLayer
{
    internal Func<bool>? CancelGameplayAction { get => _windowManager.CancelGameplayAction; set => _windowManager.CancelGameplayAction = value; }
    private Label? _gameplayFeedback;
    private double _feedbackSeconds;

    internal void ShowGameplayFeedback(string text)
    {
        if (_gameplayFeedback == null)
        {
            _gameplayFeedback = new Label { MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center };
            GetNode<Control>("Root").AddChild(_gameplayFeedback);
            _gameplayFeedback.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
            _gameplayFeedback.OffsetLeft = -350;
            _gameplayFeedback.OffsetRight = 350;
            _gameplayFeedback.OffsetTop = -160;
            _gameplayFeedback.OffsetBottom = -120;
            _gameplayFeedback.Size = new Vector2(700, 40);
        }
        _gameplayFeedback.Text = text;
        _feedbackSeconds = 4;
    }

    public override void _Process(double delta)
    {
        UpdateStationPresentation();
        if (_feedbackSeconds <= 0) return;
        _feedbackSeconds -= delta;
        if (_feedbackSeconds <= 0 && _gameplayFeedback != null) _gameplayFeedback.Text = "";
    }
    private MessageController? _messages;
    private MessageMenu? _messageMenu;
    private MessageViewState _messageViewState = new();
    private string? _requiredMessageId;
    internal event Action? MessageAcknowledged;

    internal void BindMessages(MessageController messages)
    {
        if (_requiredMessageId != null)
        {
            if (ReferenceEquals(_messages, messages)) return;
            throw new InvalidOperationException("Cannot replace messages while acknowledgement is required.");
        }
        UnbindMessages();
        _messages = messages;
        _messageViewState = new MessageViewState();
        messages.Changed += RefreshMessages;
        _messageMenu?.Bind(messages, _messageViewState);
        RefreshMessages(messages.MessageSnapshot);
    }

    internal void UnbindMessages()
    {
        if (_requiredMessageId != null)
            throw new InvalidOperationException("Cannot unbind messages while acknowledgement is required.");
        if (_messages != null) _messages.Changed -= RefreshMessages;
        _messages = null;
        _messageMenu?.SetRequired(null);
        _messageMenu?.Unbind();
        _messageViewState = new MessageViewState();
        _playerHud.SetUnreadMessages(0);
    }

    internal void EndMessageSession()
    {
        _requiredMessageId = null;
        _windowManager.SetRequiredMessage(false);
        UnbindMessages();
    }

    private void RefreshMessages(MessageSnapshot snapshot) => _playerHud.SetUnreadMessages(snapshot.UnreadCount);
    private void ActivateMenu(UiWindowId id) => _windowManager.Activate(id);
    private void SelectFirstUnread() => _messageMenu?.SelectFirstUnread();
    private void AcknowledgeMessage() => MessageAcknowledged?.Invoke();

    internal void PresentRequiredMessage(PlayerMessage? message)
    {
        _requiredMessageId = message?.Id;
        if (message != null) InventoryEditAvailabilityChanged?.Invoke(false);
        _windowManager.SetRequiredMessage(message != null);
        _messageMenu?.SetRequired(message?.Id);
        if (message == null) _windowManager.Close(UiWindowId.MessageMenu);
    }

    private PlayerHud _playerHud = null!;
    private Control _hotbarAnchor = null!;
    private Control _menuArea = null!;
    private float _menuBottom;
    private UiWindowManager _windowManager = null!;
    private ItemPointerOverlay _itemPointerOverlay = null!;
    private IInventoryView? _inventory;
    private IEquipmentView? _equipment;
    private IItemTransfers? _transfers;
    private InventoryViewState _inventoryViewState = new();
    private InventoryMenu? _inventoryMenu;
    private CancellationTokenSource? _inventoryPreparation;
    private long _inventoryBindingGeneration;
    private bool _navigationEnabled;
    private MapMenu? _mapMenu;
    private SensorSystem.ShipSensorController? _sensors;
    private UniverseSystem.CelestialPresenter? _celestialPresentation;
    internal UniverseSystem.CelestialPresenter? CelestialPresentation
    {
        get => _celestialPresentation;
        set { _celestialPresentation = value; if (_mapMenu != null) _mapMenu.CelestialPresentation = value; }
    }
    private bool _hasApplicationFocus = true;
    private ItemHotbarController? _hotbar;

    internal bool HasBlockingWindow => _windowManager.HasBlockingWindow || _boardingMenu != null;
    internal event Action<bool>? BlockingChanged;
    internal event Action<int>? OnRequestHotbarAction;
    internal event Action<bool>? InventoryEditAvailabilityChanged;
    internal event Action<bool>? InventoryPreparationChanged;

    public override void _EnterTree()
    {
        _playerHud = GetNode<PlayerHud>("%PlayerHud");
        _windowManager = GetNode<UiWindowManager>("%MenuHost");
        _itemPointerOverlay = GetNode<ItemPointerOverlay>("%ItemPointerOverlay");
    }

    public override void _Ready()
    {
        InitializeStationPresentation();
        _hotbarAnchor = _playerHud.GetNode<Control>("%HotbarAnchor");
        _menuArea = GetNode<Control>("%UiContainer");
        _menuBottom = _menuArea.OffsetBottom;
        _hotbarAnchor.Resized += FitMenusAboveHotbar;
        FitMenusAboveHotbar();
        _playerHud.MenuRequested += ActivateMenu;
        _windowManager.MessagesActivated += SelectFirstUnread;
        _playerHud.HotbarSlotPressed += RequestHotbarAction;
        _windowManager.BlockingChanged += OnBlockingChanged;
        _windowManager.WindowOpening += OnWindowOpening;
        _windowManager.WindowClosed += OnWindowClosed;
    }

    private void FitMenusAboveHotbar()
    {
        const float gap = 12;
        _menuArea.OffsetBottom = Mathf.Min(_menuBottom, _hotbarAnchor.OffsetBottom - _hotbarAnchor.Size.Y - gap);
    }

    public override void _ExitTree()
    {
        _hotbarAnchor.Resized -= FitMenusAboveHotbar;
        EndStationPresentation();
        EndMessageSession();
        UnbindInventory();
        _mapMenu?.Bind(null);
        _mapMenu?.BindSensors(null);
        _sensors = null;
        _playerHud.MenuRequested -= ActivateMenu;
        _windowManager.MessagesActivated -= SelectFirstUnread;
        _playerHud.HotbarSlotPressed -= RequestHotbarAction;
        _windowManager.BlockingChanged -= OnBlockingChanged;
        _windowManager.WindowOpening -= OnWindowOpening;
        _windowManager.WindowClosed -= OnWindowClosed;
    }

    internal void BindInventory(IInventoryView inventory, IEquipmentView equipment,
        IItemTransfers? transfers = null)
    {
        UnbindInventory();
        _inventory = inventory;
        _equipment = equipment;
        _transfers = transfers;
        _inventoryViewState = new InventoryViewState();
        _inventoryMenu?.Bind(inventory, equipment, _inventoryViewState);
        if (_navigationEnabled) PrepareReplacementInventory();
        InventoryEditAvailabilityChanged?.Invoke(_inventoryMenu != null && _inventory != null && _equipment != null && _hasApplicationFocus);
    }

    internal Task PrepareInventoryPresentationAsync(CancellationToken cancellation) =>
        PrepareInventoryPresentationCoreAsync(cancellation, null, null);

    internal Task PrepareInventoryPresentationAsync(CancellationToken cancellation, Action<string> report) =>
        PrepareInventoryPresentationCoreAsync(cancellation, null, report);

    // TEST-SUPPORT: INVENTORY-PREPARATION-CONTROLLED-YIELD-1
    // Tests: sMPGWM.Tests.UiSystem.InventoryOpeningTests
    // Tests: sMPGWM.Tests.UiSystem.StationBoardingLifecycleTests
    internal Task PrepareInventoryPresentationAsync(CancellationToken cancellation, Func<Task> yield) =>
        PrepareInventoryPresentationCoreAsync(cancellation, yield, null);

    private async Task PrepareInventoryPresentationCoreAsync(CancellationToken cancellation, Func<Task>? controlledYield,
        Action<string>? report)
    {
        cancellation.ThrowIfCancellationRequested();
        var inventory = _inventory ?? throw new InvalidOperationException("Inventory is not bound.");
        var equipment = _equipment ?? throw new InvalidOperationException("Equipment is not bound.");
        var tree = GetTree();
        var headless = DisplayServer.GetName() == "headless";
        _inventoryPreparation?.Cancel();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _inventoryPreparation = lifetime;
        var generation = _inventoryBindingGeneration;
        var deadline = Time.GetTicksMsec() + 30000;
        InventoryMenu? menu = null;
        CanvasLayer? cover = null;
        var completed = false;
        void Verify()
        {
            lifetime.Token.ThrowIfCancellationRequested();
            if (generation != _inventoryBindingGeneration || !IsInstanceValid(this) || !IsInsideTree() ||
                menu != null && (!IsInstanceValid(menu) || menu.IsQueuedForDeletion()))
                throw new OperationCanceledException("Inventory binding changed during preparation.");
            if (Time.GetTicksMsec() > deadline) throw new TimeoutException("Inventory preparation timed out.");
        }
        async Task ProcessFrame() => await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        async Task PostDraw() => await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        async Task Yield()
        {
            Verify();
            if (controlledYield != null) await controlledYield();
            else if (!headless) await ProcessFrame().WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token);
            Verify();
        }
        _windowManager.InventoryPreparationPending = true;
        try
        {
            InventoryPreparationChanged?.Invoke(true);
            if (!headless && ModalController.Instance?.IsLoading != true)
            {
                cover = new CanvasLayer { Layer = int.MaxValue };
                AddChild(cover);
                var screen = GD.Load<PackedScene>("res://scenes/ui/loading_screen.tscn").Instantiate<LoadingScreen>();
                cover.AddChild(screen);
                screen.UpdateProgress(95, "Preparing inventory...");
            }
            report?.Invoke("Inventory: constructing window and controls");
            // Let the loading cover draw before constructing any controls.
            await Yield();
            menu = _windowManager.PrepareInventoryWindow();
            menu.NetworkManager = _network;
            report?.Invoke("Inventory: preparing item and equipment views");
            await Yield();
            await menu.PrepareAsync(inventory, equipment, _inventoryViewState, Yield);
            report?.Invoke("Stations: preparing boarding and trading interfaces");
            await PrepareBoardingPresentationAsync(inventory, Yield);
            Verify();
            if (!headless)
            {
                report?.Invoke("Interfaces: warming inventory, equipment and boarding rendering");
                _windowManager.SetInventoryWarmupVisible(true);
                SetBoardingWarmupVisible(true);
                var equipmentView = menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
                var selectedTab = equipmentView.CurrentTab;
                for (var tab = 0; tab < equipmentView.GetTabCount(); tab++)
                {
                    equipmentView.CurrentTab = tab;
                    await Yield();
                    if (controlledYield == null)
                    {
                        await PostDraw().WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token);
                        Verify();
                    }
                    menu.RefreshPrepared();
                    _retainedBoardingMenu?.RefreshPrepared();
                }
                equipmentView.CurrentTab = selectedTab;
            }
            report?.Invoke("Interfaces: finalizing inventory and boarding layouts");
            var settled = 0;
            while (settled < 2)
            {
                await Yield();
                if (!headless && controlledYield == null)
                {
                    await PostDraw().WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token);
                    Verify();
                }
                var boardingChanged = _retainedBoardingMenu?.RefreshPrepared() == true;
                settled = menu.RefreshPrepared() || boardingChanged ? 0 : settled + 1;
            }
            completed = true;
        }
        finally
        {
            if (ReferenceEquals(_inventoryPreparation, lifetime))
            {
                if (IsInstanceValid(_windowManager))
                {
                    _windowManager.SetInventoryWarmupVisible(false);
                    SetBoardingWarmupVisible(false);
                    _windowManager.InventoryPreparationPending = false;
                    if (!completed)
                    {
                        _windowManager.DiscardClosedInventory();
                        DiscardBoarding();
                    }
                }
                _inventoryPreparation = null;
                InventoryPreparationChanged?.Invoke(false);
            }
            if (IsInstanceValid(cover)) { cover!.Hide(); cover.QueueFree(); }
        }
    }

    private async void PrepareReplacementInventory()
    {
        var generation = _inventoryBindingGeneration;
        try { await PrepareInventoryPresentationAsync(CancellationToken.None); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (generation != _inventoryBindingGeneration || !IsInstanceValid(this) || !IsInsideTree()) return;
            _windowManager.DiscardClosedInventory();
            _windowManager.InventoryPreparationPending = true;
            ShowGameplayFeedback($"Inventory preparation failed: {error.Message}");
        }
    }

    internal void UnbindInventory()
    {
        _inventoryBindingGeneration++;
        _inventoryPreparation?.Cancel();
        DiscardBoarding();
        _windowManager.Close(UiWindowId.InventoryMenu);
        InventoryEditAvailabilityChanged?.Invoke(false);
        _inventoryMenu?.Unbind();
        _windowManager.DiscardClosedInventory();
        _inventory = null;
        _equipment = null;
        _transfers = null;
        UnbindHotbar();
    }

    internal void UnbindHotbar()
    {
        _hotbar?.SetEditSession(0);
        _hotbar = null;
        _inventoryMenu?.UnbindHotbar();
        _playerHud.HotbarControl.Unbind();
        InventoryEditAvailabilityChanged?.Invoke(false);
    }

    internal void SetInventoryEditSession(ulong session)
    {
        _hotbar?.SetEditSession(session);
        _playerHud.HotbarControl.SetEditing(session != 0UL);
        _inventoryMenu?.SetInteraction(_transfers, session);
        _inventoryMenu?.BindHotbar(_hotbar, _playerHud.HotbarControl);
    }

    private NetworkManager? _network;
    internal void BindGameplay(NetworkManager? network)
    {
        BindStationNetwork(network);
        _network = network;
        _mapMenu?.Bind(network?.GameWorld);
        if (network == null && _gameplayFeedback != null) _gameplayFeedback.Text = "";
        var panels = FindChildren("*", "", true, false);
        foreach (var panel in panels)
            if (panel is PlayerStatsPanel stats) stats.Bind(network);
    }

    internal void BindHotbar(ItemHotbarController controller, IReadOnlyList<IconDefinition> actions)
    {
        UnbindHotbar();
        if (!controller.IsBound) return;
        _hotbar = controller;
        _playerHud.HotbarControl.Bind(controller, actions);
        InventoryEditAvailabilityChanged?.Invoke(_inventoryMenu != null && _inventory != null && _equipment != null && _hasApplicationFocus);
    }

    internal void BindHotbar(ItemHotbarController controller, IReadOnlyDictionary<string, IconDefinition> actions)
    {
        UnbindHotbar();
        if (!controller.IsBound) return;
        _hotbar = controller;
        _playerHud.HotbarControl.Bind(controller, actions);
        InventoryEditAvailabilityChanged?.Invoke(_inventoryMenu != null && _inventory != null && _equipment != null && _hasApplicationFocus);
    }


    private void OnWindowOpening(UiWindowId id, GameOverlayMenu window)
    {
        if (id == UiWindowId.MapMenu)
        {
            _mapMenu = (MapMenu)window;
            _mapMenu.CelestialPresentation = _celestialPresentation;
            _mapMenu.Bind(_network?.GameWorld);
            _mapMenu.BindSensors(_sensors);
            return;
        }
        if (id == UiWindowId.MessageMenu)
        {
            _messageMenu = (MessageMenu)window;
            _messageMenu.Bind(_messages, _messageViewState);
            _messageMenu.SetRequired(_requiredMessageId);
            _messageMenu.SelectFirstUnread();
            _messageMenu.Acknowledged += AcknowledgeMessage;
            return;
        }
        if (id != UiWindowId.InventoryMenu) return;
        _inventoryMenu = (InventoryMenu)window;
        _playerHud.HotbarControl.SetInventoryOpen(true);
        _inventoryMenu.SetPointerOverlay(_itemPointerOverlay);
        _inventoryMenu.NetworkManager = _network;
        if (_inventory != null && _equipment != null)
        {
            _inventoryMenu.Bind(_inventory, _equipment, _inventoryViewState);
            InventoryEditAvailabilityChanged?.Invoke(_hasApplicationFocus);
        }
    }

    private void OnWindowClosed(UiWindowId id)
    {
        if (id == UiWindowId.MapMenu)
        {
            _mapMenu?.Bind(null);
            _mapMenu?.BindSensors(null);
            _mapMenu = null;
            return;
        }
        if (id == UiWindowId.MessageMenu)
        {
            if (_messageMenu != null)
            {
                _messageMenu.Acknowledged -= AcknowledgeMessage;
                _messageMenu.Unbind();
            }
            _messageMenu = null;
            return;
        }
        if (id != UiWindowId.InventoryMenu) return;
        _inventoryMenu?.Suspend();
        _inventoryMenu = null;
        _playerHud.HotbarControl.SetInventoryOpen(false);
        InventoryEditAvailabilityChanged?.Invoke(false);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut)
        {
            _hasApplicationFocus = false;
            _inventoryMenu?.DismissTooltips();
            InventoryEditAvailabilityChanged?.Invoke(false);
        }
        else if (what == NotificationApplicationFocusIn || what == NotificationWMWindowFocusIn)
        {
            if (_hasApplicationFocus) return;
            _hasApplicationFocus = true;
            InventoryEditAvailabilityChanged?.Invoke(_inventoryMenu != null && _inventory != null);
        }
    }

    public void OpenMenu(UiWindowId id) => _windowManager.Open(id);

    public void CloseMenu(UiWindowId id) => _windowManager.Close(id);

    public void ToggleMenu(UiWindowId id) => _windowManager.Toggle(id);

    public void CloseAllMenus() => _windowManager.CloseAll();

    internal void SetHotbarIcons(IReadOnlyList<IconDefinition> icons) => _playerHud.SetHotbarIcons(icons);

    internal void SetNavigationEnabled(bool enabled)
    {
        if (!enabled) CloseStationPresentation();
        if (_navigationEnabled && !enabled)
        {
            _inventoryPreparation?.Cancel();
            DiscardBoarding();
        }
        _navigationEnabled = enabled;
        _windowManager.SetNavigationEnabled(enabled);
        _playerHud.SetNavigationEnabled(enabled);
    }

    internal void SetGameplayInputEnabled(bool enabled) => _playerHud.SetGameplayInputEnabled(enabled);
    internal void ShowCameraZoom(float zoom) => _playerHud.ShowCameraZoom(zoom);
    internal void BindSensors(SensorSystem.ShipSensorController? sensors, NetworkSystem.NetworkManager? network)
    {
        _sensors = sensors;
        _playerHud.BindSensors(sensors, network);
        _mapMenu?.BindSensors(sensors);
    }

    private void RequestHotbarAction(int slotIndex) => OnRequestHotbarAction?.Invoke(slotIndex);

    internal bool IsPointerOverInteractiveUi()
    {
        var hovered = GetViewport().GuiGetHoveredControl();
        return hovered != null && IsAncestorOf(hovered);
    }

    private void OnBlockingChanged(bool blocking) => BlockingChanged?.Invoke(blocking || _boardingMenu != null);
}
