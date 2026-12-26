namespace IsometricTownSimulation.Geometry;

/// <summary>
/// Represents an oriented vehicle footprint for clearance and collision checks.
/// </summary>
internal readonly record struct BodyHull(Point Center, Point Forward, Point Side, double Length, double Width)
{
    /// <summary>Half the footprint's span along a separating axis.</summary>
    internal double ProjectedRadius(Point axis) =>
        Length * Math.Abs(Forward.Dot(axis)) + Width * Math.Abs(Side.Dot(axis));

    /// <summary>Rules out distant pairs before testing individual vehicle footprints.</summary>
    internal static bool WithinReach(Point midpointA, Point midpointB, double totalTravel = 0)
    {
        // Even the delivery truck's rear corner is less than 3.2 m from its pivot.
        // Seven meters covers both bodies and their gap. Each pivot stays within
        // half its path length of the halfway point, even on a curved route.
        var reach = 7 + totalTravel * .5;
        return (midpointA - midpointB).LengthSquared <= reach * reach;
    }
}
