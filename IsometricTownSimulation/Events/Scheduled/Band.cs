using IsometricTownSimulation.Activities;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Residents;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Events.Scheduled;

/// <summary>
/// Brings the municipal quartet and its audience to the Saturday bandstand.
/// Musicians collect their instruments at home and travel in time to play
/// from 4 to 5 PM. Rain cancels the outdoor concert.
/// </summary>
internal sealed class Band(TownSimulation town)
{
    private static readonly string[] Instruments = ["trumpet", "drum", "clarinet", "trombone"];
    internal const double MaxConcertPace = 4;

    // Reserve a trip back home before the lunch crowd disperses. At the
    // initial held 3:30 PM start the musicians can already set out on foot.
    private double BandCall => town.DayCycle ? 10 : 15.5;
    private bool finishClockChange;

    /// <summary>
    /// Works backward from the concert start using the route from home, including crossings,
    /// the final approach, and a margin for leaving the building and yielding to cars.
    /// </summary>
    /// <param name="n">The musician whose home and brisk walking pace determine travel time.</param>
    /// <param name="mark">The musician's assigned position on the bandstand.</param>
    /// <returns>The departure time in fractional town hours before staggering the quartet.</returns>
    private double BandDeparture(Resident n, Point mark)
    {
        var route = town.FindWalkPath(town.Homes.HomeDoor(n.Id), town.WalkDetours.NearestWalkNode(mark));
        var distance = town.WalkPosition(route[^1]).Distance(mark);
        for (var i = 1; i < route.Length; i++)
            distance += town.WalkPosition(route[i]).Distance(town.WalkPosition(route[i - 1]));
        return 16 - (distance / n.BriskPace + 28) * TownHoursPerSecond;
    }

    /// <summary>
    /// Schedules the musicians and invites standing and seated listeners when the concert window opens.
    /// </summary>
    /// <param name="brain">The controller used to select performers and request bench seats.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain cancels the concert.</param>
    /// <param name="skipped">Whether a clock jump may have skipped part of the journey.</param>
    internal void Plan(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        PlanMusicians(brain, h, wet, skipped);
        if (town.Program.Enter("audience", !wet && h >= 16 - town.Schedule.TravelLead(45) && h < 17 && !town.Program.IsResolved("concert")))
        {
            for (var i = 0; i < 6; i++)
                town.Schedule.Book(town.Schedule.NearbyResident(DailySchedule.Bandstand), "audience", "gazebo",
                    // Stagger the listeners within the aisle between the stage and the concert bench.
                    DailySchedule.Bandstand + new Point(-2.55 + i * 1.01, 2.67 + (i % 2) * .2), DecisionType.AssignedActivity,
                    new("Concert audience", "Join the audience at the bandstand.", 16, 17,
                        Eligibility: "Nearby adult with a free standing place"), Math.PI + (i - 2.5) * .24, i);
            for (var i = 0; i < 2; i++)
            {
                var spectator = town.Schedule.NearbyResident(new(7, -6));
                if (spectator is not null && !brain.RequestActivity(spectator.Id, "bench-2", false, DecisionType.AssignedActivity,
                    new("Concert audience", "Take a seat near the bandstand for the concert.", 16, 17,
                        Eligibility: "Nearby adult with an available bench"))) break;
            }
        }
    }

    /// <summary>
    /// Fills missing instrument slots with available local musicians and schedules
    /// staggered departures from home, reconstructing missed trips after clock changes.
    /// </summary>
    /// <param name="brain">The controller that checks age and availability.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain prevents booking the band.</param>
    /// <param name="skipped">Whether a clock jump may have skipped part of the journey.</param>
    private void PlanMusicians(IntelligenceWorld brain, double h, bool wet, bool skipped)
    {
        if (wet || h < BandCall || h >= 17 || town.Program.IsResolved("concert"))
        {
            finishClockChange = false;
            return;
        }
        // Old appointments release after this pass. Musicians leaving a doorway or
        // finishing a crossing must wait, but they missed the same trip as the others.
        finishClockChange |= skipped;
        for (var slot = 0; slot < Instruments.Length; slot++)
        {
            if (town.Schedule.Duties.Values.Any(d => d.Kind == "band" && d.Slot == slot)) continue;
            // Keep the same four local musicians from home to performance.
            var musician = town.ActiveResidents
                .Where(n => town.Homes.HomeBuilding(n.Id) < 3 && n.Role == "walker"
                    && brain.Residents[n.Id].Appearance!.Category != "child"
                    && !town.Schedule.HasDuty(n.Id) && !town.Scheduled.IsDining(n.Id) && !n.Crossing && !n.VehicleId.HasValue
                    && n.VisitStage is "" or "inside" && brain.CanAttend(n.Id, scheduled: true, mandatory: true))
                .MinBy(n => town.WalkPosition(town.Homes.HomeDoor(n.Id)).Distance(DailySchedule.Bandstand));
            if (musician == null) return;
            var door = town.Homes.HomeDoor(musician.Id);
            var mark = DailySchedule.Bandstand + new Point((slot - 1.5) * .97, slot is 1 or 2 ? -.42 : .35);
            var member = town.Schedule.Book(musician, "band", "gazebo", town.WalkPosition(door), DecisionType.AssignedActivity,
                new("Band performance", $"Play the {Instruments[slot]} at the Saturday concert.", 16, 17,
                    Eligibility: "Available local adult living near the bandstand"), (slot - 1.5) * .19, slot)!;
            musician.ConcertPace = 0;
            member.LeaveHome = BandDeparture(musician, mark) - slot * 1.5 * TownHoursPerSecond;
            member.Meeting = mark;
            // Reconstruct a missed departure on a moving clock. At a held
            // 4 PM we can watch each person walk all the way from home.
            if (finishClockChange || town.Elapsed <= FixedStep)
            {
                if (town.DayCycle && h >= member.LeaveHome)
                {
                    member.Target = mark;
                    member.Meeting = null;
                    town.Schedule.SkipWalkTo(member);
                }
                else town.Homes.ArriveDuringClockJump(musician, door);
            }
        }
        finishClockChange = false;
    }

