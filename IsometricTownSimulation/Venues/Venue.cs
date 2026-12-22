using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Venues;

/// <summary>Defines the visiting hours, stations, and walking routes inside a scheduled venue.</summary>
internal sealed class Venue(string id, TownLayout.Station[] stations, int open, int close,
    Func<double, bool, int> attendance)
{
    private readonly DistrictSite entry = TownLayout.CompactSites.Single(s => s.Id == id);
    public readonly string Id = id;
    public readonly TownLayout.Station[] Stations = stations;
    public readonly int Open = open, Close = close;
    public Point Center => new(entry.X, entry.Z + (Id == "studio" ? 1.1 : -2.6));
    public Point Doorstep => new(entry.X, entry.Z);
    public int Door;
    public bool IsOpen(double hour) => Open < Close ? hour >= Open && hour < Close : hour >= Open || hour < Close;
    public int StaffAndGuests(double hour, bool dayCycle = false) => attendance(hour, dayCycle);

    // The last leg is reversed at closing. These aisles go behind the
    // stools and around the ends of the counter, tables and printing press.
    public Point[] Route(int slot)
    {
        var station = Stations[slot];
        var center = Center;
        var start = center + new Point(0, 1.45);
        var end = center + new Point(station.X, station.Z);
        if (Id == "studio") return [center, new(end.X, center.Z), end];
        return station.Task switch
        {
            "bartender" => [start, center + new Point(0, -1.54), end],
            "piano" => [start, center + new Point(0, -.26), center + new Point(4.4, -.26), end],
            "supper" when station.Z < 0 => [start, center + new Point(0, -.28), center + new Point(station.X, -.28), end],
            "supper" => [start, center + new Point(0, 1.98), center + new Point(station.X, 1.98), end],
            "swingdance" => [start, center + new Point(station.X, 1.84), end],
            "printing" or "bundling" => [start, center + new Point(0, 1.95), center + new Point(station.X, 1.95), end],
            "typing" when station.X < 3 => [start, center + new Point(0, station.Z), end],
            "typing" => [start, center + new Point(0, 2), center + new Point(5, 2),
                center + new Point(5, station.Z), end],
            _ => [start, new Point(end.X, start.Z), end]
        };
    }
}
