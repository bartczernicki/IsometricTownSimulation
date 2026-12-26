using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Rendering;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Transportation.Roads;
using IsometricTownSimulation.Venues;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Activities;

/// <summary>
/// Guides late-night patrons home, including rest stops, sickness, and fading pavement marks.
/// </summary>
internal sealed class NightWalks(TownSimulation town)
{
    private readonly List<(int Id, Point Spot, double Impact)> curbMarks = [];
    private const double MarkLifetime = 4 / TownHoursPerSecond, MarkFade = .5 / TownHoursPerSecond;
    // Both rows are on the same block as the club. The longer body marks
    // leave a continuous lane along the shops and gaps at both entrances.
    private static readonly double[] CurbOffsets = [-2.08, 1.86];
    private static readonly double[] RestOffsets = [-4.33, 3.98, 7.77, 11.38, 17, 20.87];
    private const double RestHalfLength = 2, RestHalfWidth = .68;
    private int nextMark;

    internal int MarkCount => curbMarks.Count;

    internal void Reset()
    {
        nightDepartures = nextMark = 0;
        curbMarks.Clear();
    }

    /// <summary>Computes the remaining opacity of each pavement mark using elapsed simulation time.</summary>
    /// <returns>Current mark IDs, positions, and opacity values between zero and one.</returns>
    internal GroundMark[] GroundMarks()
    {
        if (curbMarks.Count == 0) return [];
        var marks = new GroundMark[curbMarks.Count];
        for (var i = 0; i < marks.Length; i++)
        {
            var (id, spot, impact) = curbMarks[i];
            var remaining = MarkLifetime - (town.Elapsed - impact);
            marks[i] = new(id, spot.X, spot.Z, Math.Clamp(remaining / MarkFade, 0, 1));
        }
        return marks;
    }

    private int nightDepartures;

    internal void ServeCounter(double hour)
    {
        if (town.Paused) return;
        while (curbMarks.Count > 0 && town.Elapsed - curbMarks[0].Impact >= MarkLifetime) curbMarks.RemoveAt(0);
        town.VenueVisits.Nightlife.ServeCounter(hour);
    }

    private const double Stumble = 1.35, Fall = 1.1, SitUp = 2.8, Balance = 1.05;

    /// <summary>
    /// Replaces a completed bar visit with a walk home for an unsteady guest at the door.
    /// The walking duty keeps other appointments from claiming the guest en route.
    /// </summary>
    /// <param name="brain">Decision model tracking the guest’s current assignment.</param>
    /// <param name="old">Visit that just finished its return through the aisle.</param>
    /// <returns>True when a walking appointment has taken over the guest’s movement.</returns>
    internal bool StartWalkHome(IntelligenceWorld brain, Appointment old)
    {
        if (old.Visit is not { Building.Id: VenueVisits.Club, Leaving: true, Leg: < 0 } visit ||
            !(visit.ClosingUnsteady ?? visit.Drinks == 3) || old.Actor >= town.Population || !brain.Assigned(old.Actor)) return false;
        var guest = town.Residents[old.Actor];
        brain.EndDutyDecision(guest.Id, old, DecisionOutcome.Completed, "Finished the visit to Ott’s Bar.");
        var ordinarySickness = visit.ClosingUnsteady == null && nightDepartures++ % 5 == 0 &&
            !town.Schedule.Duties.Values.Any(d => d.WalkHome is { NextStop: NightStop.Sick });
        var walk = town.Schedule.Book(guest, "nightwalk", $"bed-{guest.Id}", town.Walks[town.Homes.Households[guest.Id].Door].Position,
            DecisionType.ReactiveDecision, new("Leaving the bar", "Walk home after finishing drinks at Ott’s Bar."))!;
        walk.WalkHome = new(visit, ordinarySickness,
            visit.SleepDuration > 0 ? town.VenueVisits.LastCall.ChooseRestSlot(RestOffsets.Length) : 0);
        return DirectWalkHome(walk, guest, walk.WalkHome);
    }

