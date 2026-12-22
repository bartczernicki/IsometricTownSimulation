using System.Runtime.InteropServices;

namespace Americana.Simulation.Intelligence;

internal enum BehaviorStatus { Failure, Running, Success }
internal abstract class BehaviorNode<T>(string name)
{
    public string Name { get; } = name;
    public abstract BehaviorStatus Tick(T context);
}
internal sealed class BehaviorLeaf<T>(string name, Func<T, BehaviorStatus> tick) : BehaviorNode<T>(name)
{
    public override BehaviorStatus Tick(T context) => tick(context);
}
internal sealed class ReactiveSelector<T>(string name, params BehaviorNode<T>[] children) : BehaviorNode<T>(name)
{
    public override BehaviorStatus Tick(T context)
    {
        foreach (var child in children)
        {
            var status = child.Tick(context);
            if (status != BehaviorStatus.Failure) return status;
        }
        return BehaviorStatus.Failure;
    }
}
internal sealed class ReactiveSequence<T>(string name, params BehaviorNode<T>[] children) : BehaviorNode<T>(name)
{
    public override BehaviorStatus Tick(T context)
    {
        foreach (var child in children)
        {
            var status = child.Tick(context);
            if (status != BehaviorStatus.Success) return status;
        }
        return BehaviorStatus.Success;
    }
}

