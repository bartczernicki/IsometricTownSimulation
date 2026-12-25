using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Layouts;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Parking;
using IsometricTownSimulation.Transportation.Vehicles;

namespace IsometricTownSimulation.Diagnostics;

/// <summary>
/// Builds developer overlays from the current town. The navigation overlay is cached for this town's fixed map.
/// </summary>
internal sealed class Lens(TownSimulation town)
{
    private DebugView? navigationView;

    /// <summary>
    /// Builds the lines and markers for the selected diagnostic view, reusing the fixed navigation overlay.
    /// </summary>
    /// <returns>A view of the requested simulation data, or <see langword="null"/> when no overlay is selected.</returns>
    internal DebugView? Build()
    {
        if (town.DebugMode == "none") return null;
        if (town.DebugMode == "navigation" && navigationView is not null) return navigationView;
        const string mint = "#56efc5", gold = "#ffcb5c", sky = "#7cd9ff", rose = "#ff7863";
        var lines = new List<DebugLine>();
        var markers = new List<DebugMarker>();
        var brain = town.Brain;
        switch (town.DebugMode)
        {
            case "navigation":
                foreach (var node in town.Walks)
                {
                    if (node.Entrance) markers.Add(new(node.Position.X, node.Position.Z, .6, "#fff2c4", "Entrance", "door"));
                    foreach (var next in node.Edges.Where(id => id > node.Id))
                    {
                        var crossing = town.IsCrosswalk(node.Id, next);
                        lines.Add(new(node.Position.X, node.Position.Z, town.Walks[next].Position.X, town.Walks[next].Position.Z,
                            mint, crossing ? "Pedestrian crossing" : "Footpath", crossing ? "crossing" : "walk"));
                    }
                }
                foreach (var lane in town.Parking.Lanes)
                {
                    var side = new Point(-lane.Direction.Z, lane.Direction.X) * ParkingManager.LaneOffset;
                    var start = town.Streets[lane.From].Position + side + lane.Direction * 4.4;
                    var end = town.Streets[lane.To].Position + side - lane.Direction * 4.4;
                    lines.Add(new(start.X, start.Z, end.X, end.Z, gold, $"Lane {lane.From} → {lane.To}", "lane"));
                }
                break;
            case "traffic":
                foreach (var c in town.Visitors.ActiveRoadUsers().Where(c => c.Trip))
                {
                    var end = Math.Min(c.Route.Length, c.Distance + 28);
                    var path = new List<double>();
                    foreach (var run in c.Route.SweptRuns(c.Distance, end))
                    {
                        path.Add(run.B.X); path.Add(run.B.Z);
                    }
                    if (path.Count < 2) continue;
                    var tint = c.Velocity < .1 ? rose : mint;
                    lines.Add(new(c.Position.X, c.Position.Z, path[^2], path[^1], tint, c.Status,
                        "route", c.Id >= Visitors.FirstVisitor ? $"visitor-{c.Id}" : $"car-{c.Id}", Path: path.Take(path.Count - 2).ToArray()));
                }
                foreach (var bay in town.Parking.Bays)
                {
                    if (bay.IsBicycle) continue;
                    var horizontal = Math.Abs(bay.Direction.X) > .5;
                    var car = bay.CarId >= 0 ? town.Cars[bay.CarId] : null;
                    var label = car is null ? (bay.IsService ? "Free pump" : "Free parking") :
                        car.CurrentBay == bay.Id ? car.Status : "Reserved · " + car.Status;
                    markers.Add(new(bay.Position.X, bay.Position.Z, 1.4, car is null ? sky : gold, label,
                        "bay", car is null ? "" : $"car-{car.Id}", horizontal ? 5.6 : 2.8, horizontal ? 2.8 : 5.6));
                }
                foreach (var site in town.Layout.SignalSites)
                {
                    var phase = TownLayout.SignalPhaseAt(site.Node, town.Elapsed);
                    foreach (var sign in new[] { -1, 1 })
                    {
                        markers.Add(new(site.X - sign * 5.6, site.Z + sign * ParkingManager.LaneOffset, .5,
                            phase == "east-west" ? mint : phase == "east-amber" ? gold : rose, "East–west signal", "stop", "", .46, 2.8));
                        markers.Add(new(site.X - sign * ParkingManager.LaneOffset, site.Z - sign * 5.6, .5,
                            phase == "north-south" ? mint : phase == "north-amber" ? gold : rose, "North–south signal", "stop", "", 2.8, .46));
                    }
                }
                break;
            case "intentions":
            case "perception":
                foreach (var n in town.Residents.Take(town.Population))
                {
                    var id = $"person-{n.Id}";
                    if (town.DebugMode == "perception")
                    {
                        var radius = brain.GetPerceptionRange(n.Id);
                        if (radius > 0) markers.Add(new(n.Position.X, n.Position.Z, radius, sky,
                            $"{n.Name} · range {radius:0.#}", "range", id));
                        continue;
                    }
                    var intent = brain.GetCurrentIntent(n.Id);
                    var path = new List<double>();
                    if (n.VehicleId is int carId)
                    {
                        var c = town.Cars[carId];
                        foreach (var run in c.Route.SweptRuns(c.Distance, c.Route.Length)) AddPoint(run.B);
                    }
                    else
                    {
                        foreach (var p in n.Detour) AddPoint(p);
                        foreach (var index in n.Path) AddPoint(town.Walks[index].Position);
                    }
                    lines.Add(new(n.Position.X, n.Position.Z, intent.DestinationX, intent.DestinationZ,
                        gold, $"{n.Name} · {intent.Activity}", "intent", id, Path: path.ToArray()));
                    void AddPoint(Point p) { path.Add(p.X); path.Add(p.Z); }
                }
                break;
            case "social":
            case "events":
                var network = brain.Debug(town.DebugMode == "social" ? "social" : "propagation");
                foreach (var link in network.Links.Where(l => l.FromId >= 0 && l.FromId < town.Population && l.ToId >= 0 && l.ToId < town.Population))
                {
                    var a = town.Residents[link.FromId]; var b = town.Residents[link.ToId];
                    lines.Add(new(a.Position.X, a.Position.Z, b.Position.X, b.Position.Z,
                        town.DebugMode == "events" ? "#d7a4ff" : link.Strength < 0 ? rose : "#f5a2dc",
                        $"{a.Name} → {b.Name} · {link.Kind}", "link", $"person-{a.Id}", $"person-{b.Id}"));
                }
                if (town.DebugMode == "events")
                {
                    foreach (var e in brain.Events.Where(e => !e.Resolved && e.Expires > town.Elapsed))
                        markers.Add(new(e.X, e.Z, 1 + Math.Min(8, e.KnownBy * .1), gold,
                            $"{e.Title} · {e.KnownBy} know", "event"));
                    foreach (var e in town.Program.Bulletin)
                        if (!e.Resolved) markers.Add(new(e.X, e.Z, 2.3, gold, e.Title, "event"));
                }
                break;
            case "occupancy":
                var hours = town.GetPlaceHours().ToDictionary(h => h.Id);
                foreach (var a in brain.Affordances)
                {
                    if (!hours.TryGetValue(a.Id, out var h))
                    {
                        if (!a.Id.StartsWith("home-", StringComparison.Ordinal)) continue;
                        var occupants = town.Residents.Take(town.Population).Count(n => n.VisitStage == "inside" &&
                            town.Walks[n.Node].Position.Distance(new(a.X, a.Z)) < .2);
                        h = new(a.Id, a.PlaceId, 0, 24, true, occupants);
                    }
                    var tint = !h.Open ? rose : h.Visitors > 0 ? gold : mint;
                    var label = a.Name + (h.Open ? $" · {h.Visitors} here" : " · Closed");
                    var key = a.Id switch
                    {
                        "gas" => "garage", "theater" => "theatre", "hall" => "playground", "cafe" => "patio",
                        "home-0" => "anderson", "home-1" => "bennett", "home-2" => "wilson", _ => a.Id
                    };
                    if (Array.Find(TownLayout.Obstacles, o => o.Id == key) is { } b)
                        markers.Add(new((b.MinX + b.MaxX) / 2, (b.MinZ + b.MaxZ) / 2, 1, tint, label, "building", h.PlaceId,
                            b.MaxX - b.MinX + 1.2, b.MaxZ - b.MinZ + 1.2));
                    markers.Add(new(a.X, a.Z, .9 + Math.Min(1, h.Visitors * .1), tint, label, "door", h.PlaceId));
                }
                var present = new Dictionary<string, Resident>();
                foreach (var n in town.Residents.Take(town.Population))
                    if (town.GetActivity(n.Id) is { } activity) present[activity.Id] = n;
                foreach (var (place, slots) in TownLayout.ActivitySlots)
                {
                    if (place == "hall") continue;
                    var shut = hours.GetValueOrDefault(place is "play" or "catch" or "hopscotch" ? "hall" : place) is { Open: false };
                    foreach (var slot in slots)
                    {
                        var n = present.GetValueOrDefault(slot.Id);
                        markers.Add(new(slot.X, slot.Z, .6, shut ? rose : n is null ? mint : gold,
                            shut ? "Closed" : n is null ? "Unoccupied" : $"{n.Name} · {n.State}",
                            "seat", n is null ? "" : $"person-{n.Id}"));
                    }
                }
                break;
        }
        if (town.DebugMode is "traffic" or "occupancy")
        {
            var available = town.DebugMode == "traffic" ? sky : mint;
            foreach (var rack in town.Bicycles.Racks)
            foreach (var space in rack.Spaces)
            {
                var bay = town.Parking.Bays[space.Id];
                var horizontal = Math.Abs(bay.Direction.X) > .5;
                var bike = bay.CarId >= 0 ? town.Cars[bay.CarId] : null;
                var reserved = bike?.TargetBay == bay.Id;
                var state = bike is null ? "Free" : reserved ? "Reserved" : "Occupied";
                var rider = bike is null ? "" : " · " + town.Residents[bike.OwnerId].Name;
                markers.Add(new(space.X, space.Z, .7, bike is null ? available : reserved ? "#d7a4ff" : gold,
                    $"{rack.Name} bicycle rack · {state}{rider}", "bike-space", bike is null ? "" : $"car-{bike.Id}",
                    horizontal ? 3.25 : 1.55, horizontal ? 1.55 : 3.25));
            }
        }
        var view = new DebugView(town.DebugMode, lines.ToArray(), markers.ToArray());
        if (town.DebugMode == "navigation") navigationView = view;
        return view;
    }
}
