using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.EquipmentSystem;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.MovementSystem;

/// <summary>Bounded positional records using session-scoped entity indices and caller-owned buffers.</summary>
public static class MovementWire
{
    public const int MaxPlayers = 10, MaxCommands = 6, MaxBytes = SnapshotHeaderBytes + WorldTopology.MaxEntities * SampleBytes;
    public const int SnapshotHeaderBytes = 25, SampleBytes = 83, ConfigurationBytes = 25;
    public const int BaselineSampleBytes = SampleBytes + ConfigurationBytes;
    public const int MaxBaselineBytes = SnapshotHeaderBytes + WorldTopology.MaxEntities * BaselineSampleBytes;
    public const int CommandHeaderBytes = 29, CommandBytes = 38, MaxCommandBytes = CommandHeaderBytes + MaxCommands * CommandBytes;
    public const long MaxTick = SnapshotEnvelope.MaxTick;
    private const int FlightStateBits = 3;
    private const int FlightStateMask = (1 << FlightStateBits) - 1;

    public static void SnapshotInto(Guid session, long tick, IReadOnlyList<MovementSample> samples,
        Func<string, int> entityIndex, Span<byte> destination) =>
        WriteSnapshot(session, tick, samples, entityIndex, destination, false);

    public static void BaselineInto(Guid session, long tick, IReadOnlyList<MovementSample> samples,
        Func<string, int> entityIndex, Span<byte> destination) =>
        WriteSnapshot(session, tick, samples, entityIndex, destination, true);

