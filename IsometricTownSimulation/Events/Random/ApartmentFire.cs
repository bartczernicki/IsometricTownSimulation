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
}
