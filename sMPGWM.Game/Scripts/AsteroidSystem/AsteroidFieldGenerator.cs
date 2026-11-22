using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidFieldGenerator
{
    public const string Algorithm = "splitmix64-v1;ordinal-streams;count,type,appearance,rotation;area-first;disc-sqrt";
    private const int GridSize = 128;
    private const int CandidatesPerInstance = 256;
    private const int AttemptsPerField = 4;

    public static async Task<AsteroidFieldLayout> GenerateAsync(AsteroidCatalogue catalogue, ulong seed,
        IReadOnlyList<AsteroidFieldRequest> requests, long nextInstanceId, Func<Task> yieldToFrame,
        CancellationToken cancellation = default)
    {
        if (requests.Count > 128 || nextInstanceId <= 0 || nextInstanceId > long.MaxValue - 256)
            throw new ArgumentException("Invalid asteroid field count or next instance ID.");
        cancellation.ThrowIfCancellationRequested();
        var plans = new List<PlannedInstance>();
        var fields = new AsteroidFieldRecord[requests.Count];
        var streams = new RandomStream[requests.Count];
        var seedStream = new RandomStream(seed);
        var ids = new HashSet<int>();
        for (var f = 0; f < requests.Count; f++)
        {
            var request = requests[f];
            if (request.FieldId <= 0 || !ids.Add(request.FieldId) || request.PresetIndex < 0 || request.PresetIndex >= catalogue.Fields.Count || !request.Center.IsFinite())
                throw new ArgumentException("Invalid field ID, preset index or center.");
            var preset = catalogue.Fields[request.PresetIndex];
            var maximumCoordinate = (int.MaxValue - 4.0) * GridSize;
            if (Math.Abs((double)request.Center.X) + preset.Radius > maximumCoordinate || Math.Abs((double)request.Center.Y) + preset.Radius > maximumCoordinate)
                throw new ArgumentException($"Field '{preset.Id}' is outside the supported spatial lookup range.");
            var random = new RandomStream(seedStream.Next());
            streams[f] = random;
            var count = preset.AsteroidCount.Min + random.Integer(preset.AsteroidCount.Max - preset.AsteroidCount.Min + 1);
            if (plans.Count + count > 256) throw new ArgumentException("Sampled asteroid population exceeds 256 instances.");
            fields[f] = new AsteroidFieldRecord(request.FieldId, request.PresetIndex, request.Center, count);
            for (var i = 0; i < count; i++)
            {
                var family = SelectFamily(catalogue, preset, random, i);
                var appearanceIndex = family.AppearanceIndices[random.Integer(family.AppearanceIndices.Count)];
                var rotation = Math.Min((float)(random.Unit() * Math.Tau), MathF.BitDecrement((float)Math.Tau));
                plans.Add(new PlannedInstance(f, appearanceIndex, rotation,
                    AsteroidFootprintGeometry.RotatedCells(catalogue.Appearances[appearanceIndex], rotation), preset));
            }
        }
        var accepted = new int[plans.Count];
        var acceptedCount = 0;
        var neighbors = new int[plans.Count];
        var intersections = new double[plans.Count];
        var visited = new int[plans.Count];
        var baselineTotals = new double[plans.Count];
        var stamp = 0;
        var grid = new Dictionary<(int X, int Y), List<int>>();
        var slice = Stopwatch.StartNew();
        var fieldStart = 0;
        for (var f = 0; f < fields.Length; f++)
        {
            var field = fields[f];
            var preset = catalogue.Fields[field.PresetIndex];
            var order = new int[field.InstanceCount];
            for (var i = 0; i < order.Length; i++) order[i] = fieldStart + i;
            Array.Sort(order, (left, right) => plans[left].Offsets.Length != plans[right].Offsets.Length
                ? plans[right].Offsets.Length.CompareTo(plans[left].Offsets.Length) : left.CompareTo(right));
            var retainedCount = acceptedCount;
            for (var i = 0; i < plans.Count; i++) baselineTotals[i] = plans[i].Overlap;
            var succeeded = false;
            var rejectedInstance = -1;
            for (var attempt = 0; attempt < AttemptsPerField && !succeeded; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                acceptedCount = retainedCount;
                grid.Clear();
                for (var i = 0; i < plans.Count; i++) plans[i].Overlap = baselineTotals[i];
                for (var i = 0; i < acceptedCount; i++) AddToGrid(accepted[i]);
                succeeded = true;
                foreach (var index in order)
                {
                    var plan = plans[index];
                    var placed = false;
                    for (var candidate = 0; candidate < CandidatesPerInstance; candidate++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (slice.Elapsed.TotalMilliseconds >= 4)
                        {
                            await yieldToFrame();
                            cancellation.ThrowIfCancellationRequested();
                            slice.Restart();
                        }
                        var radius = preset.Radius * Math.Sqrt(streams[f].Unit());
                        var angle = streams[f].Unit() * Math.Tau;
                        var position = field.Center + new Vector2((float)(radius * Math.Cos(angle)), (float)(radius * Math.Sin(angle)));
                        if (!position.IsFinite() || !AsteroidFootprintGeometry.InsideDisc(plan.Offsets, position, field.Center, preset.Radius)) continue;
                        plan.Position = position;
                        var neighborCount = Nearby(plan);
                        var total = 0.0;
                        var valid = true;
                        for (var n = 0; n < neighborCount; n++)
                        {
                            var other = plans[neighbors[n]];
                            var area = AsteroidFootprintGeometry.IntersectionArea(plan.Offsets, position, other.Offsets, other.Position);
                            intersections[n] = area;
                            total += area;
                            if (area > Math.Min(plan.PairLimit, other.PairLimit) * Math.Min(plan.Area, other.Area) ||
                                other.Overlap + area > other.TotalLimit * other.Area || total > plan.TotalLimit * plan.Area)
                            {
                                valid = false;
                                break;
                            }
                        }
                        if (!valid) continue;
                        plan.Overlap = total;
                        for (var n = 0; n < neighborCount; n++) plans[neighbors[n]].Overlap += intersections[n];
                        accepted[acceptedCount++] = index;
                        AddToGrid(index);
                        placed = true;
                        break;
                    }
                    if (placed) continue;
                    rejectedInstance = index - fieldStart;
                    succeeded = false;
                    break;
                }
            }
            if (!succeeded)
                throw new InvalidOperationException($"Asteroid layout failed: seed={seed}, preset={preset.Id}, field={field.FieldId}, planned_instance={rejectedInstance}, attempts={AttemptsPerField}, candidates={CandidatesPerInstance}.");
            fieldStart += field.InstanceCount;
        }
        cancellation.ThrowIfCancellationRequested();
        var instances = new AsteroidInstanceRecord[plans.Count];
        for (var i = 0; i < plans.Count; i++)
        {
            var plan = plans[i];
            instances[i] = new AsteroidInstanceRecord(nextInstanceId++, fields[plan.FieldOrdinal].FieldId,
                plan.AppearanceIndex, plan.Position, plan.Rotation);
        }
        return new AsteroidFieldLayout(seed, nextInstanceId, fields, instances);

        void AddToGrid(int index)
        {
            var plan = plans[index];
            Bounds(plan, out var minX, out var minY, out var maxX, out var maxY);
            for (var y = minY; y <= maxY; y++)
                for (var x = minX; x <= maxX; x++)
                {
                    if (!grid.TryGetValue((x, y), out var bucket)) grid.Add((x, y), bucket = new List<int>());
                    bucket.Add(index);
                }
        }

        int Nearby(PlannedInstance plan)
        {
            stamp++;
            var count = 0;
            Bounds(plan, out var minX, out var minY, out var maxX, out var maxY);
            for (var y = minY; y <= maxY; y++)
                for (var x = minX; x <= maxX; x++)
                    if (grid.TryGetValue((x, y), out var bucket))
                        foreach (var index in bucket)
                        {
                            if (visited[index] == stamp) continue;
                            visited[index] = stamp;
                            neighbors[count++] = index;
                        }
            return count;
        }
    }

    private static AsteroidFamilyDefinition SelectFamily(AsteroidCatalogue catalogue, AsteroidFieldDefinition field,
        RandomStream random, int plannedIndex)
    {
        var total = 0.0;
        foreach (var selected in field.Families)
        {
            var family = catalogue.Families[selected.FamilyIndex];
            if (plannedIndex == 0 && family.TypeId == "plain") return family;
            if (plannedIndex != 1 || family.TypeId != "plain") total += selected.Weight;
        }
        var draw = random.Unit() * total;
        AsteroidFamilyDefinition? last = null;
        foreach (var selected in field.Families)
        {
            var family = catalogue.Families[selected.FamilyIndex];
            if (plannedIndex == 1 && family.TypeId == "plain") continue;
            last = family;
            if (draw < selected.Weight) return family;
            draw -= selected.Weight;
        }
        return last ?? throw new InvalidOperationException("Field lacks an eligible family.");
    }

    private static void Bounds(PlannedInstance plan, out int minX, out int minY, out int maxX, out int maxY)
    {
        var left = double.PositiveInfinity;
        var top = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        var bottom = double.NegativeInfinity;
        foreach (var offset in plan.Offsets)
        {
            left = Math.Min(left, (double)plan.Position.X + offset.X);
            top = Math.Min(top, (double)plan.Position.Y + offset.Y);
            right = Math.Max(right, (double)plan.Position.X + offset.X);
            bottom = Math.Max(bottom, (double)plan.Position.Y + offset.Y);
        }
        minX = checked((int)Math.Floor(left / GridSize));
        minY = checked((int)Math.Floor(top / GridSize));
        maxX = checked((int)Math.Floor(right / GridSize));
        maxY = checked((int)Math.Floor(bottom / GridSize));
    }

    private sealed class PlannedInstance(int fieldOrdinal, int appearanceIndex, float rotation,
        Vector2[] offsets, AsteroidFieldDefinition field)
    {
        internal readonly int FieldOrdinal = fieldOrdinal;
        internal readonly int AppearanceIndex = appearanceIndex;
        internal readonly float Rotation = rotation;
        internal readonly Vector2[] Offsets = offsets;
        internal readonly double Area = offsets.Length / 4 * 4096;
        internal readonly double PairLimit = field.MaxPairOverlapRatio;
        internal readonly double TotalLimit = field.MaxTotalOverlapRatio;
        internal Vector2 Position;
        internal double Overlap;
    }

    private sealed class RandomStream(ulong seed)
    {
        private ulong _state = seed;

        internal ulong Next()
        {
            var value = unchecked(_state += 0x9E3779B97F4A7C15UL);
            value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
            value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
            return value ^ (value >> 31);
        }

        internal double Unit() => (Next() >> 11) * (1.0 / 9007199254740992.0);

        internal int Integer(int exclusiveMaximum)
        {
            var bound = (ulong)exclusiveMaximum;
            var threshold = unchecked(0UL - bound) % bound;
            ulong value;
            do value = Next(); while (value < threshold);
            return (int)(value % bound);
        }
    }
}
