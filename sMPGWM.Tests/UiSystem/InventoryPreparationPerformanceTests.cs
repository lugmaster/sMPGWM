using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System.Diagnostics;
using System.Text.Json;
using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

// Invoked by the separate frame-driven engine host, never by the synchronous NUnit host.
public static class InventoryPreparationPerformanceTests
{
    public static async Task<int> Run(Node host, string output, string mode, string temperature)
    {
        if (mode == "server") return await InventorySessionPreparationBenchmark.RunServerAsync(host, output);
        var failures = new List<string>();
        var samples = new List<Sample>();
        var frames = new List<double>();
        var frameTimes = new List<double>();
        var frameDiagnostics = new List<FrameDiagnostic>();
        var clock = Stopwatch.StartNew();
        var previousFrame = clock.Elapsed.TotalMilliseconds;
        void Frame()
        {
            var now = clock.Elapsed.TotalMilliseconds;
            frames.Add(now - previousFrame);
            frameTimes.Add(now);
            frameDiagnostics.Add(new FrameDiagnostic(
                Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000,
                Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000,
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), DisplayServer.WindowIsFocused(),
                Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)));
            previousFrame = now;
        }
        RenderingServer.FramePostDraw += Frame;
        InventorySessionPreparationBenchmark? sessionContext = null;
        UiCanvas? canvas = null;
        InventoryPreparationFixture? fixture = null;
        var seedMs = 0d;
        var preparationMs = 0d;
        var sessionLoadingMs = 0d;
        var preparationFrames = Array.Empty<double>();
        var baselineFrames = Array.Empty<double>();
        var nodeCreations = 0;
        void Added(Node node) { if (node is Control) nodeCreations++; }
        host.GetTree().NodeAdded += Added;
        var prepared = temperature != "cold";
        var metadata = new
        {
            mode, temperature, build = "Release", occupied = 4000, allocated = 4032,
            startup_coverage = mode switch
            {
                "host" => "GameSessionFactory LAN host startup",
                "client-session" => "GameSessionFactory LAN joining client; authoritative baseline replication",
                "restored-session" => "GameSessionFactory restored LAN host startup",
                _ => "Production presentation only"
            },
            no_open_baseline_frames = 180,
            renderer = RenderingServer.GetCurrentRenderingMethod(), driver = RenderingServer.GetCurrentRenderingDriverName(),
            adapter = RenderingServer.GetVideoAdapterName(), vendor = RenderingServer.GetVideoAdapterVendor(),
            driver_info = OS.GetVideoAdapterDriverInfo(), cpu = OS.GetProcessorName(), os = OS.GetName(),
            viewport = host.GetViewport().GetVisibleRect().Size.ToString(), godot = Engine.GetVersionInfo().ToString()
        };
        try
        {
            InventoryPreparationFixture.Require(DisplayServer.GetName() != "headless", "A real renderer is required.");
            if (mode is "host" or "restored-session" or "client-session")
            {
                InventoryPreparationFixture.Require(prepared, "Cold mode is only supported for direct presentation.");
                var start = frames.Count;
                sessionContext = await InventorySessionPreparationBenchmark.StartAsync(host, mode);
                fixture = sessionContext.Fixture;
                canvas = sessionContext.Canvas;
                seedMs = sessionContext.SeedMs;
                preparationMs = sessionContext.InventoryPreparationMs;
                sessionLoadingMs = sessionContext.LoadingMs;
                preparationFrames = frames.GetRange(start, frames.Count - start).ToArray();
            }
            else
            {
                var seed = Stopwatch.StartNew();
                fixture = new InventoryPreparationFixture(mode == "restored-presentation");
                seedMs = seed.Elapsed.TotalMilliseconds;
                canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
                host.AddChild(canvas);
                canvas.BindInventory(fixture.Inventory, fixture.Equipment, fixture.Transfers);
                canvas.InventoryEditAvailabilityChanged += available =>
                {
                    if (available) canvas.SetInventoryEditSession(fixture.Transfers.OpenEditSession());
                    else fixture.Transfers.RevokeEditSession();
                };
                ModalController.Instance.ShowLoadingScreen(() => (95d, "Preparing inventory..."));
                await Draw(host);
                var preparationStart = frames.Count;
                var preparation = Stopwatch.StartNew();
                if (prepared) await canvas.PrepareInventoryPresentationAsync(CancellationToken.None);
                preparationMs = preparation.Elapsed.TotalMilliseconds;
                preparationFrames = frames.GetRange(preparationStart, frames.Count - preparationStart).ToArray();
                ModalController.Instance.HideLoadingScreen();
                canvas.SetNavigationEnabled(true);
            }
            var frameStart = frames.Count;
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var row = manager.GetNode<Control>("WindowScroll/WindowRow");
            InventoryMenu? menu = row.GetChildCount() == 0 ? null : row.GetChild<InventoryMenu>(0);
            ItemGrid? grid = menu?.GetNode<ItemGrid>("%PlayerInventory/%InventoryContainer/%ItemGrid");
            var originalMenu = menu;
            var originalCells = CaptureCells(grid);
            var originalBindings = CaptureBindings(grid);
            for (var i = 0; i < 10; i++) await Draw(host);
            frameStart = frames.Count;
            for (var i = 0; i < 180; i++) await Draw(host);
            baselineFrames = frames.GetRange(frameStart, frames.Count - frameStart).ToArray();
            fixture.AssertFull();
            var first = await Measure("first-open", () => canvas.OpenMenu(UiWindowId.InventoryMenu));
            menu = row.GetChild<InventoryMenu>(0);
            grid = menu.GetNode<ItemGrid>("%PlayerInventory/%InventoryContainer/%ItemGrid");
            if (prepared)
            {
                Check(ReferenceEquals(menu, originalMenu), "First opening replaced the prepared menu.");
                Check(SameCells(originalCells, grid), "First opening replaced or grew the prepared pool.");
                Check(SameBindings(originalBindings, grid), "First opening replaced unchanged cell bindings.");
                Check(first.ControlsCreated == 0, "First opening constructed controls.");
                Check(first.CpuMs <= 8, $"First opening CPU {first.CpuMs:F3} ms > 8 ms.");
                Check(first.AllocatedBytes <= 65536, $"First opening allocated {first.AllocatedBytes} bytes > 64 KiB.");
                Check(first.FirstDrawMs <= 33.4, $"First rendered opening {first.FirstDrawMs:F3} ms > 33.4 ms.");
            }
            for (var i = 0; i < 30; i++)
            {
                canvas.CloseMenu(UiWindowId.InventoryMenu);
                await Draw(host);
                fixture.AssertFull();
                var bindings = CaptureBindings(grid);
                var sample = await Measure("reopen", () => canvas.OpenMenu(UiWindowId.InventoryMenu));
                Check(sample.ControlsCreated == 0, "Reopening constructed controls.");
                Check(SameBindings(bindings, grid), "Reopening replaced unchanged cell bindings.");
                Check(sample.AllocatedBytes <= 65536, "Reopening exceeded 64 KiB allocated.");
            }
            var reopen = new List<double>();
            foreach (var sample in samples) if (sample.Name == "reopen") reopen.Add(sample.CpuMs);
            reopen.Sort();
            Check(reopen[28] <= 4, $"Reopen p95 {reopen[28]:F3} ms > 4 ms.");
            Check(reopen[29] <= 8, $"Reopen max {reopen[29]:F3} ms > 8 ms.");
            var pool = CaptureCells(grid);
            var seen = new HashSet<ItemEntityId>();
            var step = Math.Max(1, grid.Cells.Count / 2);
            for (var position = 0; position < grid.LogicalCount; position += step)
            {
                var target = position;
                await Operation("scroll", () => grid.ScrollToIndex(target));
                foreach (var cell in grid.Cells)
                    if (cell.Visible && cell.Binding is ItemCellBinding { Entity: { } item })
                    {
                        seen.Add(item.Id);
                        Check(fixture.Inventory.ItemStore.GetItem(item.Id).Count == item.Count, "Stale displayed item count.");
                        var label = cell.GetNode<Label>("QuantityLabel");
                        Check(label.Text == (item.ItemDefinition.CanStack ? IconDisplayData.FormatQuantity(item.Count) : ""),
                            "Quantity label disagrees with item count.");
                    }
                Check(SameCells(pool, grid), "Scrolling replaced or grew the prepared pool.");
            }
            Check(seen.Count == 4000, $"Scrolling reached {seen.Count} of 4,000 items.");
            var view = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            var tabs = view.GetNode<TabBar>("%CategoryTabs");
            for (var index = 1; index < tabs.TabCount; index++)
            {
                var tab = index;
                await Operation("tab-" + tabs.GetTabMetadata(index).AsString(), () => tabs.CurrentTab = tab);
            }
            await Operation("tab-all", () => tabs.CurrentTab = 0);
            var equipmentTabs = menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
            for (var index = 1; index < equipmentTabs.GetTabCount(); index++)
            {
                var tab = index;
                await Operation("equipment-tab-" + index, () => equipmentTabs.CurrentTab = tab);
            }
            await Operation("equipment-tab-ship", () => equipmentTabs.CurrentTab = 0);
            var search = view.GetNode<LineEdit>("FilterToolbar/LineEdit");
            await Operation("search", () => { search.Text = "Hydrogen"; search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text); });
            await Operation("clear-search", () => { search.Text = ""; search.EmitSignal(LineEdit.SignalName.TextChanged, ""); });
            var sort = view.GetNode<OptionButton>("FilterToolbar/SortSelector");
            await Operation("sort-descending", () => sort.EmitSignal(OptionButton.SignalName.ItemSelected, 1L));
            await Operation("sort-ascending", () => sort.EmitSignal(OptionButton.SignalName.ItemSelected, 0L));
            var quantities = fixture.Quantities();
            var emptyIndex = -1;
            for (var i = 0; i < grid.LogicalCount; i++)
                if (grid.BindingAt(i) is ItemCellBinding { Entity: null }) { emptyIndex = i; break; }
            InventoryPreparationFixture.Require(emptyIndex > 0, "No empty destination.");
            await Position(emptyIndex - 1);
            var movedId = ((ItemCellBinding)grid.BindingAt(emptyIndex - 1)!).Entity!.Id;
            await Operation("move-to-empty", () => ClickPair(emptyIndex - 1, emptyIndex));
            Check(((ItemCellBinding)grid.BindingAt(emptyIndex)!).Entity?.Id == movedId, "Visual move lost item identity.");
            await Operation("move-back", () => ClickPair(emptyIndex, emptyIndex - 1));
            var unlike = -1;
            for (var i = 1; i < grid.LogicalCount; i++)
                if (grid.BindingAt(i - 1) is ItemCellBinding { Entity: { } left } &&
                    grid.BindingAt(i) is ItemCellBinding { Entity: { } right } && left.DefinitionId != right.DefinitionId)
                { unlike = i - 1; break; }
            InventoryPreparationFixture.Require(unlike >= 0, "No unlike swap pair.");
            await Position(unlike);
            var swapId = ((ItemCellBinding)grid.BindingAt(unlike)!).Entity!.Id;
            await Operation("swap", () => ClickPair(unlike, unlike + 1));
            Check(((ItemCellBinding)grid.BindingAt(unlike + 1)!).Entity?.Id == swapId, "Visual swap lost item identity.");
            await Operation("swap-back", () => ClickPair(unlike + 1, unlike));
            CheckQuantities(quantities);
            canvas.CloseMenu(UiWindowId.InventoryMenu);
            if (sessionContext != null) await sessionContext.ChangeClosedCargoAsync();
            else InventoryPreparationFixture.Require(fixture.Inventory.ItemStore.CreateItems(fixture.Inventory.ItemContainer, "hydrogen", 1)
                == InventoryResult.Success, "Closed cargo change failed.");
            fixture.AssertFull();
            await Draw(host);
            var changed = await Measure("changed-closed-open", () => canvas.OpenMenu(UiWindowId.InventoryMenu));
            Check(changed.CpuMs <= 8, "Changed closed opening CPU exceeded 8 ms.");
            Check(changed.FirstDrawMs <= 33.4, "Changed closed opening exceeded 33.4 ms to first draw.");
            var a = Find(fixture.PartialStackA);
            var b = Find(fixture.PartialStackB);
            await Position(Math.Min(a, b));
            quantities = fixture.Quantities();
            fixture.AssertFull();
            var revision = fixture.Inventory.Revision;
            await Operation("merge", () => ClickPair(a, b));
            if (mode == "client-session")
            {
                var deadline = clock.Elapsed.TotalSeconds + 2;
                while (fixture.Inventory.Revision == revision && clock.Elapsed.TotalSeconds < deadline) await Draw(host);
            }
            Check(fixture.Inventory.InventorySnapshot.Occupied.Count == 3999, "Merge did not reduce occupancy to 3,999.");
            Check(fixture.Inventory.Revision > revision, "Merge did not advance authoritative revision.");
            CheckQuantities(quantities);

            async Task Position(int index) { grid.ScrollToIndex(index); await Draw(host); }
            int Find(ItemEntityId id)
            {
                for (var i = 0; i < grid.LogicalCount; i++)
                    if (grid.BindingAt(i) is ItemCellBinding { Entity: { } entity } && entity.Id == id) return i;
                throw new InvalidOperationException("Item missing from presentation.");
            }
            void ClickPair(int source, int destination)
            {
                canvas.SetInventoryEditSession(fixture.Transfers.OpenEditSession());
                Click(CellAt(source));
                Click(CellAt(destination));
            }
            ClickableIcon CellAt(int index)
            {
                var binding = (ItemCellBinding)grid.BindingAt(index)!;
                foreach (var cell in grid.Cells)
                    if (cell.Binding is ItemCellBinding actual && actual.Location == binding.Location &&
                        actual.Entity?.Id == binding.Entity?.Id) return cell;
                throw new InvalidOperationException($"Logical slot {index} is not in the visible pool.");
            }
            void CheckQuantities(Dictionary<string, long> expected)
            {
                var actual = fixture.Quantities();
                Check(actual.Count == expected.Count, "Definition count changed.");
                foreach (var entry in expected)
                    Check(actual.TryGetValue(entry.Key, out var value) && value == entry.Value, "Quantity changed for " + entry.Key);
            }
            async Task Operation(string name, Action action)
            {
                fixture.AssertFull();
                var sample = await Measure(name, action);
                Check(sample.CpuMs <= 33.4, $"{name} CPU {sample.CpuMs:F3} ms > 33.4 ms.");
                foreach (var interval in sample.FrameIntervalsMs)
                    Check(interval <= 33.4, $"{name} frame {interval:F3} ms > 33.4 ms.");
            }
        }
        catch (Exception error) { failures.Add(error.ToString()); }
        finally
        {
            RenderingServer.FramePostDraw -= Frame;
            host.GetTree().NodeAdded -= Added;
            if (sessionContext != null) sessionContext.Dispose();
            else if (canvas != null) canvas.Free();
            fixture?.Dispose();
            ModalController.Instance.HideLoadingScreen();
        }
        var report = new { metadata, seed_ms = seedMs, preparation_ms = preparationMs, session_loading_ms = sessionLoadingMs,
            preparation_scope = "Inventory presentation",
            preparation_frame_scope = sessionContext == null ? "Inventory presentation" : "Entire real session loading including definitions, asteroid assets, world and inventory",
            preparation_frame_intervals_ms = preparationFrames, no_open_frame_intervals_ms = baselineFrames,
            samples, all_frame_intervals_ms = frames, frame_completion_timestamps_ms = frameTimes,
            frame_diagnostics = frameDiagnostics,
            full_bind_count = (int?)null, binding_reuse_checked = true,
            limitations = new[] { mode is "host" or "restored-session" or "client-session" ? "LAN transport; Steam transport not exercised" : "No network session startup or world rendering load", "Full-bind count inferred from binding identity; no direct counter", "Preparation slices not instrumented separately from frame intervals" },
            failures, passed = failures.Count == 0 };
        File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        LogManager.Info($"Inventory benchmark: {samples.Count} samples; {failures.Count} failures; {output}", channel: "InventoryPreparationPerformanceTests");
        foreach (var failure in failures) LogManager.Error(failure, channel: "InventoryPreparationPerformanceTests");
        return failures.Count == 0 ? 0 : 1;

        void Check(bool condition, string message) { if (!condition) failures.Add(message); }
        async Task<Sample> Measure(string name, Action action)
        {
            await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
            var frameIndex = frames.Count;
            var controls = nodeCreations;
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var started = clock.Elapsed.TotalMilliseconds;
            action();
            var cpu = clock.Elapsed.TotalMilliseconds - started;
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            await Draw(host);
            var firstDraw = clock.Elapsed.TotalMilliseconds - started;
            await Draw(host);
            if (mode == "client-session") for (var frame = 0; frame < 3; frame++) await Draw(host);
            var created = nodeCreations - controls;
            var sample = new Sample(name, cpu, firstDraw, bytes, created, frames.GetRange(frameIndex, frames.Count - frameIndex).ToArray(),
                frameDiagnostics.GetRange(frameIndex, frameDiagnostics.Count - frameIndex).ToArray());
            samples.Add(sample);
            return sample;
        }
    }

    private static async Task Draw(Node host) => await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private static void Click(ClickableIcon cell)
    {
        using var down = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true };
        using var up = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false };
        cell._GuiInput(down);
        cell._GuiInput(up);
    }
    private static ClickableIcon[] CaptureCells(ItemGrid? grid)
    {
        if (grid == null) return Array.Empty<ClickableIcon>();
        var cells = new ClickableIcon[grid.Cells.Count];
        for (var i = 0; i < cells.Length; i++) cells[i] = grid.Cells[i];
        return cells;
    }
    private static object?[] CaptureBindings(ItemGrid? grid)
    {
        if (grid == null) return Array.Empty<object?>();
        var bindings = new object?[grid.Cells.Count];
        for (var i = 0; i < bindings.Length; i++) bindings[i] = grid.Cells[i].Binding;
        return bindings;
    }
    private static bool SameCells(ClickableIcon[] cells, ItemGrid grid)
    {
        if (cells.Length != grid.Cells.Count) return false;
        for (var i = 0; i < cells.Length; i++) if (!ReferenceEquals(cells[i], grid.Cells[i])) return false;
        return true;
    }
    private static bool SameBindings(object?[] bindings, ItemGrid grid)
    {
        if (bindings.Length != grid.Cells.Count) return false;
        for (var i = 0; i < bindings.Length; i++) if (!ReferenceEquals(bindings[i], grid.Cells[i].Binding)) return false;
        return true;
    }
    private sealed record Sample(string Name, double CpuMs, double FirstDrawMs, long AllocatedBytes,
        int ControlsCreated, double[] FrameIntervalsMs, FrameDiagnostic[] FrameDiagnostics);
    private readonly record struct FrameDiagnostic(double ProcessMs, double PhysicsMs, int Gen0Collections, int Gen1Collections, int Gen2Collections, bool WindowFocused, double DrawCalls);
}

