using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    // Only the renderer stream can reuse overlays. Native inspection always samples the current state.
    internal bool ThrottleWorkerDebug { get; init; }
    private DebugView? workerDebug;
    private double workerDebugAt;

    internal void InvalidateWorkerDebug() => workerDebug = null;

    private DebugView? SnapshotDebugView()
    {
        if (!ThrottleWorkerDebug) return MakeDebugView();
        if (workerDebug?.Mode == debugMode && elapsed >= workerDebugAt && elapsed - workerDebugAt < .5 &&
            (debugMode != "traffic" || !Layout.SignalSites.Any(s => SignalChanged(s.Node))))
            return workerDebug;
        workerDebugAt = elapsed;
        return workerDebug = MakeDebugView();

        bool SignalChanged(int id) => TownLayout.SignalPhaseAt(id, elapsed) != TownLayout.SignalPhaseAt(id, workerDebugAt);
    }
}

// One stream per simulation owner. The first advance after Initialize carries all identities,
// appearances, apartment addresses and layout. Each later packet contains every dynamic value
// at full precision, so it never depends on a prior position or visibility transition.
internal sealed class WorkerSnapshots
{
    private readonly ArrayBufferWriter<byte> buffer = new(64 * 1024);
    private TownSimulation.DebugView? lastDebug;
    private TownSimulation.ApartmentPose[]? lastRooms;
    private TownSimulation.PlaceHours[]? lastPlaces;
    private TownSimulation.LiveMoment[]? lastMoments;
    private int sequence;

    public int FirstSnapshotBytes { get; private set; }
    public int LastSnapshotBytes { get; private set; }
    public long SnapshotBytes { get; private set; }
    public int MaxUpdateBytes { get; private set; }
    public int DebugUpdates { get; private set; }

    public string Encode(TownSimulation.Snapshot snapshot)
    {
        string json;
        if (sequence == 0)
        {
            json = SnapshotJson.Serialize(snapshot);
            LastSnapshotBytes = FirstSnapshotBytes = Encoding.UTF8.GetByteCount(json);
        }
        else
        {
            buffer.ResetWrittenCount();
            using var writer = new Utf8JsonWriter(buffer);
            WriteUpdate(writer, snapshot);
            writer.Flush();
            json = Encoding.UTF8.GetString(buffer.WrittenSpan);
            LastSnapshotBytes = buffer.WrittenCount;
            if (snapshot.Debug is null) MaxUpdateBytes = Math.Max(MaxUpdateBytes, LastSnapshotBytes);
        }
        SnapshotBytes += LastSnapshotBytes;
        if (snapshot.Debug is not null && !ReferenceEquals(lastDebug, snapshot.Debug)) DebugUpdates++;
        lastDebug = snapshot.Debug;
        lastRooms = snapshot.Apartments;
        lastPlaces = snapshot.Places;
        lastMoments = snapshot.Moments;
        sequence++;
        return json;
    }

