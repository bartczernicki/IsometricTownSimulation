using Americana.Simulation.Intelligence;

namespace Americana.Simulation;

public sealed partial class TownSimulation
{
    private void ConnectNeighborhoodEntrances()
    {
        foreach (var site in Layout.Sites.Where(site => site.Id != "memorial"))
        {
            var position = new Point(site.X, site.Z);
            var outward = new Point(site.FacingX, site.FacingX == 0 ? site.FacingZ : 0);
            var vertical = Math.Abs(outward.X) > .5;
            var corner = walks.Take(StreetCornerCount).MinBy(n => n.Position.Distance(position))!;
            var approach = vertical ? new Point(corner.Position.X,
                Math.Clamp(position.Z, RoadZ[0] - TownLayout.SidewalkOffset, RoadZ[^1] + TownLayout.SidewalkOffset)) :
                new Point(position.X, corner.Position.Z);
            var pavement = walks.Take(StreetCornerCount).Where(n => vertical
                ? Math.Abs(n.Position.X - approach.X) < .01 : Math.Abs(n.Position.Z - approach.Z) < .01).ToArray();
            double Coordinate(Node n) => vertical ? n.Position.Z : n.Position.X;
            var coordinate = vertical ? approach.Z : approach.X;
            var before = pavement.Where(n => Coordinate(n) <= coordinate).MaxBy(Coordinate);
            var after = pavement.Where(n => Coordinate(n) >= coordinate).MinBy(Coordinate);
            if (before is null || after is null || before != after && (!before.Edges.Contains(after.Id) || before.Id / 4 == after.Id / 4))
                throw new InvalidOperationException($"{site.Id} must connect to its own sidewalk block.");
            var sharedDoorstep = position.Distance(approach) < .01;
            var approachId = walks.Count; walks.Add(new(approachId, approach, sharedDoorstep) { Outward = outward });
            Connect(walks, before.Id, approachId); if (before != after) Connect(walks, after.Id, approachId);
            if (!sharedDoorstep)
            {
                walks.Add(new(walks.Count, position, true) { Outward = outward });
                Connect(walks, approachId, walks.Count - 1);
            }
        }
    }

    private ApartmentPose[] Apartments() => intelligence!.Residents.Where(r => r.HomePlaceId.StartsWith("home-", StringComparison.Ordinal))
        .Where(r => int.TryParse(r.HomePlaceId.AsSpan(5), out var home) && home >= 3)
        .Select(r =>
        {
            var n = neighbors[r.Id]; var intent = intelligence.GetCurrentIntent(r.Id);
            var occupied = n.Id < population && n.VisitStage == "inside" &&
                n.Position.Distance(new(r.Home.X, r.Home.Z)) < 3;
            var sleeping = occupied && intent.Gesture == "sleeping" && intent.ActionProgress is > .12 and < .94;
            return new ApartmentPose(r.HomePlaceId, r.HomeUnit, occupied, sleeping, occupied && !sleeping, r.Id);
        }).ToArray();

    public sealed record ApartmentPose(string PlaceId, int Unit, bool Occupied, bool Sleeping, bool Lit, int ResidentId);
}