/// <summary>
/// Generates a repeatable stream of pseudorandom numbers.
/// </summary>
/// <remarks>
/// A stream is an ordered sequence that advances with each call to <see cref="Next"/>.
/// <see cref="Derive"/> combines the simulation seed with a stream ID, such as a resident ID,
/// to produce the starting state for that stream.
/// </remarks>
internal sealed class SeededRandom(ulong seed)
{
    public static ulong Derive(int seed, int stream)
    {
        var z = unchecked((ulong)(long)seed + (ulong)(stream + 1) * 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
    public ulong State { get; set; } = seed;
    public double Next()
    {
        State += 0x9E3779B97F4A7C15UL;
        var z = State;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return ((z ^ (z >> 31)) >> 11) * (1.0 / 9007199254740992.0);
    }
    public double Between(double low, double high) => low + Next() * (high - low);
}

// A mind owns these values inline. Replacing both on each tick allocates no objects.
// Keep the public records at the API and save boundaries, including the original defaults.
internal readonly record struct NeedState(double Hunger, double Fatigue, double Social, double Stimulation,
    double Safety, double WorkObligation = .2, double Comfort = .2)
{
    public NeedState(Needs source) : this(source.Hunger, source.Fatigue, source.Social, source.Stimulation,
        source.Safety, source.WorkObligation, source.Comfort) { }

    public Needs ToRecord() => new(Hunger, Fatigue, Social, Stimulation, Safety, WorkObligation, Comfort);
}

/// <summary>
/// Stores a resident's current emotional state during simulation updates.
/// </summary>
/// <param name="Valence">How pleasant the resident feels, from -1 (negative) to 1 (positive).</param>
/// <param name="Arousal">How activated the resident feels, from 0 (calm) to 1 (highly activated).</param>
/// <param name="Stress">How much strain the resident feels, from 0 (low) to 1 (high).</param>
/// <remarks>
/// The simulation updates these values as needs change and in response to events such as
/// conversations and disputes. Each resident's mind stores this value directly. API calls
/// and save data use the public <see cref="Emotion"/> record.
/// </remarks>
internal readonly record struct EmotionState(double Valence, double Arousal, double Stress)
{
    public EmotionState(Emotion source) : this(source.Valence, source.Arousal, source.Stress) { }

    public Emotion ToRecord() => new(Valence, Arousal, Stress);
}

/// <summary>
/// Calculates scores and probabilities for residents' activity choices and social invitations.
/// </summary>
/// <remarks>
/// <see cref="Utility"/> scores an activity using the resident's needs, personality, and context,
/// including schedule, travel distance, and familiarity. <see cref="Softmax"/> turns candidate
/// scores into probabilities. A higher temperature spreads probability more evenly across options.
/// <see cref="SocialAcceptance"/> estimates how likely a resident is to accept an invitation
/// based on traits, social need, fatigue, stress, trust, and the town's sociability setting.
/// </remarks>
public static class DecisionPolicy
{
    public static double SocialAcceptance(Personality p, Needs needs, Emotion emotion, double trust, double sociability = 1) =>
        SocialAcceptanceCore(p, new NeedState(needs), new EmotionState(emotion), trust, sociability);

    internal static double SocialAcceptanceCore(Personality p, in NeedState needs, in EmotionState emotion,
        double trust, double sociability) =>
        Math.Clamp((.08 + .43 * p.Extraversion + .19 * p.Agreeableness + .24 * needs.Social +
            .13 * trust - .3 * emotion.Stress - .16 * needs.Fatigue) * sociability, .01, .98);

    public static double Utility(Personality p, Needs n, string activity, double distance, double preference,
        double schedule, bool rain, double familiarity, double sociality = 1) =>
        UtilityCore(p, new NeedState(n), activity, distance, preference, schedule, rain, familiarity, sociality);

    // Score all candidates against the same state without copying seven doubles per candidate.
    internal static double UtilityCore(Personality p, in NeedState n, string activity, double distance, double preference,
        double schedule, bool rain, double familiarity, double sociality)
    {
        var value = activity switch
        {
            "eat" => 3.5 * n.Hunger + .25 * p.Generosity,
            "rest" => 3.4 * n.Fatigue + .7 * n.Comfort + .2 * p.Patience,
            "socialize" => sociality * (2.8 * n.Social + 1.7 * p.Extraversion + .5 * p.Agreeableness),
            "read" => 2.1 * n.Stimulation + 1.35 * p.Openness + .7 * p.Curiosity,
            "explore" => 1.8 * n.Stimulation + 1.5 * p.Curiosity + .6 * p.RiskTolerance,
            "work" or "deliver" => 3.1 * n.WorkObligation + 1.2 * p.Conscientiousness + .7 * p.Punctuality,
            "assist" => 1.6 * p.Generosity + 1.1 * p.Agreeableness + .8 * p.RiskTolerance,
            "shelter" => 3 * n.Safety + 2 * n.Comfort + (rain ? 2 : -.7) + p.Neuroticism,
            _ => n.Stimulation + .5 * p.Openness
        };
        return value + preference * .65 + schedule * (1 + p.Punctuality) +
            familiarity * p.Habit * .5 - distance * (.013 + .012 * (1 - p.Patience));
    }

    public static IReadOnlyList<double> Softmax(IReadOnlyList<double> utilities, double temperature)
    {
        if (!double.IsFinite(temperature) || temperature <= 0) throw new ArgumentOutOfRangeException(nameof(temperature));
        // Callers may retain the result or reuse their input. Give them their
        // own array and use the same calculation as the world's scratch buffer.
        var result = utilities.ToArray();
        SoftmaxInPlace(result, temperature);
        return result;
    }

    // Accumulate in candidate order. Even a small change in rounding can
    // shift a probability threshold and redirect a seeded choice.
    internal static void SoftmaxInPlace(Span<double> utilities, double temperature)
    {
        if (utilities.IsEmpty) return;
        var max = double.NegativeInfinity;
        foreach (var value in utilities)
        {
            if (!double.IsFinite(value)) throw new ArgumentException("Utilities must be finite.", nameof(utilities));
            if (value > max) max = value;
        }
        var sum = 0d;
        for (var i = 0; i < utilities.Length; i++)
        {
            utilities[i] = Math.Exp((utilities[i] - max) / temperature);
            sum += utilities[i];
        }
        for (var i = 0; i < utilities.Length; i++) utilities[i] /= sum;
    }
}

[Flags]
internal enum Facts { None = 0, AtSupply = 1, Tools = 2, AtGoal = 4, Complete = 8 }
internal sealed record Operator(string Name, string Target, Facts Requires, Facts Adds, Facts Removes, double Cost);
internal sealed record SearchNode(Facts State, double Cost, List<Operator> Path);

internal static class GoapPlanner
{
    // Uniform-cost graph search, not an activity-to-script lookup. Repair prerequisites cause a supply detour.
    public static List<PlannedAction> Plan(SemanticAffordance goal, SemanticAffordance supply, bool tools, out int expanded)
    {
        var requiredTools = goal.Activity == "assist" ? Facts.Tools : Facts.None;
        Operator[] actions =
        [
            new("Navigate supply", supply.Id, Facts.None, Facts.AtSupply, Facts.AtGoal, 1.2),
            new("Acquire tools", supply.Id, Facts.AtSupply, Facts.Tools, Facts.None, .7),
            new("Navigate goal", goal.Id, requiredTools, Facts.AtGoal, Facts.AtSupply, 1),
            new("Perform " + goal.Activity, goal.Id, Facts.AtGoal | requiredTools, Facts.Complete, Facts.None, 1)
        ];
        var queue = new PriorityQueue<SearchNode, double>();
        var start = tools ? Facts.Tools : Facts.None;
        queue.Enqueue(new(start, 0, []), 0);
        var best = new Dictionary<Facts, double> { [start] = 0 };
        expanded = 0;
        while (queue.TryDequeue(out var node, out _))
        {
            if (node.Cost > best[node.State]) continue;
            expanded++;
            if (node.State.HasFlag(Facts.Complete))
                return node.Path.Select(a => new PlannedAction(a.Name, a.Target, a.Requires.ToString(), a.Adds.ToString())).ToList();
            foreach (var action in actions)
            {
                if ((node.State & action.Requires) != action.Requires) continue;
                var next = (node.State & ~action.Removes) | action.Adds;
                var cost = node.Cost + action.Cost;
                if (next == node.State || best.TryGetValue(next, out var previous) && previous <= cost) continue;
                best[next] = cost;
                queue.Enqueue(new(next, cost, [.. node.Path, action]), cost);
            }
        }
        return [];
    }
}

/// <summary>
/// Indexes outdoor pedestrians by position for nearby-resident searches and crowd counts.
/// </summary>
/// <remarks>
/// <see cref="Rebuild"/> groups active pedestrians into eight-unit cells on the X-Z plane.
/// <see cref="Nearby"/> searches the surrounding cells and returns observations within the requested radius.
/// <see cref="FillCrowds"/> counts pedestrians within four units, up to nine per resident.
/// Pedestrian counts include the resident themselves. Riders receive a count of nearby pedestrians.
/// </remarks>
internal sealed class SpatialHash
{
    private const double Cell = SpatialCells<AgentSample>.Size, CrowdRadius = 4;
    private const int MaxCrowd = 9;
    private readonly SpatialCells<AgentSample> cells = new();
    private static readonly (int X, int Z)[] forward = [(0, 1), (1, -1), (1, 0), (1, 1)];

    private static (int, int) Key(double x, double z) => ((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell));

    public void Rebuild(IEnumerable<AgentSample> observations)
    {
        cells.Clear();
        foreach (var observation in observations)
        {
            if (!observation.Active || observation.Inside || observation.VehicleId is not null) continue;
            var (x, z) = Key(observation.X, observation.Z);
            cells.Add(x, z, observation);
        }
    }

    public void FillCrowds(Span<int> counts, IReadOnlyList<AgentSample> observations)
    {
        counts.Clear();
        var occupied = cells.Occupied;
        foreach (var (_, _, people) in occupied)
            foreach (var person in people) counts[person.Id] = 1;

        // Each eligible pedestrian counts themselves. Test each pair once,
        // including across cell boundaries, and credit both residents.
        foreach (var (x, z, people) in occupied)
        {
            var group = CollectionsMarshal.AsSpan(people);
            if (group.Length > 1) Accumulate(group, group, counts, sameCell: true);
            foreach (var (dx, dz) in forward)
                if (cells.Get(x + dx, z + dz) is { Count: > 0 } other)
                    Accumulate(group, CollectionsMarshal.AsSpan(other), counts, sameCell: false);
        }

        // Riders see the walkers around them without adding to their crowd.
        foreach (var person in observations)
            if (person is { Active: true, Inside: false, VehicleId: not null })
                counts[person.Id] = CountCrowd(person.X, person.Z);
    }

    private static void Accumulate(ReadOnlySpan<AgentSample> first, ReadOnlySpan<AgentSample> second,
        Span<int> counts, bool sameCell)
    {
        for (var i = 0; i < first.Length; i++)
        {
            ref readonly var a = ref first[i];
            ref var aCount = ref counts[a.Id];
            for (var j = sameCell ? i + 1 : 0; j < second.Length; j++)
            {
                ref readonly var b = ref second[j];
                ref var bCount = ref counts[b.Id];
                if (aCount == MaxCrowd && bCount == MaxCrowd) continue;
                var dx = a.X - b.X;
                var dz = a.Z - b.Z;
                if (dx * dx + dz * dz > CrowdRadius * CrowdRadius) continue;
                if (aCount < MaxCrowd) aCount++;
                if (bCount < MaxCrowd) bCount++;
            }
        }
    }

    private int CountCrowd(double x, double z)
    {
        var (cx, cz) = Key(x, z);
        var (fromX, toX) = CrowdOffsets(x, cx);
        var (fromZ, toZ) = CrowdOffsets(z, cz);
        var count = 0;
        for (var dx = fromX; dx <= toX; dx++)
            for (var dz = fromZ; dz <= toZ; dz++)
                if (cells.Get(cx + dx, cz + dz) is { } list)
                    foreach (var observation in list)
                    {
                        var offsetX = observation.X - x;
                        var offsetZ = observation.Z - z;
                        if (offsetX * offsetX + offsetZ * offsetZ <= CrowdRadius * CrowdRadius && ++count == MaxCrowd)
                            return count;
                    }
        return count;
    }

    private static (int From, int To) CrowdOffsets(double coordinate, int cell)
    {
        var lower = cell * Cell;
        var upper = lower + Cell;
        // Preserve the full scan for coordinates whose cell index cannot represent them.
        if (cell is int.MinValue or int.MaxValue || coordinate < lower || coordinate >= upper) return (-1, 1);
        return (coordinate - lower > CrowdRadius ? 0 : -1, upper - coordinate > CrowdRadius ? 0 : 1);
    }

    public IEnumerable<AgentSample> Nearby(double x, double z, double radius)
    {
        var (cx, cz) = Key(x, z);
        var range = (int)Math.Ceiling(radius / Cell);
        for (var dx = -range; dx <= range; dx++) for (var dz = -range; dz <= range; dz++)
            if (cells.Get(cx + dx, cz + dz) is { } list)
                foreach (var observation in list)
                    if ((observation.X - x) * (observation.X - x) + (observation.Z - z) * (observation.Z - z) <= radius * radius)
                        yield return observation;
    }
}