    /// <summary>
    /// Searches the frontage for a clear, unclaimed spot with enough room for the next rest stop.
    /// </summary>
    /// <param name="guest">Guest to exclude from the pedestrian clearance check.</param>
    /// <param name="walk">Walk specifying the kind of stop and the first resting place to try.</param>
    /// <returns>A clear curb position, or <see langword="null"/> if the guest must wait.</returns>
    private Point? FindCurb(Resident guest, NightWalk walk)
    {
        var door = town.VenueVisits.Places[0].Doorstep;
        var lyingDown = walk.NextStop == NightStop.Sleep;
        var offsets = lyingDown ? RestOffsets : CurbOffsets;
        var first = lyingDown ? walk.FirstRest : nextMark;
        for (var i = 0; i < offsets.Length; i++)
        {
            var dx = offsets[(first + i) % offsets.Length];
            var curb = door + new Point(dx, lyingDown ? .76 : .44);
            var span = new Point(lyingDown ? 1.32 : 0, 0);
            if (!town.SceneGeometry.ClearScenePath(curb - span, curb + span) || !town.SceneGeometry.ClearScenePath(new(curb.X, door.Z), curb) ||
                town.Society.NearbyResidents(curb, 3).Any(n => n != guest && n.VisitStage == "" && n.VehicleId == null &&
                    (lyingDown ? WalkDetours.SegmentRectangle(n.Position - curb, n.Position - curb, RestHalfLength, RestHalfWidth) :
                        n.Position.Distance(curb) < .85))) continue;
            if (town.Schedule.Duties.Values.Any(d => d.WalkHome?.Curb == curb)) continue;
            return curb;
        }
        return null;
    }

    /// <summary>
    /// Updates the guest’s intended destination and pose through the walk, rest stops, and arrival home.
    /// </summary>
    /// <param name="d">Walking appointment that retains the last assigned intent.</param>
    /// <param name="n">Guest whose location and current intent determine whether the walk continues.</param>
    /// <param name="walk">Progress, timing, and planned stops for this departure.</param>
    /// <returns>True while the assignment is active, false after arrival indoors or a change of intent.</returns>
    internal bool DirectWalkHome(Appointment d, Resident n, NightWalk walk)
    {
        var door = town.Homes.Households[n.Id].Door;
        walk.PastNoon |= town.ClockHour >= 12;
        if (d.LastIntent != null && !ReferenceEquals(d.LastIntent, town.Brain.GetCurrentIntent(n.Id))) return false;
        if (n.Node == door && n.VisitStage == "inside") return false;
        if (n.VisitStage == "" && walk.Outside < 0) walk.Outside = town.Elapsed;
        var age = walk.Outside < 0 ? 0 : town.Elapsed - walk.Outside;
        d.Progress = 0;
        d.Pose = walk.Outside < 0 ? "" : "stagger";
        if (walk.Outside >= 0 && walk.NextStop != NightStop.None)
        {
            walk.Curb ??= FindCurb(n, walk);
            if (walk.Curb is { } curb && walk.Stopped < 0 && n.Position.Distance(curb) < .02)
                walk.Stopped = town.Elapsed;
            if (walk.Stopped >= 0)
            {
                var ageAtStop = town.Elapsed - walk.Stopped;
                if (walk.NextStop == NightStop.Sick) Sickness(d, n, walk, ageAtStop);
                else SidewalkSleep(d, n, walk, ageAtStop);
            }
        }
        // Ordinary three-round walks can still pause briefly to catch a stumble.
        if (!walk.FromClosing && walk.NextStop == NightStop.None && d.Pose == "stagger" && !n.Crossing &&
            n.CourtesyPoint is null && n.WaitingCrossing < 0 && age % 7.4 is > 4.5 and < 5.45)
        {
            d.Pose = "steady";
            d.Progress = (age % 7.4 - 4.5) / .95;
        }
        var narrative = d.Pose switch
        {
            "sick" => "Stepped aside and was sick at the curb outside Ott’s Bar.",
            "recover" => "Catching a breath before walking on.",
            "steady" => "Stopping for a moment to regain balance.",
            "collapse" => "Losing balance after last call at Ott’s Bar.",
            "passedout" => "Passed out on the sidewalk outside Ott’s Bar.",
            "sittingup" => "Sitting up and trying to get back on my feet.",
            "stagger" when walk.NextStop != NightStop.None && walk.Curb == null => "Waiting for a clear spot at the curb.",
            "stagger" => "Unsteady on the walk home from Ott’s Bar.",
            _ => "Heading home on foot from Ott’s Bar."
        };
        var atDoor = n.Node == door && (n.VisitStage == "entering" || n.Position.Distance(d.Target) < .35);
        if (d.LastIntent is not { } previous || previous.Narrative != narrative || previous.Inside != atDoor)
        {
            d.LastIntent = new(d.Kind, narrative, d.Target.X, d.Target.Z, !atDoor, atDoor,
                false, null, null, d.Site, d.Pose, town.Elapsed + 3600, []);
            d.Assign(town.Brain, d.LastIntent);
        }
        return true;
    }