    private static void WriteSnapshot(Guid session, long tick, IReadOnlyList<MovementSample> samples,
        Func<string, int> entityIndex, Span<byte> destination, bool baseline)
    {
        if (session == Guid.Empty || tick < 0 || tick > MaxTick || samples.Count > WorldTopology.MaxEntities ||
            destination.Length != SnapshotHeaderBytes + samples.Count * (baseline ? BaselineSampleBytes : SampleBytes))
            throw new ArgumentException("Invalid movement snapshot or buffer size.");
        var writer = new Writer(destination);
        writer.Guid(session); writer.Long(tick); writer.Byte((byte)samples.Count);
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            var index = entityIndex(sample.Entity);
            if (index <= 0) throw new ArgumentException("Movement entity has no session index.");
            if ((int)sample.FlightState > FlightStateMask || sample.BelowMaxSpeedTicks > (byte.MaxValue >> FlightStateBits))
                throw new ArgumentException("Flight state or cruise counter exceeds the movement byte.");
            writer.Int(sample.Peer); writer.Int(index);
            writer.Long(sample.Generation); writer.Long(sample.Revision);
            writer.Vector(sample.Position); writer.Float(sample.Rotation); writer.Vector(sample.Velocity);
            writer.Input(sample.Input); writer.Long(sample.Arrival);
            writer.Byte((byte)((int)sample.FlightState | (sample.BelowMaxSpeedTicks << FlightStateBits)));
            writer.Long(sample.ConfigurationRevision);
            if (baseline) writer.Configuration(sample.Configuration);
        }
    }

    public static bool ReadSnapshot(ReadOnlySpan<byte> bytes, Func<int, string?> resolveEntity,
        MovementConfigurationCache configurations, List<MovementSample> samples, out Guid session, out long tick) =>
        ReadSnapshot(bytes, resolveEntity, configurations, samples, false, out session, out tick);

    public static bool ReadBaseline(ReadOnlySpan<byte> bytes, Func<int, string?> resolveEntity,
        List<MovementSample> samples, out Guid session, out long tick) =>
        ReadSnapshot(bytes, resolveEntity, null, samples, true, out session, out tick);

    private static bool ReadSnapshot(ReadOnlySpan<byte> bytes, Func<int, string?> resolveEntity,
        MovementConfigurationCache? configurations, List<MovementSample> samples, bool baseline, out Guid session, out long tick)
    {
        samples.Clear(); session = default; tick = 0;
        if (bytes.Length < SnapshotHeaderBytes || bytes.Length > (baseline ? MaxBaselineBytes : MaxBytes)) return false;
        var reader = new Reader(bytes);
        session = reader.Guid(); tick = reader.Long(); var count = reader.Byte();
        if (session == Guid.Empty || tick < 0 || tick > MaxTick || count > WorldTopology.MaxEntities ||
            bytes.Length != SnapshotHeaderBytes + count * (baseline ? BaselineSampleBytes : SampleBytes)) return false;
        for (var i = 0; i < count; i++)
        {
            var peer = reader.Int(); var index = reader.Int(); var entity = resolveEntity(index);
            var generation = reader.Long(); var revision = reader.Long();
            var position = reader.Vector(); var rotation = reader.Float(); var velocity = reader.Vector();
            var input = reader.Input(out var validInput); var arrival = reader.Long();
            var flight = reader.Byte();
            var flightState = (FlightState)(flight & FlightStateMask);
            var belowMaxSpeedTicks = (byte)(flight >> FlightStateBits);
            var configurationRevision = reader.Long();
            var configuration = default(MovementConfiguration);
            var validConfiguration = entity != null;
            if (baseline) configuration = reader.Configuration(out validConfiguration);
            else if (entity != null) validConfiguration = configurations!.TryResolve(entity, configurationRevision, out configuration);
            if (peer < 0 || index <= 0 || entity == null || generation < 0 || revision < 0 ||
                !position.IsFinite() || !velocity.IsFinite() || !float.IsFinite(rotation) || !validInput ||
                arrival < 0 || arrival > MaxTick || configurationRevision < 0 || !validConfiguration ||
                !ValidFlight(flightState, belowMaxSpeedTicks, configuration.OperatingPermission)) { samples.Clear(); return false; }
            for (var j = 0; j < samples.Count; j++)
                if ((peer != 0 && samples[j].Peer == peer) || samples[j].Entity == entity) { samples.Clear(); return false; }
            samples.Add(new(peer, entity, generation, revision, position, rotation, velocity, input, arrival, flightState,
                configurationRevision, configuration, belowMaxSpeedTicks));
        }
        return true;
    }

    private static bool ValidFlight(FlightState state, byte belowMaxSpeedTicks, bool powered) => state switch
    {
        FlightState.Idle or FlightState.Floating => belowMaxSpeedTicks == 0,
        FlightState.Accelerating or FlightState.Afterburning => powered && belowMaxSpeedTicks == 0,
        FlightState.FlyingMaxSpeed => powered && belowMaxSpeedTicks < MovementPhysics.CruiseExitTicks,
        _ => false
    };

    public static void CommandsInto(Guid session, int entity, long generation, ReadOnlySpan<MovementCommand> commands,
        Span<byte> destination)
    {
        if (session == Guid.Empty || entity <= 0 || generation < 0 || commands.Length is < 1 or > MaxCommands ||
            destination.Length != CommandHeaderBytes + commands.Length * CommandBytes)
            throw new ArgumentException("Invalid movement commands or buffer size.");
        var writer = new Writer(destination);
        writer.Guid(session); writer.Int(entity); writer.Long(generation); writer.Byte((byte)commands.Length);
        foreach (ref readonly var command in commands)
        {
            writer.Long(command.Tick);
            writer.Input(command.Input);
            writer.Long(command.Input.WeaponTarget);
        }
    }

    public static bool ReadCommands(ReadOnlySpan<byte> bytes, Span<MovementCommand> commands, out Guid session,
        out int entity, out long generation, out int count)
    {
        session = default; entity = 0; generation = 0; count = 0;
        if (bytes.Length < CommandHeaderBytes || bytes.Length > MaxCommandBytes) return false;
        var reader = new Reader(bytes);
        session = reader.Guid(); entity = reader.Int(); generation = reader.Long(); var length = reader.Byte();
        if (session == Guid.Empty || entity <= 0 || generation < 0 || length is < 1 or > MaxCommands ||
            commands.Length < length || bytes.Length != CommandHeaderBytes + length * CommandBytes) return false;
        var previous = -1L;
        for (var i = 0; i < length; i++)
        {
            var tick = reader.Long();
            var input = reader.Input(out var valid) with { WeaponTarget = reader.Long() };
            if (tick <= previous || tick > MaxTick || !valid || !ValidTarget(input.WeaponTarget)) return false;
            commands[i] = new(tick, input); previous = tick;
        }
        count = length;
        return true;
    }

    public static bool Valid(ShipInputState input) => input.Direction.IsFinite() && input.Direction.LengthSquared() <= 1.001f &&
        float.IsFinite(input.AimAngle) && input.FireMask <= 3 && input.WeaponRevision >= 0 && input.WeaponRevision < long.MaxValue &&
        (!input.AlignBeforeFire || input.HasAim && input.FireMask != 0) && ValidTarget(input.WeaponTarget);

    private static bool ValidTarget(long target) => target is > -long.MaxValue and <= int.MaxValue;

    internal ref struct Writer(Span<byte> bytes)
    {
        private Span<byte> _bytes = bytes;
        public void Byte(byte value) { _bytes[0] = value; _bytes = _bytes[1..]; }
        public void Int(int value) { BinaryPrimitives.WriteInt32LittleEndian(_bytes, value); _bytes = _bytes[4..]; }
        public void Long(long value) { BinaryPrimitives.WriteInt64LittleEndian(_bytes, value); _bytes = _bytes[8..]; }
        public void Float(float value) { BinaryPrimitives.WriteSingleLittleEndian(_bytes, value); _bytes = _bytes[4..]; }
        public void Guid(Guid value) { value.TryWriteBytes(_bytes); _bytes = _bytes[16..]; }
        public void Vector(Vector2 value) { Float(value.X); Float(value.Y); }
        public void Input(ShipInputState value)
        {
            Vector(value.Direction); Float(value.AimAngle);
            Byte((byte)((value.HasAim ? 1 : 0) | (value.Afterburner ? 2 : 0) | (value.Brake ? 4 : 0) |
                        (value.AutomaticBraking ? 8 : 0) | (value.AlignBeforeFire ? 16 : 0)));
            Byte(value.FireMask); Long(value.WeaponRevision);
        }
        public void Configuration(MovementConfiguration value)
        {
            Float(value.Speed); Float(value.AfterBurnerSpeed); Float(value.RotationSpeed);
            Float(value.Acceleration); Float(value.AfterBurnerAcceleration); Float((float)value.Mass); Byte((byte)((value.OperatingPermission ? 1 : 0) | (value.HasEngine ? 2 : 0)));
        }
    }

    internal ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _bytes = bytes;
        public byte Byte() { var value = _bytes[0]; _bytes = _bytes[1..]; return value; }
        public int Int() { var value = BinaryPrimitives.ReadInt32LittleEndian(_bytes); _bytes = _bytes[4..]; return value; }
        public long Long() { var value = BinaryPrimitives.ReadInt64LittleEndian(_bytes); _bytes = _bytes[8..]; return value; }
        public float Float() { var value = BinaryPrimitives.ReadSingleLittleEndian(_bytes); _bytes = _bytes[4..]; return value; }
        public Guid Guid() { var value = new Guid(_bytes[..16]); _bytes = _bytes[16..]; return value; }
        public Vector2 Vector() => new(Float(), Float());
        public ShipInputState Input(out bool valid)
        {
            var direction = Vector(); var angle = Float(); var flags = Byte();
            var value = new ShipInputState(direction, angle, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0,
                (flags & 8) != 0, Byte(), Long()) { AlignBeforeFire = (flags & 16) != 0 };
            valid = flags <= 31 && Valid(value);
            return value;
        }
        public MovementConfiguration Configuration(out bool valid)
        {
            var speed = Float(); var afterburner = Float(); var rotation = Float();
            var acceleration = Float(); var afterburnerAcceleration = Float(); var mass = Float(); var flags = Byte();
            var enabled = (flags & 1) != 0;
            var value = new MovementConfiguration
            {
                Speed = speed, AfterBurnerSpeed = afterburner, RotationSpeed = rotation,
                Acceleration = acceleration, AfterBurnerAcceleration = afterburnerAcceleration,
                Mass = mass, HasEngine = (flags & 2) != 0, OperatingPermission = enabled
            };
            valid = flags <= 3 && value.IsValid && (!enabled || value.HasEngine);
            return value;
        }
    }
}