    // The matching decoder is wwwroot/js/worker-snapshots.js. Arrays keep field names and
    // immutable metadata off the hot path without quantizing coordinates, phases or times.
    private void WriteUpdate(Utf8JsonWriter writer, TownSimulation.Snapshot snapshot)
    {
        writer.WriteStartObject();
        writer.WriteNumber("sequence", sequence);
        writer.WriteNumber("time", snapshot.Time);
        writer.WriteNumber("elapsed", snapshot.Elapsed);
        writer.WriteString("weather", snapshot.Weather);
        writer.WriteBoolean("paused", snapshot.Paused);
        writer.WriteNumber("speed", snapshot.Speed);
        writer.WriteStartArray("cars");
        foreach (var car in snapshot.Cars)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(car.X);
            writer.WriteNumberValue(car.Z);
            writer.WriteNumberValue(car.Yaw);
            writer.WriteNumberValue(car.Velocity);
            writer.WriteStringValue(car.Status);
            writer.WriteBooleanValue(car.Active);
            writer.WriteNumberValue(car.Turn);
            writer.WriteStartArray();
            foreach (var occupant in car.Occupants!) writer.WriteNumberValue(occupant);
            writer.WriteEndArray();
            writer.WriteBooleanValue(car.Broken);
            writer.WriteNumberValue(car.Revision);
            writer.WriteNumberValue((car.Driving ? 1 : 0) | (car.Responding ? 2 : 0) | (car.Boarding ? 4 : 0));
            if (car.Hood != 0) writer.WriteNumberValue(car.Hood);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("neighbors");
        foreach (var person in snapshot.Neighbors)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(person.X);
            writer.WriteNumberValue(person.Z);
            writer.WriteNumberValue(person.Yaw);
            writer.WriteStringValue(person.State);
            writer.WriteNumberValue(person.Phase);
            writer.WriteNumberValue((person.Active ? 1 : 0) | (person.Walking ? 2 : 0) | (person.Inside ? 4 : 0));
            writer.WriteNumberValue(person.ActionProgress);
            if (person.VehicleId is int id) writer.WriteNumberValue(id);
            else writer.WriteNullValue();
            writer.WriteStringValue(person.Activity);
            writer.WriteStringValue(person.Emotion);
            writer.WriteNumberValue(person.Revision);
            writer.WriteStringValue(person.CarriedItem);
            if (person.Interaction is not null)
                JsonSerializer.Serialize(writer, person.Interaction, SnapshotJsonContext.Default.ActivityPose);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        if (!ReferenceEquals(lastDebug, snapshot.Debug))
        {
            writer.WritePropertyName("debug");
            if (snapshot.Debug is null) writer.WriteNullValue();
            else JsonSerializer.Serialize(writer, snapshot.Debug, SnapshotJsonContext.Default.DebugView);
        }
        writer.WritePropertyName("train");
        JsonSerializer.Serialize(writer, snapshot.Train!, SnapshotJsonContext.Default.TrainPose);
        if (!snapshot.Apartments.AsSpan().SequenceEqual(lastRooms))
        {
            writer.WriteStartArray("apartments");
            foreach (var room in snapshot.Apartments!)
                writer.WriteNumberValue((room.Occupied ? 1 : 0) | (room.Sleeping ? 2 : 0) | (room.Lit ? 4 : 0));
            writer.WriteEndArray();
        }
        if (!snapshot.Places.AsSpan().SequenceEqual(lastPlaces))
        {
            writer.WriteStartArray("places");
            foreach (var place in snapshot.Places!)
                writer.WriteNumberValue(place.Visitors * 2 + (place.Open ? 1 : 0));
            writer.WriteEndArray();
        }
        writer.WriteStartArray("signals");
        foreach (var phase in snapshot.Signals!) writer.WriteStringValue(phase);
        writer.WriteEndArray();
        if (snapshot.Service is not null)
        {
            writer.WritePropertyName("service");
            JsonSerializer.Serialize(writer, snapshot.Service, SnapshotJsonContext.Default.ServicePose);
        }
        if (snapshot.Repairs is { Length: > 0 })
        {
            writer.WritePropertyName("repairs");
            JsonSerializer.Serialize(writer, snapshot.Repairs, SnapshotJsonContext.Default.RecoveryPoseArray);
        }
        if (snapshot.Strays is { Length: > 0 })
        {
            writer.WritePropertyName("strays");
            JsonSerializer.Serialize(writer, snapshot.Strays, SnapshotJsonContext.Default.StrayPoseArray);
        }
        if (snapshot.GroundMarks is { Length: > 0 })
        {
            writer.WritePropertyName("groundMarks");
            JsonSerializer.Serialize(writer, snapshot.GroundMarks, SnapshotJsonContext.Default.GroundMarkArray);
        }
        if (snapshot.Pepper is not null)
        {
            writer.WritePropertyName("pepper");
            JsonSerializer.Serialize(writer, snapshot.Pepper, SnapshotJsonContext.Default.DogPose);
        }
        if (snapshot.Fire != null)
        {
            writer.WritePropertyName("fire");
            JsonSerializer.Serialize(writer, snapshot.Fire, SnapshotJsonContext.Default.FirePose);
        }
        if (snapshot.Visitors is { Length: > 0 })
        {
            writer.WritePropertyName("visitors");
            JsonSerializer.Serialize(writer, snapshot.Visitors, SnapshotJsonContext.Default.VisitorPoseArray);
        }
        if (!snapshot.Moments.AsSpan().SequenceEqual(lastMoments))
        {
            writer.WritePropertyName("moments");
            JsonSerializer.Serialize(writer, snapshot.Moments!, SnapshotJsonContext.Default.LiveMomentArray);
        }
        writer.WriteEndObject();
    }
}