    /// <summary>
    /// Advances a curbside stop through sickness and recovery, adding a single mark at the first impact.
    /// </summary>
    /// <param name="d">Appointment receiving the pose and animation progress.</param>
    /// <param name="n">Guest whose position determines where the mark appears.</param>
    /// <param name="walk">Stop state recording the mark and any subsequent rest.</param>
    /// <param name="age">Simulation seconds since the guest stopped at the curb.</param>
    private void Sickness(Appointment d, Resident n, NightWalk walk, double age)
    {
        d.Pose = age < 4 ? "sick" : "recover";
        d.Progress = age < 4 ? age / 4 : (age - 4) / 3;
        // Match the first droplet's impact in the four-second animation.
        const double firstImpact = .39 * 4;
        if (age >= firstImpact && !walk.Marked)
        {
            walk.Marked = true;
            curbMarks.Add((++nextMark, n.Position + new Point(0, .85), walk.Stopped + firstImpact));
        }
        if (age < 7) return;
        walk.NextStop = walk.Severe ? NightStop.Sleep : NightStop.None;
        walk.Curb = null;
        walk.Stopped = -1;
        d.Pose = "stagger";
        d.Progress = 0;
    }

    /// <summary>
    /// Advances the stumble, fall, sleep, and recovery stages, recording the experience on waking.
    /// </summary>
    /// <param name="d">Appointment receiving the pose and animation progress.</param>
    /// <param name="n">Guest whose memory and comfort change on waking.</param>
    /// <param name="walk">Walk containing the sleep duration and reserved resting place.</param>
    /// <param name="age">Simulation seconds since the guest reached the resting place.</param>
    private void SidewalkSleep(Appointment d, Resident n, NightWalk walk, double age)
    {
        var asleep = age - Stumble - Fall;
        var awake = asleep - walk.SleepDuration;
        if (age < Stumble) { d.Pose = "steady"; d.Progress = age / Stumble; }
        else if (asleep < 0) { d.Pose = "collapse"; d.Progress = (age - Stumble) / Fall; }
        else if (awake < 0) { d.Pose = "passedout"; d.Progress = asleep / walk.SleepDuration; }
        else if (awake < SitUp) { d.Pose = "sittingup"; d.Progress = awake / SitUp; }
        else if (awake < SitUp + Balance) { d.Pose = "steady"; d.Progress = (awake - SitUp) / Balance; }
        else
        {
            walk.NextStop = NightStop.None;
            walk.Curb = null;
            walk.Stopped = -1;
            town.Brain.RecallSaturday(n.Id, "Woke up on the sidewalk outside Ott’s Bar.", new NeedDelta(Comfort: .16));
        }
    }

