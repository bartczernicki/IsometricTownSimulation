namespace IsometricTownSimulation.Layouts;

public sealed partial record TownLayout
{
    // The walls leave a strip for pedestrians between the corner lots and the curb.
    // Above-head marquees and wider vehicle setbacks do not block that strip.
    internal static readonly WalkingObstacle[] CornerWalls =
    [
        new("diner", -7, 30.75, 7.4, 3.25),
        new("police", 9, 32, 5.4, 4.25),
        new("theatre", -33, 32, 7.4, 5),
        new("station", -33, -33, 7.4, 4.25)
    ];
    public IReadOnlyList<WalkingObstacle> CornerBuildings => CornerWalls;

    internal static readonly WalkingObstacle[] Pumps =
        [new("pump-west", 29.8, 34.05, .5, 0), new("pump-east", 36.2, 34.05, .5, 0)];
    public IReadOnlyList<WalkingObstacle> FuelPumps => Pumps;

    /// <summary>Uses solid walls and furniture, leaving open lots, aisles and doorsteps walkable.</summary>
    internal static IEnumerable<WalkingObstacle> BuildingObstacles()
    {
        foreach (var wall in CornerWalls) yield return wall;
        foreach (var pump in Pumps) yield return pump;
        foreach (var table in PatioTables) yield return table;
        foreach (var seat in ActivitySlots["cafe"]) yield return new(seat.Id, seat.X, seat.Z, .4, .42);
        foreach (var car in ParkedScenery) yield return new("parked-car", car.X, car.Z, 1.21, 2.25);

        foreach (var lot in Obstacles)
        {
            var front = lot.MaxZ;
            var back = lot.MinZ;
            switch (lot.Id)
            {
                case "barber" or "pharmacy" or "bakery" or "hardware" or "books" or "post":
                    break;
                case "garage-back":
                    // Only the tow truck and the motor under repair use the through bays.
                    front = Obstacles.Single(w => w.Id == "garage").MaxZ;
                    break;
                // These vehicle exclusions extend to the door leaf on the sidewalk.
                case "school" or "market" or "firehouse" or "press" or "tavern":
                    front -= .35;
                    break;
                case "library" or "cooperative" or "studio":
                    back += .35;
                    break;
                default:
                    continue;
            }
            yield return new(lot.Id, (lot.MinX + lot.MaxX) / 2, (back + front) / 2,
                (lot.MaxX - lot.MinX) / 2, (front - back) / 2);
        }
        foreach (var site in CompactSites.Where(s => s.FacingX != 0))
            yield return new(site.Id, site.X - site.FacingX * (site.Depth / 2 + .35), site.Z,
                site.Depth / 2, site.Width / 2);
    }
}