    /// <summary>
    /// Sends a musician home for an instrument, adjusts the pace of a late approach
    /// and starts the performance once the musician is in position.
    /// </summary>
    /// <param name="d">The musician's departure time, stage position and instrument assignment.</param>
    /// <param name="n">The performer whose pace may change.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain cancels the performance.</param>
    /// <returns><see langword="true"/> while the musician should keep the concert appointment.</returns>
    internal bool Direct(Appointment d, Resident n, double h, bool wet)
    {
        if (wet || h < BandCall || h >= 17) return false;
        d.Pose = "";
        d.Progress = 0;
        if (d.Meeting is { } mark)
        {
            var home = town.Homes.HomeDoor(n.Id);
            var inside = n.Node == home && n.VisitStage == "inside";
            if (!inside || h < d.LeaveHome)
            {
                var at = n.Node == home && n.Position.Distance(d.Target) < .32 && !n.Crossing;
                d.Inside = inside || at || n.Node == home && n.VisitStage == "entering";
                return town.Schedule.DirectToMark(d, n, inside ? "Getting ready for the concert at home." :
                    "Heading home to pick up an instrument.", at, town.Brain.Residents[n.Id].HomePlaceId);
            }
            d.Target = mark;
            d.Meeting = null;
            d.Inside = false;
        }
        var ready = town.Schedule.AtMark(d);
        // The player can start the clock while the quartet is still walking
        // from home at 3:30. Allow a brisk dash to make up lost time without
        // skipping the trip or bypassing the crossing controller.
        if (town.DayCycle && !ready && h is >= 15.5 and < 16)
        {
            var remaining = (16 - h) / TownHoursPerSecond;
            var distance = Math.Abs(n.Position.X - d.Target.X) + Math.Abs(n.Position.Z - d.Target.Z);
            n.ConcertPace = Math.Min(MaxConcertPace, distance / Math.Max(.5, remaining - 4));
        }
        if (ready && h >= 16)
        {
            if (d.Arrived < 0) d.Arrived = town.Elapsed;
            d.Pose = Instruments[d.Slot];
            d.Progress = town.Elapsed % 4 / 4;
        }
        return town.Schedule.DirectToMark(d, n, !ready ? "Walking to the Saturday Bandstand." :
            h < 16 ? "Waiting for the four o’clock concert." : "Playing in the Maplewood Municipal Band.", ready);
    }

    /// <summary>
    /// Directs a spectator to the bandstand and starts applause once the concert begins.
    /// </summary>
    /// <param name="d">The audience assignment and standing position.</param>
    /// <param name="n">The invited spectator.</param>
    /// <param name="h">The current town time in fractional hours on the 24-hour clock.</param>
    /// <param name="wet">Whether rain cancels the concert.</param>
    /// <param name="at">Whether the resident has reached the current target.</param>
    /// <returns><see langword="true"/> while the spectator should remain assigned to the concert.</returns>
    internal bool DirectAudience(Appointment d, Resident n, double h, bool wet, bool at)
    {
        if (wet || h < 16 - town.Schedule.TravelLead(45) || h >= 17) return false;
        if (at && h >= 16)
        {
            d.Pose = "applause";
            d.Progress = town.Elapsed % 4 / 4;
        }
        return town.Schedule.DirectToMark(d, n, "Enjoying the concert in the square.", at);
    }
}
