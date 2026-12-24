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

    internal Point AssemblyPoint(int index)
    {
        // Each court has 48 apartments. Continue around the corner beside
        // the fire escape once the single file along the front is full.
        if (index < 24)
        {
            var center = Building <= 4 ? 77.8 : Site.Z;
            return new(SidewalkX, center + (index - 11.5) * (Building >= 7 ? .45 : .54));
        }
        var side = Building is 5 or 6 ? 1 : -1;
        return new(SidewalkX - Site.FacingX * .5 * (index - 23), Site.Z + side * (Site.Width / 2 + .65));
    }

    internal Point AssemblyWaypoint(Point from, Point spot)
    {
        // Round the corner along the pavement in either direction. Residents
        // coming down the rear stairs can already be on the correct side.
        if (Math.Abs(from.Z - spot.Z) < .001) return spot;
        if ((from.X - SidewalkX) * Site.FacingX < -.001) return new(SidewalkX, from.Z);
        return new(SidewalkX, spot.Z);
    }
}
