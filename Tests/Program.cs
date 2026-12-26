using IsometricTownSimulation;
using IsometricTownSimulation.Geometry;
using IsometricTownSimulation.Residents;
using IsometricTownSimulation.Snapshots;
using IsometricTownSimulation.Transportation.Vehicles;

if (Array.IndexOf(args, "--routines") is var routineIndex && routineIndex >= 0)
{
    var output = Array.IndexOf(args, "--memory-output");
    RoutineChecks.Run(routineIndex + 1 < args.Length && int.TryParse(args[routineIndex + 1], out var count)
        ? count : 1, output >= 0 ? args[output + 1] : null);
    return;
}
if (Array.IndexOf(args, "--decision-days") is var dayIndex && dayIndex >= 0)
{
    DecisionDayChecks.Run(dayIndex + 1 < args.Length ? int.Parse(args[dayIndex + 1]) : null);
    return;
}
if (args.Contains("--eligibility")) { IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckEligibility(); return; }
if (args.Contains("--decision-journey")) { DecisionJourneyChecks.Run(); return; }
if (args.Contains("--forecast")) { IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckForecast(); return; }
if (args.Contains("--commitments")) { IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckCommitments(); return; }
if (args.Contains("--cargo")) { IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckCargo(); return; }
if (args.Contains("--decision-lifecycle")) { IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckDecisionLifecycle(); return; }
if (args.Contains("--decision-capacity"))
{
    var output = Array.IndexOf(args, "--memory-output");
    DecisionCapacityChecks.Run(output >= 0 ? args[output + 1] : null);
    return;
}
if (args.Contains("--clock-seek")) { TownSimulation.CheckClockSeeks(); return; }
if (args.Contains("--station"))
{
    IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckStationAttendance();
    return;
}
if (args.Contains("--incident-day"))
{
    try { TownSimulation.CreateGame(1946).CheckIncidentDay(int.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : 1); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--manual-fires"))
{
    try { TownSimulation.CreateGame(1946).CheckManualCalls(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--emergencies"))
{
    try
    {
        TownSimulation.CheckIndependentFires();
        TownSimulation.CheckEngineOrder();
        TownSimulation.CreateGame(6012).CheckEvacuationSpots();
        for (int building = 3; building <= 8; building++)
        {
            TownSimulation.CreateGame(1946).CheckFire(building);
            TownSimulation.CreateGame(1946).CheckFire(building, empty: true);
        }
        TownSimulation.CreateGame(1946).CheckImpact();
        TownSimulation.CreateGame(1946).CheckClosingCrowd();
    }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--deliveries"))
{
    try
    {
        var sizes = new HashSet<int>();
        foreach (var seed in new[] { 1946, 1947 }) TownSimulation.CreateGame(seed).CheckDeliveries(sizes);
        if (!sizes.SetEquals([1, 2, 3, 4])) throw new Exception("Missing supply sizes");
    }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--visitors"))
{
    try { new TownSimulation(1946, true).CheckVisitors(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--gatherings"))
{
    try { TownSimulation.CreateGame(1946).CheckGatherings(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--pepper")) { TownSimulation.CreateGame(1946).CheckPepper(); return; }
if (Array.IndexOf(args, "--overnight") is var overnight && overnight >= 0)
{
    try { OvernightChecks.Run(overnight + 1 < args.Length ? int.Parse(args[overnight + 1]) : 1946,
        args.Contains("--incidents")); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--morning"))
{
    try { TownSimulation.CreateGame(1946).CheckMorningStart(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--workdays")) { AfterDarkChecks.Workdays(traffic: true); return; }
if (args.Contains("--night"))
{
    try { new TownSimulation(1946, true).CheckStrayRounds(); NightChecks.Run(); AfterDarkChecks.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--saturday"))
{
    try { SaturdayChecks.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--replay")) { ReplayChecks.Run(); return; }
if (args.Contains("--disputes"))
{
    try { DisputeChecks.Run(); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--police"))
{
    try { new TownSimulation(1946, true).CheckPolice(); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--tow"))
{
    try { new TownSimulation(2046, true).CheckRecovery(); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--traffic"))
{
    try { TrafficChecks.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--service")) { ServiceChecks.Run(); return; }
if (args.Contains("--intelligence")) { IntelligenceChecks.Run(); return; }
if (args.Contains("--setup")) { TownSetupChecks.Run(); Console.WriteLine("PASS · town setup"); return; }
if (args.Contains("--activities")) { ActivityChecks.Run(); return; }
if (args.Contains("--allocation")) { ReplayChecks.Allocation(); return; }
if (Array.IndexOf(args, "--engine") is var engine && engine >= 0)
{ EngineChecks.Run(args[engine + 1]); return; }
if (args.Contains("--workers")) { await WorkerChecks.Run(); return; }
if (Array.IndexOf(args, "--neighborhood") is var neighborhood && neighborhood >= 0)
{
    try { NeighborhoodChecks.Run(neighborhood + 1 < args.Length ? args[neighborhood + 1] : null); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--society") || args.Contains("--society-default") || args.Contains("--society-alternate"))
{
    try
    {
        if (!args.Contains("--society-alternate")) SocietyChecks.Run(seconds: 900);
        if (!args.Contains("--society-default")) SocietyChecks.Run(2046, 14.0, 900);
    }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Contains("--incidents"))
{
    var output = Array.IndexOf(args, "--memory-output");
    try { SocietyChecks.RunIncidents(output >= 0 && output + 1 < args.Length ? args[output + 1] : null); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var simulation = new TownSimulation();
var initial = simulation.Advance(0);
Check(initial.Cars.Count(c => c.Active) == 16, "Initial traffic density");
Check(initial.Neighbors.Count(n => n.Active) == 56, "Initial population density");
var statuses = new HashSet<string>();
var neighborStates = new HashSet<string>();
var previous = initial;
var maximumStep = 0.0;
for (var i = 0; i < 4200; i++)
{
    var current = simulation.Advance(.1);
    foreach (var car in current.Cars.Where(c => c.Active))
    {
        Check(double.IsFinite(car.X) && double.IsFinite(car.Z) && double.IsFinite(car.Yaw), "Finite vehicle pose");
        Check(Math.Abs(car.X) <= 50 && Math.Abs(car.Z) <= 47, "Vehicles stay on the street network");
        var old = previous.Cars[car.Id];
        var step = Math.Sqrt(Math.Pow(car.X - old.X, 2) + Math.Pow(car.Z - old.Z, 2));
        maximumStep = Math.Max(maximumStep, step);
        Check(step < .8, $"Continuous route at car {car.Id}, t={i / 10.0}, step {step}, old=({old.X},{old.Z}) new=({car.X},{car.Z}), yaw={old.Yaw}->{car.Yaw}, velocity={car.Velocity}, state={car.Status}");
        statuses.Add(car.Status);
    }
    foreach (var neighbor in current.Neighbors.Where(n => n.Active))
    {
        Check(double.IsFinite(neighbor.X) && double.IsFinite(neighbor.Z), "Finite pedestrian pose");
        neighborStates.Add(neighbor.State);
    }
    previous = current;
}
Check(statuses.Contains("Waiting at the intersection"), "Vehicles stop at intersections");
Check(statuses.Contains("Yielding to a neighbor"), "Vehicles yield to crossing pedestrians");
Check(statuses.Contains("Parked · a quick errand"), "Autonomous curbside parking");
Check(neighborStates.Contains("crossing"), "Pedestrians use crossings");
Check(neighborStates.Contains("Inside the shop"), "People enter shops");
Check(neighborStates.Contains("Entering the shop") && neighborStates.Contains("Leaving the shop"), "Shop visits include visible arrival and departure");
Check(neighborStates.Contains("Delivering a letter"), "Postal carriers stop and deposit real letters");
Check(neighborStates.Contains("sweeping") && neighborStates.Contains("repairing") && neighborStates.Contains("watering"), "Independent work routines");

simulation.Configure("paused", true);
var paused = simulation.Advance(.3);
Check(paused.Elapsed == previous.Elapsed, "Pause freezes simulation time");
Check(paused.Cars.SequenceEqual(previous.Cars), "Pause freezes vehicle poses");
simulation.Configure("time", 23.0);
var night = simulation.Advance(0);
Check(night.Neighbors.Count(n => n.Active) == 26, "Night reduces pedestrian activity");
// The last slice determines the snapshot even when the frame began at night.
var sunrise = new TownSimulation();
sunrise.Configure("dayCycle", true);
sunrise.Configure("time", 5.5 - .2 * TownSimulation.TownHoursPerSecond);
Check(sunrise.Advance(0).Neighbors.Count(n => n.Active) == 26, "Reduced population before 5:30");
Check(sunrise.Advance(.2).Neighbors.Count(n => n.Active) == 56, "Daytime population starts at 5:30");
sunrise.Configure("time", 21);
Check(sunrise.Advance(0).Neighbors.Count(n => n.Active) == 56, "Evening includes exactly 9 PM");
Check(sunrise.Advance(.1).Neighbors.Count(n => n.Active) == 26, "The first slice after 9 PM reduces the population");
simulation.Configure("people", 0);
simulation.Configure("traffic", 0);
var empty = simulation.Advance(0);
Check(empty.Neighbors.All(n => !n.Active) && empty.Cars.All(c => !c.Active), "Zero density removes moving agents");
simulation.Configure("weather", "rain");
Check(simulation.Advance(0).Weather == "rain", "Weather reaches renderer snapshot");
simulation.Configure("paused", false);
simulation.Configure("dayCycle", true);
simulation.Configure("speed", 4.0);
var cycle = simulation.Advance(.1);
Check(cycle.Elapsed > empty.Elapsed && cycle.Time > night.Time, "Day cycle and simulation speed advance");
Console.WriteLine($"PASS · 420 seconds of C# town simulation · maximum route step {maximumStep:F3} · {statuses.Count} traffic states · {neighborStates.Count} neighbor states");

var delayed = new TownSimulation();
delayed.Configure("speed", 4.0);
var delayedStates = new HashSet<string>();
for (var i = 0; i < 450; i++)
{
    var state = delayed.Advance(.35);
    foreach (var car in state.Cars.Where(c => c.Active))
    {
        Check(double.IsFinite(car.X) && double.IsFinite(car.Z), "Delayed-tick finite pose");
        delayedStates.Add(car.Status);
    }
}
Check(delayedStates.Contains("Waiting at the intersection") && delayedStates.Contains("Yielding to a neighbor"), "4× delayed ticks preserve stopping and yielding");
Console.WriteLine("PASS · 4× simulation under 350ms delayed ticks retains stop/yield decisions");

var coarse = new TownSimulation();
var fine = new TownSimulation();
coarse.Configure("speed", 4.0);
fine.Configure("speed", 4.0);
for (var tick = 0; tick < 150; tick++)
{
    var a = coarse.Advance(.35);
    Snapshot b = fine.Advance(.35 / 14);
    for (var substep = 1; substep < 14; substep++) b = fine.Advance(.35 / 14);
    foreach (var car in a.Cars)
    {
        var other = b.Cars[car.Id];
        Check(Math.Abs(car.X - other.X) < 1e-7 && Math.Abs(car.Z - other.Z) < 1e-7 && Math.Abs(car.Velocity - other.Velocity) < 1e-7, "Delayed ticks match fourteen bounded updates");
    }
    foreach (var neighbor in a.Neighbors)
    {
        var other = b.Neighbors[neighbor.Id];
        Check(Math.Abs(neighbor.X - other.X) < 1e-7 && Math.Abs(neighbor.Z - other.Z) < 1e-7, "Pedestrian updates are invariant to delayed ticks");
    }
}
Console.WriteLine("PASS · 150 delayed 4× ticks match fourteen fine updates each, including all vehicle and neighbor poses");

var crowded = new TownSimulation();
crowded.Configure("traffic", 24);
crowded.Configure("people", 72);
crowded.Configure("speed", 4.0);
var crowdedPrevious = crowded.Advance(0);
var junctions = (from x in new[] { -47.0, -20, 20, 47 } from z in new[] { -43.0, -20, 20, 43 } select new Point(x, z)).ToArray();
Check(crowdedPrevious.Cars.All(c => junctions.Min(p => p.Distance(new(c.X, c.Z))) > 9), "All 24 vehicles spawn safely mid-block");
var travel = new double[24];
var waiting = new double[24];
var longestWait = 0.0;
var pedestrianWaiting = new double[72];
var longestCrossingWait = 0.0;
var crowdedStates = new HashSet<string>();
var crossingStates = new HashSet<string>();
for (var tick = 0; tick < 600; tick++)
{
    var current = crowded.Advance(.35);
    foreach (var car in current.Cars)
    {
        var old = crowdedPrevious.Cars[car.Id];
        var distance = Math.Sqrt(Math.Pow(car.X - old.X, 2) + Math.Pow(car.Z - old.Z, 2));
        travel[car.Id] += distance;
        var parking = car.Status is "Parked · a quick errand" or "Pulling into a curbside space";
        waiting[car.Id] = distance < .05 && !parking ? waiting[car.Id] + current.Elapsed - crowdedPrevious.Elapsed : 0;
        longestWait = Math.Max(longestWait, waiting[car.Id]);
        crowdedStates.Add(car.Status);
        if (car.Velocity < .1 && car.Status is "Waiting at the intersection" or "Yielding to a neighbor")
        {
            foreach (var neighbor in current.Neighbors.Where(n => n.Walking && !n.Inside))
            {
                var dx = neighbor.X - car.X; var dz = neighbor.Z - car.Z;
                var along = Math.Abs(dx * Math.Sin(car.Yaw) + dz * Math.Cos(car.Yaw));
                var across = Math.Abs(dx * Math.Cos(car.Yaw) - dz * Math.Sin(car.Yaw));
                Check(along > 2.3 || across > 1.05, $"Crosser {neighbor.Id} stays clear of stopped vehicle {car.Id} at t={current.Elapsed:F1}");
            }
        }
    }
    foreach (var neighbor in current.Neighbors)
    {
        crossingStates.Add(neighbor.State);
        pedestrianWaiting[neighbor.Id] = neighbor.State == "Waiting to cross" ? pedestrianWaiting[neighbor.Id] + current.Elapsed - crowdedPrevious.Elapsed : 0;
        longestCrossingWait = Math.Max(longestCrossingWait, pedestrianWaiting[neighbor.Id]);
    }
    if ((tick + 1) % 100 == 0)
    {
        for (var car = 0; car < travel.Length; car++)
        {
            var pose = current.Cars[car];
            var nearby = string.Join("; ", current.Cars.Where(c => Math.Sqrt(Math.Pow(c.X - pose.X, 2) + Math.Pow(c.Z - pose.Z, 2)) < 12).Select(c => $"{c.Id}:({c.X:F2},{c.Z:F2}) yaw={c.Yaw:F2} speed={c.Velocity:F2} {c.Status}"));
            Check(travel[car] > 10, $"Maximum-density car {car} progresses during every 140-second window, t={current.Elapsed:F1}, travel={travel[car]:F2}, longest wait={longestWait:F1}; {nearby}");
            travel[car] = 0;
        }
    }
    crowdedPrevious = current;
}
Check(longestWait < 120, $"Maximum-density non-parking waits are bounded, longest={longestWait:F1}s");
Check(longestCrossingWait < 60, $"Pedestrians continue to get crossing turns, longest={longestCrossingWait:F1}s");
Check(crowdedStates.Contains("Waiting at the intersection") && crowdedStates.Contains("Yielding to a neighbor"), "Fair traffic still stops and yields");
Check(crowdedStates.Contains("Parked · a quick errand"), "Fair traffic retains autonomous parking");
Check(crossingStates.Contains("crossing") && crossingStates.Contains("Waiting to cross"), "Pedestrians retain safe waiting and crossing turns");
Console.WriteLine($"PASS · 840 seconds at 24 vehicles / 72 neighbors · every car progresses in each 140s window · longest non-parking wait {longestWait:F1}s / crossing wait {longestCrossingWait:F1}s · stopped-car footprints clear · crossings, yields and parking retained");

static bool Overlaps(CarPose car, ResidentPose person)
{
    var dx = person.X - car.X; var dz = person.Z - car.Z;
    return Math.Abs(dx * Math.Sin(car.Yaw) + dz * Math.Cos(car.Yaw)) < 2.3 &&
        Math.Abs(dx * Math.Cos(car.Yaw) - dz * Math.Sin(car.Yaw)) < 1.05;
}
static TownSimulation DenseTown()
{
    var town = new TownSimulation();
    town.Configure("traffic", 24); town.Configure("people", 72); town.Configure("speed", 4.0);
    return town;
}
var restoreTraffic = DenseTown();
CarPose? hiddenCar = null;
for (var tick = 0; tick < 1500 && hiddenCar is null; tick++)
{
    var state = restoreTraffic.Advance(.1);
    hiddenCar = state.Cars.FirstOrDefault(c => c.Id >= 16 && junctions.Any(p => p.Distance(new(c.X, c.Z)) < 9 && Math.Min(Math.Abs(Math.Abs(c.X - p.X) - 5.1), Math.Abs(Math.Abs(c.Z - p.Z) - 5.1)) < .5));
}
Check(hiddenCar is not null, "Find a car traversing a crosswalk before hiding it");
restoreTraffic.Configure("traffic", 16); restoreTraffic.Advance(0);
Snapshot? occupiedCarSpot = null;
for (var tick = 0; tick < 1500 && occupiedCarSpot is null; tick++)
{
    var state = restoreTraffic.Advance(.1);
    if (state.Neighbors.Any(n => n.Active && n.Walking && Overlaps(hiddenCar!, n))) occupiedCarSpot = state;
}
Check(occupiedCarSpot is not null, "A pedestrian occupies the hidden car's former body footprint");
restoreTraffic.Configure("traffic", 24);
var trafficRestored = restoreTraffic.Advance(0);
Check(trafficRestored.Cars.Where(c => c.Id >= 16 && c.Active).All(c => trafficRestored.Neighbors.Where(n => n.Active).All(n => !Overlaps(c, n))), "Restoring traffic cannot materialize a car on a pedestrian");
Check(!trafficRestored.Cars[hiddenCar!.Id].Active || junctions.Min(p => p.Distance(new(trafficRestored.Cars[hiddenCar.Id].X, trafficRestored.Cars[hiddenCar.Id].Z))) > 9, "Unsafe reappearing cars relocate to mid-block or wait offstage");

var restorePeople = DenseTown();
ResidentPose? hiddenPerson = null;
for (var tick = 0; tick < 1500 && hiddenPerson is null; tick++)
{
    var state = restorePeople.Advance(.1);
    hiddenPerson = state.Neighbors.FirstOrDefault(n => n.Id >= 56 && n.State == "crossing" && state.Cars.Any(c => {
        var dx = n.X - c.X; var dz = n.Z - c.Z;
        var ahead = dx * Math.Sin(c.Yaw) + dz * Math.Cos(c.Yaw);
        var across = Math.Abs(dx * Math.Cos(c.Yaw) - dz * Math.Sin(c.Yaw));
        return c.Active && ahead > 2.3 && ahead < 12 && across < .4;
    }));
}
Check(hiddenPerson is not null, "Find a crossing neighbor before hiding them");
restorePeople.Configure("people", 56); restorePeople.Advance(0);
Snapshot? occupiedPersonSpot = null;
for (var tick = 0; tick < 1500 && occupiedPersonSpot is null; tick++)
{
    var state = restorePeople.Advance(.1);
    if (state.Cars.Any(c => c.Active && Overlaps(c, hiddenPerson!))) occupiedPersonSpot = state;
}
Check(occupiedPersonSpot is not null, "A vehicle occupies the hidden neighbor's former position");
restorePeople.Configure("people", 72);
var peopleRestored = restorePeople.Advance(0);
var restoredPerson = peopleRestored.Neighbors[hiddenPerson!.Id];
Check(restoredPerson.Active && !restoredPerson.Walking && restoredPerson.State == "Waiting to cross", "An unsafe reappearing crosser waits on the sidewalk");
Check(peopleRestored.Cars.Where(c => c.Active).All(c => !Overlaps(c, restoredPerson)), "Restoring pedestrians cannot materialize one inside a vehicle");
Console.WriteLine($"PASS · density restoration avoids occupied footprints · car {hiddenCar.Id} safely re-enters / neighbor {hiddenPerson.Id} returns to the sidewalk");
IntelligenceChecks.Run();
IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckForecast();
IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckCommitments();
IsometricTownSimulation.Intelligence.IntelligenceWorld.CheckCargo();
DecisionJourneyChecks.Run();
SocietyChecks.Run();
