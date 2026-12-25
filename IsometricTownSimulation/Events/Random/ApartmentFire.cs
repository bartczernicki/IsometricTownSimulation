using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Events.Random;

/// <summary>
/// Holds the site, affected unit, evacuees and rescue milestones for one apartment fire,
/// from the alarm until both engines return to their bays.
/// </summary>
internal sealed class ApartmentFire(DistrictSite site, int building, int unit, double started)
{
    internal readonly DistrictSite Site = site;
    internal readonly int Building = building, Unit = unit;
    internal readonly double Started = started;
    internal readonly Dictionary<int, Evacuee> Evacuees = [];
    internal double WaterAt = -1, LadderAt = -1, ClearAt = -1;
    internal int Calls;
    internal Point Door => new(Site.X, Site.Z);

    // The outer corners of trucks and bicycles reach 27.50 m from the town
    // center during parking turns. The court frontage starts at 27.73 m.
    private double SidewalkX => Site.X + Site.FacingX * .45;

    /// <summary>
    /// Assigns two rows of 24 places. Short courts have bicycle rails across
    /// the frontage, so both rows use the open pavement around the corner.
    /// </summary>
    /// <param name="index">The resident's zero-based position in the evacuation order.</param>
    /// <returns>The resident's assigned waiting position on the pavement.</returns>
    internal Point AssemblyPoint(int index)
    {
        if (Building <= 4)
            return new(SidewalkX - Site.FacingX * .5 * (index % 24 + 1),
                Site.Z - Site.Width / 2 - .47 - .6 * (index / 24));
        if (index < 24)
            return new(SidewalkX, Site.Z + (index - 11.5) * (Building >= 7 ? .45 : .54));
        var side = Building is 5 or 6 ? 1 : -1;
        return new(SidewalkX - Site.FacingX * .5 * (index - 23), Site.Z + side * (Site.Width / 2 + .65));
    }

    /// <summary>
    /// Returns the next point along the pavement to avoid cutting through the building.
    /// Residents leaving the rear stairs can go straight to a spot on the same side.
    /// </summary>
    /// <param name="from">The evacuee's current position.</param>
    /// <param name="spot">The assigned assembly point.</param>
    /// <returns>The next sidewalk turn or the destination when it can be reached directly.</returns>
    internal Point AssemblyWaypoint(Point from, Point spot)
    {
        if (Math.Abs(from.Z - spot.Z) < .001) return spot;
        if (Math.Abs(from.X - SidewalkX) > .001) return new(SidewalkX, from.Z);
        return new(SidewalkX, spot.Z);
    }
}