    /// <summary>
    /// Handles pauses and curb detours while varying stride speed along the collision-tested route.
    /// </summary>
    /// <param name="n">Resident following a late-night walking assignment.</param>
    /// <param name="dt">
    /// Available simulation seconds. An unsteady stride can rescale this value even when ordinary walking resumes.
    /// </param>
    /// <returns>True if the stop or detour handled this step. False lets normal movement continue.</returns>
    internal bool StepNightWalk(Resident n, ref double dt)
    {
        if (!town.Schedule.Duties.TryGetValue(n.Id, out var d) || d.WalkHome is not { } walk) return false;
        if (d.Pose is "sick" or "recover" or "steady" or "collapse" or "passedout" or "sittingup")
        {
            if (walk.Curb is { } spot)
                n.Yaw = walk.NextStop == NightStop.Sleep ? Math.CopySign(Math.PI / 2, spot.X - town.VenueVisits.Places[0].Doorstep.X) : 0;
            n.State = d.LastIntent!.Narrative;
            return true;
        }
        if (d.Pose == "stagger") dt *= .79 + .24 * Math.Sin(n.Phase * 3.3) + .13 * Math.Cos(n.Phase * 5.1);
        if (walk.NextStop == NightStop.None) return false;
        if (walk.Curb is { } curb)
        {
            var lane = town.VenueVisits.Places[0].Doorstep.Z;
            var via = Math.Abs(n.Position.X - curb.X) < .01 ? curb :
                new Point(Math.Abs(n.Position.Z - lane) > .01 ? n.Position.X : curb.X, lane);
            StepAlongFrontage(n, via, dt, walk.NextStop == NightStop.Sick ? "Stepping aside at the curb" : "Walking farther along the sidewalk");
        }
        else
        {
            var door = town.VenueVisits.Places[0].Doorstep;
            var wait = walk.NextStop == NightStop.Sick ? door + new Point(n.Id % 2 == 0 ? 1 + .2 * (n.Id % 3) : -1 - .2 * (n.Id % 3), 0)
                : new Point(n.Position.X, door.Z);
            StepAlongFrontage(n, wait, dt, d.LastIntent!.Narrative);
        }
        return true;
    }

    /// <summary>
    /// Attempts a short step along the storefront, stopping for scenery and reserved sleeping areas.
    /// </summary>
    /// <param name="n">Pedestrian whose pose and walking state may change.</param>
    /// <param name="target">Next waypoint along the storefront or curb.</param>
    /// <param name="dt">Walking time in simulation seconds after any stride adjustment.</param>
    /// <param name="state">Activity text shown even if the pedestrian has to wait.</param>
    private void StepAlongFrontage(Resident n, Point target, double dt, string state)
    {
        var delta = target - n.Position;
        var next = n.Position + delta.Normalized * Math.Min(delta.Length, dt * n.WalkingPace);
        n.State = state;
        if (delta.Length < .001 || !town.SceneGeometry.ClearScenePath(n.Position, next) || SleeperBlocks(n, next)) return;
        n.Position = next;
        n.Yaw = Math.Atan2(delta.X, delta.Z);
        n.Walking = true;
    }

    /// <summary>Checks the next walking segment against the resting places reserved outside the bar.</summary>
    /// <param name="n">Pedestrian at the start of the segment.</param>
    /// <param name="target">Proposed endpoint in world coordinates.</param>
    /// <returns>True when another resident’s reserved sleeping area intersects the segment.</returns>
    internal bool SleeperBlocks(Resident n, Point target)
    {
        var door = town.VenueVisits.Places[0].Doorstep;
        if (n.Position.X < door.X - 7 || n.Position.X > door.X + 24 || Math.Abs(n.Position.Z - door.Z) > 3) return false;
        foreach (var duty in town.Schedule.Duties.Values)
            if (duty.Actor != n.Id && duty.Actor < town.Population &&
                duty.WalkHome is { NextStop: NightStop.Sleep, Curb: { } spot } &&
                WalkDetours.SegmentRectangle(n.Position - spot, target - spot, RestHalfLength, RestHalfWidth)) return true;
        return false;
    }

    /// <summary>
    /// Diverts a pedestrian along the storefront when a sleeping neighbor blocks the direct route.
    /// </summary>
    /// <param name="n">Pedestrian whose position and heading may change.</param>
    /// <param name="target">Next point on the intended route.</param>
    /// <param name="dt">Available walking time in simulation seconds.</param>
    /// <returns>True if a detour was needed, even if the pedestrian had to wait.</returns>
    internal bool SkirtSleeper(Resident n, Point target, double dt)
    {
        if (!SleeperBlocks(n, target)) return false;
        var lane = town.VenueVisits.Places[0].Doorstep.Z;
        var via = new Point(Math.Abs(n.Position.Z - lane) >= .02 ? n.Position.X : target.X, lane);
        StepAlongFrontage(n, via, dt, "Stepping around a sleeping neighbor");
        return true;
    }
}
