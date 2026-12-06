using System;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class StationBoardingMenu : GameOverlayMenu
{
    private long _bindingGeneration;
    protected override string ScreenTitle => "Station";
    internal StationTradingMenu Trading => GetNode<StationTradingMenu>("%Trading");
    internal StationCraftingMenu Crafting => GetNode<StationCraftingMenu>("%Crafting");

    internal void Bind(IInventoryView inventory, string stationName, NetworkManager? network, long stationId)
    {
        Unbind();
        var crafting = network != null && network.GameWorld.TryGetSpaceStation(stationId, out var station) &&
            station.Definition.CraftingRecipeIds.Count > 0;
        Trading.Visible = !crafting;
        Trading.ProcessMode = crafting ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
        Crafting.Visible = crafting;
        Crafting.ProcessMode = crafting ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        GetNode<Label>("%TitleLabel").Text = stationName;
        if (crafting) Crafting.Bind(inventory, stationName, network!, stationId);
        else Trading.Bind(inventory, stationName, network, stationId);
    }

    internal async Task PrepareAsync(IInventoryView inventory, Func<Task> yield)
    {
        Unbind();
        var generation = _bindingGeneration;
        void Verify()
        {
            if (!IsInstanceValid(this) || generation != _bindingGeneration || IsQueuedForDeletion())
                throw new OperationCanceledException("Boarding presentation changed during preparation.");
        }
        async Task Yield()
        {
            Verify();
            await yield();
            Verify();
        }
        await Trading.PrepareAsync(inventory, Yield);
        Verify();
        await Crafting.PrepareAsync(inventory, Yield);
        Verify();
    }

    internal bool RefreshPrepared() => Trading.RefreshPrepared() | Crafting.RefreshPrepared();

    internal void Unbind()
    {
        _bindingGeneration++;
        Trading.Unbind();
        Crafting.Unbind();
    }

    public override void _ExitTree()
    {
        _bindingGeneration++;
        base._ExitTree();
    }
}
