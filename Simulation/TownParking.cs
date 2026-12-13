namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private readonly List<Lane> lanes = [];
    private readonly List<ParkingBay> parkingBays = [];
    private readonly Dictionary<(int From, int To, int Epoch), int[]> lanePaths = [];

    private sealed record Lane(int Id, int From, int To, Point Direction, double Length);
    private sealed class ParkingBay(int id, int laneId, Point position, Point direction)
    {
        public int Id { get; } = id;
        public int LaneId { get; } = laneId;
        public Point Position { get; } = position;
        public Point Direction { get; } = direction;
        public double Yaw => Math.Atan2(Direction.X, Direction.Z);
        public int CarId = -1;
    }

    private void BuildParkingAndLanes()
    {
        foreach (var node in streets) foreach (var next in node.Edges)
        {
            var delta = streets[next].Position - node.Position;
            var lane = new Lane(lanes.Count, node.Id, next, delta.Normalized, delta.Length);
            lanes.Add(lane);
            var count = (int)Math.Floor((delta.Length - 19.5) / 6.75) + 1;
            for (var i = 0; i < count; i++)
            {
                var along = count == 1 ? delta.Length / 2 : 10.8 + i * (delta.Length - 21.6) / (count - 1);
                var position = node.Position + lane.Direction * along + new Point(-lane.Direction.Z, lane.Direction.X) * 6.6;
                if (position.Z < -46 || walks.Where(w => w.Entrance).Any(w => w.Position.Distance(position) < 4.2)) continue;
                if (PropCarPositions.Any(p => p.Distance(position) < 4.5)) continue;
                parkingBays.Add(new(parkingBays.Count, lane.Id, position, lane.Direction));
            }
        }
        if (parkingBays.Count < cars.Count) throw new InvalidOperationException("The authoritative curb map cannot hold the vehicle roster.");
    }

    private double LaneDistance(Lane lane, Point point)
    {
        var offset = point - streets[lane.From].Position;
        var t = Math.Clamp(offset.X * lane.Direction.X + offset.Z * lane.Direction.Z, 0, lane.Length);
        return point.Distance(streets[lane.From].Position + lane.Direction * t);
    }

    /// <summary>A* over directed lanes; connections encode legal junction turns and no reversing.</summary>
    private List<int> FindLanePath(int start, int goal)
    {
        var epoch = (int)(elapsed / 30);
        var key = (start, goal, epoch);
        if (lanePaths.TryGetValue(key, out var cache)) return cache.ToList();
        var frontier = new PriorityQueue<int, double>(); frontier.Enqueue(start, 0);
        var from = new Dictionary<int, int>(); var costs = new Dictionary<int, double> { [start] = 0 };
        while (frontier.TryDequeue(out var current, out _))
        {
            if (current == goal && current != start) break;
            var lane = lanes[current];
            foreach (var next in lanes.Where(l => l.From == lane.To && l.To != lane.From))
            {
                // Queue observations affect routing; the cache is refreshed every 30 seconds.
                var congestion = cars.Take(traffic).Count(c => !c.Pending && !c.Parking && c.Velocity < .2 && LaneDistance(next, c.Position) < 2);
                var turn = 1 - (lane.Direction.X * next.Direction.X + lane.Direction.Z * next.Direction.Z);
                var cost = costs[current] + next.Length + turn * 2 + congestion * 6;
                if (costs.TryGetValue(next.Id, out var known) && cost >= known) continue;
                costs[next.Id] = cost; from[next.Id] = current;
                frontier.Enqueue(next.Id, cost + streets[next.To].Position.Distance(streets[lanes[goal].To].Position));
            }
        }
        if (start == goal)
        {
            var alternate = lanes.First(l => l.From == lanes[start].To && l.To != lanes[start].From).Id;
            return new[] { start }.Concat(FindLanePath(alternate, goal)).ToList();
        }
        if (!costs.ContainsKey(goal)) throw new InvalidOperationException("The directed lane graph has no legal route.");
        var path = new List<int> { goal };
        while (path[^1] != start) path.Add(from[path[^1]]);
        path.Reverse();
        if (lanePaths.Count > 2048) lanePaths.Clear();
        lanePaths[key] = path.ToArray(); return path;
    }
}
