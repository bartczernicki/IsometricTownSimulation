using IsometricTownSimulation.Intelligence;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Events.Scheduled;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using PhysicalTrainSchedule = IsometricTownSimulation.Transportation.Rail.TrainSchedule;

public static class IntelligenceChecks
{
    private static int assertions;
    internal static void Check(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException("Intelligence check failed: " + message);
    }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { assertions++; return; }
        throw new InvalidOperationException("Intelligence check failed: " + message);
    }
    private static AgentObservation At(int id, double x, double z, bool inside = false, int? vehicle = null) =>
        new(id, x, z, true, false, inside, vehicle, "native test observation");
    private static WorldMemory Snapshot(IntelligenceWorld w) =>
        JsonSerializer.Deserialize<WorldMemory>(w.ExportMemory(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    private static string Durable(IntelligenceWorld w) => JsonSerializer.Serialize(Snapshot(w).Residents.Select(r =>
        new { r.Id, r.RandomState, r.Needs, r.Emotion, r.Memories, r.Relationships, r.Information, r.Preferences }));
    private static string PlanStage(IntelligenceWorld w, int id) => w.Inspect(id).Sections
        .First(s => s.Title == "Priorities and plan").Rows.First(r => r.Label == "Plan stage").Value;
    private static IntelligenceWorld New(int seed = 1946, int capacity = 12, int vehicles = 0)
    {
        var w = new IntelligenceWorld(seed, capacity, vehicles);
        w.Configure("eventFrequency", 0);
        w.Configure("sociability", 0);
        return w;
    }
    public static void Run()
    {
        assertions = 0;
        TownSetupChecks.Run();
        MotivationChecks.Run();
        ActivityEvaluationChecks.Run();
        MemoryChecks.Run();
        SocialChecks.Run();
        ReplayAndTraits();
        ObservationActivity();
        SparseObservations();
        RandomnessSettings();
        ChoiceCaching();
        ActivityDecisions();
        IntelligenceWorld.CheckDecisionTraces();
        IntelligenceWorld.CheckEligibility();
        EventCaching();
        GeneratedIntentReuse();
        InactiveResidentsAndViews();
        InactiveConversation();
        PlaceCorrespondence();
        AuthoredCompletionEffects();
        IndoorArrivalObservation();
        PersonalWorkRoutines();
        NeedsAndWeather();
        PlansAndReservations();
        SelfRepairPersistence();
        Transport();
        PostalPerformance();
        SocialAndInformation();
        InformationRetention();
        StoryAndRetirement();
        TownBulletin();
        CommitmentsAndPersistence();
        OrganicEvents();
        SharedTrainTransitions();
        StationDiscovery();
        FountainTransitions();
        RoadsideRepairStand();
        ScaleAndLod();
        Console.WriteLine($"PASS · cognitive society · {assertions} assertions · deterministic replay, seven needs, GOAP, transport, mutual social memory, persistence, 300/80 scale");
    }

    private static void ObservationActivity()
    {
        var world = New(capacity: 3);
        var observations = new[] { At(0, 0, 0), At(1, 1, 0), At(2, 2, 0) with { Active = false } };
        world.Step(.1, .1, 14, "clear", 1, observations, []);
        Check(world.GetPerceptionRange(0) == 8 && world.GetPerceptionRange(1) == 0 && observations[1].Active,
            "Population limits deactivate out-of-range observations without changing the caller's input");
        world.Step(.1, .2, 14, "clear", 3, observations, []);
        Check(world.GetPerceptionRange(1) == 8 && world.GetPerceptionRange(2) == 0,
            "Increasing population reactivates eligible observations without activating inactive actors");
    }

    private static void SparseObservations()
    {
        var w = New(capacity: 4, vehicles: 2);
        var car = new VehicleObservation(1, 3, 2, 3, 0, true, true, false, "initial");
        w.Step(0, 0, 12, "clear", 4,
            [At(1, double.NaN, 3), At(-1, 1, 1), At(3, 3, 3), At(1, 1, 2), At(4, 4, 4),
             At(3, 5, 5), At(3, 6, double.PositiveInfinity)],
            [car, car with { Id = -1 }, car with { Id = 2 }, car with { State = "updated" },
             car with { State = "invalid", Yaw = double.NaN }, car with { Id = 0, Speed = double.PositiveInfinity }]);
        var points = w.Debug("perception").Points;
        Check(points is [{ Id: "person-3", X: 5 }, { Id: "person-1", X: 1 }] && w.Metrics.ActiveResidents == 2,
            "Only valid observations count, in first-seen order with the last valid value per ID");
        Check(w.InspectVehicle(1, false).Behavior == "updated" && w.InspectVehicle(0, false).Behavior == "Not observed",
            "Invalid duplicate cars cannot overwrite an earlier valid sample or populate a missing slot");
        w.Step(.05, .05, 12, "clear", 4, [At(0, 0, 0, vehicle: 99)], []);
        Check(w.GetPerceptionRange(3) == 0 && w.Metrics.ActiveResidents == 1 &&
            w.InspectVehicle(1, false).Behavior == "Not observed", "Missing IDs never retain last tick's samples");
    }

    private static void RandomnessSettings()
    {
        var world = new IntelligenceWorld(capacity: 2, vehicleCapacity: 0);
        var first = world.EvaluateChoices(0);
        world.Configure("randomness", .5);
        Check(first.SequenceEqual(world.EvaluateChoices(0)),
            "Fresh native choices match an explicit randomness of 0.5");
        world.Configure("randomness", 1);
        var varied = world.EvaluateChoices(0);
        Check(varied.Max(c => c.Probability) < first.Max(c => c.Probability) &&
            varied.Select(c => c.Probability).SequenceEqual(DecisionPolicy.Softmax(first.Select(c => c.Utility).ToArray(), .87)),
            "Explicit randomness of 1 still gives lower-scoring alternatives a larger chance");
        var restored = new IntelligenceWorld(capacity: 2, vehicleCapacity: 0);
        restored.ImportMemory(world.ExportMemory());
        Check(Snapshot(restored).Randomness == 1, "Standalone version-2 imports retain the saved randomness");

        var local = IsometricTownSimulation.TownSimulation.CreateGame(1946);
        var worker = IsometricTownSimulation.TownSimulation.CreateGame(1946, worker: true);
        Check(Snapshot(local.Brain).Randomness == .5 && Snapshot(worker.Brain).Randomness == .5,
            "Fresh local and worker games use the same default as the control panel");
        worker.Configure("randomness", 1);
        var saved = worker.ExportMemory();
        local.ImportMemory(saved);
        Check(Snapshot(local.Brain).Randomness == .5, "A hosted reload applies the active default");
        local.Configure("randomness", .25);
        local.ImportMemory(saved);
        Check(Snapshot(local.Brain).Randomness == .25, "A hosted reload respects a user-selected override");
    }

    private static void ChoiceCaching()
    {
        var utilities = Enumerable.Range(0, 67).Select(i => 1000d - i % 9).ToArray();
        var original = utilities.ToArray();
        var weights = utilities.Select(u => Math.Exp((u - utilities.Max()) / .7)).ToArray();
        var sum = weights.Sum();
        var probabilities = DecisionPolicy.Softmax(utilities, .7);
        Check(probabilities.SequenceEqual(weights.Select(w => w / sum)) && utilities.SequenceEqual(original),
            "Softmax preserves the original accumulation order, repeated maxima and caller-owned input");
        utilities[0] = -1;
        Check(probabilities[0] == weights[0] / sum && DecisionPolicy.Softmax([], 1).Count == 0,
            "Retained probabilities remain independent, including after an empty evaluation");

        var w = New(capacity: 2);
        var baseline = w.ExportMemory();
        var retained = w.EvaluateChoices(0);
        var before = retained.ToArray();
        Check(before.All(c => c.AffordanceId != "barber") && w.RequestActivity(0, "barber", true),
            "Host assignment adds a previously unknown place");
        var updated = w.EvaluateChoices(0);
        var ids = updated.Select(c => c.AffordanceId).ToArray();
        Check(ids.Contains("barber") && ids.SequenceEqual(ids.Order(StringComparer.Ordinal)) &&
            updated.Select(c => c.Probability).SequenceEqual(DecisionPolicy.Softmax(updated.Select(c => c.Utility).ToArray(), .495)),
            "A new discovery updates the ordinal candidate sequence and probabilities");
        w.EvaluateChoices(1);
        w.ImportMemory(baseline);
        Check(retained.SequenceEqual(before) && updated.Any(c => c.AffordanceId == "barber") &&
            !w.EvaluateChoices(0).Any(c => c.AffordanceId == "barber"),
            "Further evaluations and imports preserve retained choices and replace the discovery cache");
    }

    private static void ActivityDecisions()
    {
        var random = new SeededRandom(1946);
        var reference = new SeededRandom(1946);
        Check(ActivitySelection.Sample([], random) is null && random.State == reference.State,
            "An empty choice set leaves the resident's random stream untouched");

        var selector = new ActivitySelection();
        ActivityScore[] scores = [new("bench", "read", 0, 0, default, 0, true), new("cafe", "eat", 1.4, 0, default, 0, true)];
        var choices = selector.AssignProbabilities(scores, ActivitySelection.Temperature(1));
        var expected = reference.Next() <= choices[1].Probability ? choices[1] : choices[0];
        Check(ActivitySelection.Sample(choices, random)?.Choice == expected && random.State == reference.State &&
              choices[0].AffordanceId == "cafe",
            "Selection uses one draw and gives the highest probability the first interval");
        Check(!ActivitySelection.ShouldReplan(scores, "bench") && ActivitySelection.ShouldReplan(scores, "closed"),
            "A utility gain of exactly 1.4 preserves the current goal unless it is unavailable");
        Check(!ActivitySelection.ShouldReplan([], "closed"), "An empty alternative set cannot start a new plan");

        var shortVisit = ActivityDuration.Sample(random, 15, 0);
        var longVisit = ActivityDuration.Sample(new SeededRandom(reference.State), 15, 1);
        reference.Next();
        reference.Next();
        Check(shortVisit < longVisit && random.State == reference.State,
            "Patience scales the same duration sample and sampling advances the stream twice");
        Check(ActivityDuration.Sample(random, .001, .5) == 3 && ActivityDuration.Sample(random, 100000, .5) == 180,
            "Ordinary activities stay within the three to 180 second range");
        Check(ActivityDuration.Sample(random, 100000, .5, "slide") is >= 6 and <= 12 &&
            ActivityDuration.Sample(random, .001, .5, "swing") is >= 9 and <= 17,
            "Playground gestures use their own timing limits");
    }

    private static void EventCaching()
    {
        var w = New(capacity: 1);
        var clear = w.ExportMemory();
        Check(w.WeatherOverride is null && w.Metrics.UnresolvedEvents == 0, "Empty event summary");
        w.NotifyEvent("rain", "Short shower", 0, 0, 1);
        w.NotifyEvent("rain", "Long shower", 0, 0, 5);
        Check(w.WeatherOverride == "rain" && w.Metrics.UnresolvedEvents == 2, "Overlapping showers start immediately");
        w.Step(1, 1, 12, "clear", 0, [], []);
        var wet = w.ExportMemory();
        Check(w.WeatherOverride == "rain" && w.Metrics.UnresolvedEvents == 1, "Only the shorter shower has expired");
        w.SetWeather("clear");
        w.SetClockWhilePaused(12, "clear");
        Check(w.WeatherOverride is null && w.Metrics.UnresolvedEvents == 0 && w.Site("cafe").Available,
            "Clearing showers while paused reopens dry seating in the same tick");
        w.ImportMemory(wet);
        Check(w.WeatherOverride is null && w.Site("cafe").Available && w.Events.All(e => e.Resolved),
            "A legacy shower stays in the saved history without overriding the current weather");
        w.ImportMemory(clear);
        Check(w.WeatherOverride is null && w.Metrics.UnresolvedEvents == 0 && w.Site("cafe").Available,
            "An empty import clears cached event references and weather");
    }

    private static void GeneratedIntentReuse()
    {
        var world = New(capacity: 1);
        var outside = At(0, 5, 8);
        world.Step(0, 0, 12, "clear", 1, [outside], []);
        Check(world.RequestActivity(0, "barber", true), "Barber visit starts");
        world.Step(.05, .05, 12, "clear", 1, [outside], []);
        var walking = world.GetCurrentIntent(0);
        world.Step(.05, .1, 12, "clear", 1, [outside], []);
        Check(walking.Travelling && ReferenceEquals(walking, world.GetCurrentIntent(0)),
            "Unchanged travel reuses its immutable intent");

        var barber = world.Site("barber");
        var inside = At(0, barber.X, barber.Z, inside: true);
        world.Step(.05, .15, 12, "clear", 1, [inside], []);
        world.Step(.05, .2, 12, "clear", 1, [inside], []);
        var arrived = world.GetCurrentIntent(0);
        world.Step(.05, .25, 12, "clear", 1, [inside], []);
        var performing = world.GetCurrentIntent(0);
        Check(walking.Travelling && arrived.Inside && !arrived.Travelling &&
            performing.ActionProgress > arrived.ActionProgress, "Arrival and progress publish new intents without modifying retained ones");

        var hostDuty = performing with { };
        world.Assign(0, hostDuty, hostDuty, DecisionType.AssignedActivity, new("Test duty", hostDuty.Narrative));
        world.Step(.05, .3, 12, "clear", 1, [inside], []);
        Check(ReferenceEquals(hostDuty, world.GetCurrentIntent(0)),
            "A value-equal host assignment keeps its own identity");
    }

    private static void InactiveResidentsAndViews()
    {
        var world = New(capacity: 1, vehicles: 1);
        var residents = world.Residents;
        var places = world.Affordances;
        var events = world.Events;
        var barber = places.Single(p => p.Id == "barber");
        var chairs = barber.Reservations;
        var actor = At(0, 5, 8);
        world.Step(0, 0, 12, "clear", 1, [actor], []);
        Check(world.RequestActivity(0, "barber", true), "Barber visit starts");
        var plan = world.GetIntent(0).Plan;
        var reservation = chairs.Single();
        world.Step(1, 1, 12, "clear", 1, [actor], []);
        Check(chairs.Single().Until == 31 && reservation.Until == 30,
            "A live view reflects renewal without changing a captured reservation");
        var saved = Snapshot(world);
        Check(saved.Affordances.Single(a => a.Id == "barber").Reservations.Single() == chairs.Single(),
            "Saving materializes the current reservation, including its renewed expiry");

        world.Step(1, 2, 12, "clear", 0, [actor], []);
        var idle = world.GetIntent(0);
        Check(chairs.Count == 0 && idle.Plan.Count == 0 && plan.Count > 0 && plan[^1].AffordanceId == "barber",
            "Deactivation clears the live claim while the old plan remains readable");
        world.Step(1, 3, 12, "clear", 0, [actor], []);
        var current = world.GetCurrentIntent(0);
        Check(ReferenceEquals(idle.Plan, current.Plan) && idle.CommitmentUntil == 2 &&
            current.CommitmentUntil == 3 && world.GetIntent(0).CommitmentUntil == 3,
            "Repeated inactivity reuses an empty plan and publishes the latest timestamp");
        world.Step(1, 4, 12, "clear", 0, [actor with { X = 42, VehicleId = 0 }], []);
        Check(world.GetIntent(0) is { DestinationX: 42, DestinationZ: 8, VehicleId: 0 } && idle.DestinationX == 5,
            "Inactive positions and occupants refresh without mutating earlier intents");
        world.Step(1, 5, 12, "clear", 0, [], []);
        Check(world.GetIntent(0) is { VehicleId: null } absent && absent.DestinationX == residents[0].Home.X &&
            absent.DestinationZ == residents[0].Home.Z && world.InspectVehicle(0).Behavior == "Not observed",
            "Missing observations use home coordinates and never imply a parked car");

        // A host can assign an errand after deactivation even without an observation.
        Check(world.RequestActivity(0, "barber", true) && chairs.Count == 1, "Inactive host errand reserves a chair");
        world.Step(1, 6, 12, "clear", 0, [], []);
        var inactive = Snapshot(world).Residents.Single();
        Check(chairs.Count == 0 && inactive.GoalId is null && inactive.Plan.Count == 0 &&
            inactive.CommitmentUntil == 6 && inactive.Needs.Hunger > saved.Residents.Single().Needs.Hunger,
            "A newly assigned errand is released on the next inactive step and needs still age");

        var response = world.NotifyEvent("gathering", "New destination", 5, 8, 60);
        Check(ReferenceEquals(residents, world.Residents) && ReferenceEquals(places, world.Affordances) &&
            ReferenceEquals(events, world.Events) && ReferenceEquals(chairs, barber.Reservations) &&
            events.Contains(response) && places.Any(p => p.EventId == response.Id),
            "Cached views reflect newly registered events and destinations");
        Check(residents is not IList<ResidentIdentity> { IsReadOnly: false } &&
            places is not IList<SemanticAffordance> { IsReadOnly: false } &&
            events is not IList<TownEvent> { IsReadOnly: false } && chairs is not IList<Reservation> { IsReadOnly: false },
            "Collection views do not expose mutable lists");
    }

    private static void InactiveConversation()
    {
        var world = New(capacity: 2);
        var pair = new[] { At(0, 2, 2), At(1, 2, 2) };
        world.Configure("sociability", 3);
        for (var t = 0; t < 140; t += 7)
        {
            world.Step(0, t, 12, "clear", 2, pair, []);
            world.NotifyInterrupted(0, "Meeting at the square");
            world.NotifyInterrupted(1, "Meeting at the square");
            if (!world.OfferConversation(0, 1)) continue;
            world.Step(1, t + 1, 12, "clear", 0, pair, []);
            var first = Snapshot(world);
            world.Step(1, t + 2, 12, "clear", 0, pair, []);
            var second = Snapshot(world);
            foreach (var id in new[] { 0, 1 })
            {
                Check(world.GetIntent(id) is { Activity: "idle", PartnerId: null } &&
                    first.Residents[id].Cooldowns[1 - id] == t + 16 &&
                    second.Residents[id].Cooldowns[1 - id] == t + 16,
                    "Both partners disengage once without extending their cooldown on later inactive ticks");
            }
            return;
        }
        throw new InvalidOperationException("Unable to start a conversation for the inactivity check");
    }

    private static void SharedTrainTransitions()
    {
        Check(Train.Sample(41.99).State == PhysicalTrainSchedule.Phase.Arriving &&
            Train.StopProgress(42) == 0 && Train.StopProgress(53.5) == .5 &&
            Train.Sample(65).State == PhysicalTrainSchedule.Phase.Departing &&
            Train.StopProgress(65) == 1 && Train.Sample(162) == Train.Sample(42),
            "The train repeats its 23-second platform stop every 120 elapsed seconds");
        Check(Train.NextArrival(41.99) == 42 && Train.NextArrival(42) == 162 &&
            Train.CurrentDeparture(42) == 65 && Train.CurrentDeparture(164.5) == 185 &&
            Train.NextArrival(185) == 282, "The next train arrival and current stop use the same timetable");
        var w = New(capacity: 1);
        w.Step(1, 5, 14, "clear", 1, [At(0, -33, -47.5)], []);
        w.Step(1, 6, 15.5, "clear", 1, [At(0, -33, -47.5)], []);
        Check(!w.Events.Any(e => e.Kind == "train") && !w.Affordances.Single(a => a.Id == "platform").Available,
            "clock crossing 15.25 cannot invent train arrival or boarding availability");
        Check(w.Affordances.Single(a => a.Id == "station").Available, "general station waiting remains available without a train");
        w.Step(36, 42, 15.5, "clear", 1, [At(0, -33, -47.5)], []);
        Check(PhysicalTrainSchedule.Sample(42).State == PhysicalTrainSchedule.Phase.AtPlatform &&
            w.Events.Count(e => e.Kind == "train") == 1 && w.Affordances.Single(a => a.Id == "platform").Available && w.Train.Arriving,
            "actual shared physical AtPlatform transition emits arrival and enables platform affordance");
        w.Step(1, 43, 15.5, "clear", 1, [At(0, -33, -47.5)], []);
        Check(w.Events.Count(e => e.Kind == "train") == 1, "holding at the platform does not repeat arrival emissions");
        w.Step(23, 66, 15.5, "clear", 1, [At(0, -33, -47.5)], []);
        Check(!w.Affordances.Single(a => a.Id == "platform").Available && !w.Train.Arriving &&
            w.Events.Single(e => e.Kind == "train").Resolved, "actual departure closes platform activity and expires arrival incident");
    }

    private static void StationDiscovery()
    {
        var world = New(capacity: 2);
        AgentObservation[] people = [At(0, 50, 35), At(1, -33, -27.95)];
        world.Step(1, 1, 14, "clear", 2, people, []);
        var before = Snapshot(world);
        Check(!before.Residents[0].Discovered.Contains("platform") &&
            before.Residents[1].Discovered.Contains("station") && before.Residents[1].Discovered.Contains("platform") &&
            world.EvaluateChoices(1).All(c => c.AffordanceId != "platform"),
            "Learning the station entrance reveals the platform without opening it early");
        world.Step(41, 42, 14, "clear", 2, people, []);
        var arrival = world.Events.Single(e => e.Kind == "train");
        var legacyResponse = "respond-" + arrival.Id;
        var choices = world.EvaluateChoices(0);
        Check(choices.Count(c => c.AffordanceId == "platform") == 1 && choices.All(c => c.AffordanceId != legacyResponse) &&
            !world.RequestActivity(0, legacyResponse, urgent: true),
            "Distant listeners learn one platform destination from an arrival");

        var legacy = Snapshot(world);
        legacy.Residents[0].Discovered.Remove("platform");
        legacy.Residents[0].Discovered.Add(legacyResponse);
        legacy.Residents[0].GoalId = legacyResponse;
        // Earlier v2 towns had no sampling evidence associated with this goal.
        legacy.Residents[0].Eligibility = null;
        legacy.Residents[0].Memories = legacy.Residents[0].Memories.Select(m => m.Decision is { } decision
            ? m with { Decision = decision with { Evidence = null } } : m).ToList();
        legacy.Residents[0].Plan.Clear();
        legacy.Residents[0].PlanIndex = 0;
        world.ImportMemory(JsonSerializer.Serialize(legacy, IntelligenceJsonContext.Default.WorldMemory));
        choices = world.EvaluateChoices(0);
        Check(world.CurrentGoal(0) == "platform" && choices.Any(c => c.AffordanceId == "platform") &&
            choices.All(c => c.AffordanceId != legacyResponse),
            "Version-2 histories with a temporary train response recover the platform");
        world.Step(23, 65, 14, "clear", 2, people, []);
        Check(world.EvaluateChoices(0).All(c => c.AffordanceId != "platform") &&
            Snapshot(world).Residents[0].Discovered.Contains("platform"),
            "Departure closes the platform without erasing knowledge of the destination");
    }

    private static void FountainTransitions()
    {
        Check(Fountain.DisplayDuration(null, 0, 6, 0, false) == 8 &&
            Fountain.DisplayDuration(null, 0, 6.5, 0, false) == 0 &&
            Fountain.DisplayDuration(23.99, 20, .01, 20.57, false) == 8,
            "The fountain starts at an exact opening hour and across midnight");
        Check(Fountain.DisplayDuration(10, 30, 10, 30, false) == null &&
            Fountain.DisplayDuration(10, 30, 10, 39, false) == null &&
            Fountain.DisplayDuration(10, 39, 10, 39, true) == 8,
            "A held hour does not repeat the fountain until a new preset is applied");
        Check(Fountain.DisplayDuration(10, 30, 10.5, 30, false) == 0 &&
            Fountain.DisplayDuration(10, 30, 13.5, 31, true) == 0 &&
            Fountain.DisplayDuration(10, 30, 9.5, 0, false) == 0,
            "Seeking or reloading between hours cancels an old display");
    }

    private static void RoadsideRepairStand()
    {
        var w = New(capacity: 2, vehicles: 1);
        VehicleObservation car = new(0, 1, 30, 49.6, 0, true, true, true, "broken at curb", Math.PI / 2);
        w.Step(0, 0, 12, "clear", 2, [At(0, 30, 48.1), At(1, 30, 48.1)], [car]);
        var incident = w.Events.Single(e => e.Kind == "breakdown");
        var response = w.Affordances.Single(a => a.EventId == incident.Id);
        Check(incident.X == car.X && incident.Z == car.Z && response.Z == 48.1 && response.X == 30 &&
            Math.Abs(response.Z - car.Z) > 1.25 && incident.Expires - incident.Started >= 180,
            "parked-car incident stays at motor while its repair goal is reachable outside the body on same-side sidewalk");
        car = car with { X = 32 };
        w.Step(1, 1, 12, "clear", 2, [At(0, 32, 48.1), At(1, 32, 48.1)], [car]);
        Check(response.X == 32 && response.Z == 48.1, "repair stand follows the actual observed vehicle pose");
        Check(w.RequestActivity(0, response.Id, true), "bystander can plan assistance at the reachable roadside stand");
        for (var t = 2; t < 160 && !incident.Resolved; t++)
        {
            var intent = w.GetIntent(0);
            w.Step(1, t, 12, "clear", 2, [At(0, intent.DestinationX, intent.DestinationZ, intent.Inside), At(1, 32, 48.1)], [car]);
        }
        Check(incident.Resolved && incident.Resolution.Contains("Assistance completed") &&
            Snapshot(w).Residents[1].Memories.Any(m => m.Kind == "help"),
            "actual tool acquisition and safe-stand performance repair that same observed breakdown, not an expiry");
        var lane = New(capacity: 2, vehicles: 1);
        lane.Step(0, 0, 12, "clear", 2, [At(0, 30, 48.1), At(1, 30, 48.1)],
            [new(0, 1, 30, 44.65, 0, true, false, true, "broken in lane", Math.PI / 2)]);
        var stand = lane.Affordances.Single(a => a.EventId == lane.Events.Single(e => e.Kind == "breakdown").Id);
        Check(stand.Z == 48.1 && stand.X == 30, "lane offset 1.65 maps to same-side sidewalk offset 5.1");
    }

    private static void AuthoredCompletionEffects()
    {
        static void AssertEffect(string id, Func<Needs, double> need, Func<NeedDelta, double> delta, double drift, bool authored = true)
        {
            var w = New(capacity: 1);
            var saved = Snapshot(w);
            saved.Residents[0].Needs = new(.9, .9, .9, .9, .9, .9, .9);
            w.ImportMemory(JsonSerializer.Serialize(saved, IntelligenceJsonContext.Default.WorldMemory));
            var target = w.Affordances.Single(a => a.Id == id);
            w.Step(0, 0, 12, "clear", 1, [At(0, target.X, target.Z)], []);
            Check(w.RequestActivity(0, id, true), "named affordance supports a real observed completion: " + id);
            var completed = false;
            for (var t = 1; t <= 180 && !completed; t++)
            {
                var before = Snapshot(w).Residents[0].Needs;
                var intent = w.GetIntent(0);
                w.Step(1, t, 12, "clear", 1, [At(0, intent.DestinationX, intent.DestinationZ, intent.Inside)], []);
                if (w.GetIntent(0).AffordanceId != id || w.GetIntent(0).ActionProgress != 1) continue;
                var after = Snapshot(w).Residents[0].Needs;
                var expected = Math.Clamp(Math.Clamp(need(before) + drift, 0, 1) + delta(target.NeedDeltas), 0, 1);
                Check(Math.Abs(need(after) - expected) < 1e-12, "completion applies the declared typed delta, not an activity-name substitute: " + id);
                Check(target.UsesActivityDefaultEffects == !authored &&
                    w.Inspect(0).Sections.Single(s => s.Title == "Affordance effects").Rows
                        .Single(r => r.Label == "Executable effects").Value == target.Effects,
                    "inspector effect readout uses the same authored/default data as completion: " + id);
                completed = true;
            }
            Check(completed, "named affordance actually finished before its physical timeout: " + id);
        }
        AssertEffect("bakery", n => n.Hunger, d => d.Hunger, .0013);
        AssertEffect("pharmacy", n => n.Safety, d => d.Safety, -.001);
        AssertEffect("bench-0", n => n.Fatigue, d => d.Fatigue, .00085);
        AssertEffect("bed-0", n => n.Fatigue, d => d.Fatigue, .00085, false);
    }

    private static void PersonalWorkRoutines()
    {
        var w = New(capacity: 300, vehicles: 80);
        var shifts = w.Residents.Select(r => w.GetSchedule(r.Id).Single(s => s.Activity == "work")).ToArray();
        Check(shifts.Select(s => (s.StartHour, s.EndHour)).Distinct().Count() > 20, "seeded job-specific work shifts are genuinely staggered");
        foreach (var resident in w.Residents)
        {
            var schedule = shifts[resident.Id];
            var offer = w.Affordances.Single(a => a.Id == "shift-" + resident.Id);
            Check(schedule.StartHour == offer.Opens && schedule.EndHour == offer.Closes && offer.Activity == "work",
                "one personal work window governs the schedule and shift affordance");
            if (resident.Id < 12 && resident.Role != "postal") continue;
            var building = w.Affordances.First(a => a.ResidentId is null && a.Indoor && a.PlaceId == resident.Workplace.Id);
            Check(offer.Opens >= building.Opens && offer.Closes <= building.Closes, "commercial work shifts respect their real building hours");
        }
        var bakeryStarts = w.Residents.Where(r => r.Id >= 12 && r.Workplace.Id == "place-2").Select(r => shifts[r.Id].StartHour).Average();
        var bookStarts = w.Residents.Where(r => r.Id >= 12 && r.Workplace.Id == "place-4").Select(r => shifts[r.Id].StartHour).Average();
        Check(bookStarts > bakeryStarts + 2, "bakery and bookshop occupations have materially different routine windows");
        var same = New(capacity: 300, vehicles: 80);
        var different = New(1947, 300, 80);
        Check(w.Residents.All(r => w.GetSchedule(r.Id).SequenceEqual(same.GetSchedule(r.Id))) &&
            w.Residents.Any(r => !w.GetSchedule(r.Id).SequenceEqual(different.GetSchedule(r.Id))),
            "personal schedules replay by seed and differ across seeds");
        Check(w.Residents.Where(r => r.Role == "postal").All(r => r.Workplace.Id == "place-5" &&
            w.GetSchedule(r.Id).Any(s => s.Activity == "deliver") &&
            w.Affordances.Single(a => a.Id == "shift-" + r.Id).Name.Contains("sorting")),
            "postal workers sort at the actual post office while delivery remains a separate routine");
        var one = New(capacity: 1);
        var window = one.GetSchedule(0).Single(s => s.Activity == "work");
        var work = one.Residents[0].Workplace;
        one.Step(0, 0, window.StartHour - .01, "clear", 1, [At(0, work.X, work.Z)], []);
        Check(!one.RequestActivity(0, "shift-0", true), "personal shift cannot start before its schedule window");
        one.Step(0, 0, (window.StartHour + window.EndHour) / 2, "clear", 1, [At(0, work.X, work.Z)], []);
        Check(one.RequestActivity(0, "shift-0", true), "personal shift is eligible inside the same schedule window");
        one.Step(0, 0, window.EndHour + .01, "clear", 1, [At(0, work.X, work.Z)], []);
        Check(!one.RequestActivity(0, "shift-0", true), "personal shift closes when its schedule window ends");
    }

    private static void IndoorArrivalObservation()
    {
        var w = New(capacity: 1);
        var hardware = w.Affordances.Single(a => a.Id == "hardware");
        w.Step(0, 0, 12, "clear", 1, [At(0, hardware.X, hardware.Z)], []);
        var incident = w.NotifyEvent("breakdown", "A nearby motor needs tools", hardware.X, hardware.Z, 240);
        w.Step(1, 1, 12, "clear", 1, [At(0, hardware.X, hardware.Z)], []);
        Check(w.RequestActivity(0, "respond-" + incident.Id, true), "repair plan begins at the actual hardware doorway");
        w.Step(.05, 1.05, 12, "clear", 1, [new(0, hardware.X, hardware.Z - 1.15, true, true, true, null, "Entering the shop")], []);
        Check(w.GetIntent(0).Inside && !w.GetIntent(0).Travelling && PlanStage(w, 0) == "Acquire",
            "authoritative indoor arrival is not reversed by the entry animation's lingering Moving flag");
        for (var t = 1.1; t <= 15 && !Snapshot(w).Residents[0].HasTools; t += .1)
            w.Step(.1, t, 12, "clear", 1, [new(0, hardware.X, hardware.Z - 1.15, true, false, true, null, "Inside the shop")], []);
        Check(Snapshot(w).Residents[0].HasTools, "stable observed interior performance actually acquires tools and unblocks assistance");
    }

    private static void ReplayAndTraits()
    {
        var a = New(1946);
        var b = New(1946);
        var c = New(1947);
        var observations = Enumerable.Range(0, 12).Select(id => At(id, id * .5, 4)).ToArray();
        for (var t = 0; t < 60; t++)
        {
            a.Step(.5, t * .5, 15, "clear", 12, observations, []);
            b.Step(.5, t * .5, 15, "clear", 12, observations, []);
            c.Step(.5, t * .5, 15, "clear", 12, observations, []);
        }
        Check(a.ExportMemory() == b.ExportMemory(), "same seed and physical inputs replay identically");
        Check(a.ExportMemory() != c.ExportMemory(), "different seeds change actual decisions and identity");
        var decisions = Snapshot(a).Residents.SelectMany(r => r.Memories).Where(m => m.Decision is not null).ToArray();
        Check(decisions.Length > 0 && decisions.All(m => m.Kind == "decision" && m.Decision!.Candidates.Count <= 12 &&
            m.Decision.Candidates.Any(c => c.AffordanceId == m.Decision.SelectedAffordanceId &&
                c.Probability == m.Decision.Probability && c.Utility == m.Decision.Utility) &&
            m.Decision.Reason.Contains("Softmax")), "successful stochastic choices persist selected and candidate utilities/probabilities/reasoning");
        var remembered = New(1946);
        remembered.ImportMemory(a.ExportMemory());
        Check(Durable(remembered) == Durable(a), "structured decision histories survive source-generated persistence");
        var longLived = New(capacity: 1);
        for (var t = 0; t <= 1000; t++)
        {
            var intent = longLived.GetIntent(0);
            longLived.Step(1, t, 12, "clear", 1, [At(0, intent.DestinationX, intent.DestinationZ, intent.Inside)], []);
        }
        Check(Snapshot(longLived).Residents[0].Memories.Count(m => m.Kind == "decision") == 16 &&
            Snapshot(longLived).Residents[0].Memories.Count <= 64,
            "many actually completed stochastic goals retain only sixteen structured decisions within bounded episodes");
        Check(a.Residents.Take(12).Select(r => r.Name.Split(' ')[0]).SequenceEqual(
            new[] { "Arthur", "Eleanor", "Walter", "Dorothy", "Henry", "Margaret", "George", "Ruth", "Edward", "Betty", "Frank", "Alice" }), "original twelve identities preserved");
        for (var id = 0; id < 11; id++)
        {
            var left = a.Residents[id].Personality;
            var right = a.Residents[id + 1].Personality;
            Check(left.Conscientiousness != right.Openness && left.Extraversion != right.Conscientiousness,
                "neighboring trait RNG streams are avalanche-derived, not shifted copies");
        }
        var p = new Personality(.5, .5, .05, .5, .5, .5, .5, .5, .5, .5, .5);
        var needs = new Needs(.2, .2, .4, .4, .1, .2, .1);
        double Social(Personality trait) => DecisionPolicy.Softmax(
            [DecisionPolicy.Utility(trait, needs, "socialize", 8, 0, 0, false, 0),
             DecisionPolicy.Utility(trait, needs, "read", 8, 0, 0, false, 0)], .8)[0];
        Check(Social(p with { Extraversion = .95 }) > Social(p) + .25, "extraversion materially changes softmax social probability");
        Check(DecisionPolicy.SocialAcceptance(p with { Extraversion = .95 }, needs, new(0, .2, .1), .2) >
            DecisionPolicy.SocialAcceptance(p, needs, new(0, .2, .1), .2) + .3, "recipient traits affect mutual acceptance");
        var low = DecisionPolicy.Utility(p, needs, "work", 0, 0, 0, false, 0);
        var high = DecisionPolicy.Utility(p, needs with { WorkObligation = .9 }, "work", 0, 0, 0, false, 0);
        Check(high > low + 2, "distinct work obligation affects actual work utility");
        Check(Math.Abs(DecisionPolicy.Softmax([1000, 1001], .7).Sum() - 1) < 1e-12, "numerically stable normalized softmax");
    }

    private static void PlaceCorrespondence()
    {
        var w = New();
        w.Step(0, 0, 12, "clear", 12, Enumerable.Range(0, 12).Select(id => At(id, -28.05, 7)).ToArray(), []);
        Check(w.GetPerceptionRange(0) == 8 && w.Debug("perception").Points.Any(p => p.Id == "person-0"),
            "public perception range agrees with active outdoor debug rings");
        var places = w.Affordances.Where(a => a.ResidentId is null && a.PlaceId.StartsWith("place-"))
            .Select(a => int.Parse(a.PlaceId.AsSpan(6))).Distinct().Order();
        Check(places.SequenceEqual(Enumerable.Range(0, 24)), "all 24 actual world.js selectable places have stable render correspondence");
        var bakery = w.Affordances.Single(a => a.Id == "bakery");
        var hardware = w.Affordances.Single(a => a.Id == "hardware");
        var post = w.Affordances.Single(a => a.Id == "post");
        Check(bakery.Name == "Rose’s Bakery" && bakery.PlaceId == "place-2" && bakery.X == -28.05 && bakery.Z == 7 &&
            hardware.Name == "Harris Hardware" && hardware.PlaceId == "place-3" &&
            post.Name == "Maplewood Post" && post.PlaceId == "place-5",
            "bakery, hardware and post use source-grounded building names and registration IDs");
        var diner = w.Affordances.Single(a => a.Id == "diner");
        var cafe = w.Affordances.Single(a => a.Id == "cafe");
        Check(diner.PlaceId == "place-8" && diner.X == -.5 && diner.Z == 37.5 &&
            cafe.PlaceId == diner.PlaceId && !cafe.Indoor && Math.Abs(cafe.X - diner.X) > 5,
            "Zofia's actual door and outdoor café tables are distinct stands at one real building");
        Check(w.Affordances.Single(a => a.Id == "police") is { PlaceId: "place-6", X: 13, Z: 37.1, Opens: 0, Closes: 24 }
            && !w.Affordances.Any(a => a.Id is "general" or "tailor"), "Police station occupies the old store's entrance");
        var clock = w.Affordances.Single(a => a.Id == "clock");
        Check(clock.X == -7 && clock.Z == -9 && clock.PlaceId == "place-15",
            "clock viewing stand is beside the actual -7,-6 tower rather than the gazebo");
        Check(w.Affordances.Single(a => a.Id == "bench-0").X == -6 &&
            w.Affordances.Single(a => a.Id == "bench-0").Z == 5.75 &&
            w.Affordances.Single(a => a.Id == "bench-4").X == 10.75,
            "park affordances respect actual bench positions and rotated safe front offsets");
        var hunger = Snapshot(w).Residents[0].Needs.Hunger;
        Check(w.RequestActivity(0, "bakery", true), "actual bakery can satisfy an eating goal");
        for (var t = 1; t <= 40; t++)
        {
            var intent = w.GetIntent(0);
            w.Step(1, t, 12, "clear", 12, Enumerable.Range(0, 12).Select(id => id == 0
                ? At(id, intent.DestinationX, intent.DestinationZ, intent.Inside) : At(id, 55, 55)).ToArray(), []);
            if (Snapshot(w).Residents[0].Memories.Any(m => m.Kind == "activity" && m.Text.Contains("eat at bakery"))) break;
        }
        Check(Snapshot(w).Residents[0].Needs.Hunger < hunger &&
            Snapshot(w).Residents[0].Memories.Any(m => m.Text.Contains("eat at bakery")),
            "correctly mapped bakery executes a real indoor meal and reduces hunger");
        w.Step(1, 41, 12, "clear", 12, Enumerable.Range(0, 12).Select(id => At(id, 0, 0, id == 0)).ToArray(), []);
        Check(w.GetPerceptionRange(0) == 0 && !w.Debug("perception").Points.Any(p => p.Id == "person-0"),
            "indoor actors do not get fictitious outdoor perception rings");
    }

    private static void NeedsAndWeather()
    {
        var w = New(capacity: 1);
        w.Step(0, 0, 10, "clear", 1, [At(0, 0, 0)], []);
        var initial = Snapshot(w).Residents[0].Needs;
        for (var i = 1; i <= 100; i++) w.Step(1, i, 10, "rain", 1, [At(0, 0, 0)], []);
        var wet = Snapshot(w).Residents[0].Needs;
        Check(wet.Hunger > initial.Hunger + .1 && wet.WorkObligation > initial.WorkObligation + .1, "continuous hunger and work obligations evolve independently of completed goals");
        Check(wet.Comfort > initial.Comfort + .3 && wet.Safety > initial.Safety + .2, "rain raises comfort deficit and safety pressure");
        for (var i = 101; i <= 160; i++) w.Step(1, i, 10, "rain", 1, [At(0, 0, 0, true)], []);
        Check(w.Events.Single(e => e.Kind == "rain") is { Resolved: false, Started: 1 },
            "Holding rain keeps the original announcement instead of creating a new bubble every minute");
        var dry = Snapshot(w).Residents[0].Needs;
        Check(dry.Comfort < wet.Comfort - .1, "observed indoor shelter restores comfort even while rain continues");
        foreach (var n in Snapshot(w).Residents.Select(r => r.Needs))
            Check(new[] { n.Hunger, n.Fatigue, n.Social, n.Stimulation, n.Safety, n.WorkObligation, n.Comfort }.All(v => v >= 0 && v <= 1), "all seven needs bounded");
        var rows = w.Inspect(0).Sections.First(s => s.Title == "Needs").Rows;
        Check(rows.Any(r => r.Label == "Work obligation") && rows.Any(r => r.Label.Contains("Comfort")), "inspector exposes distinct needs");
        var isolated = New(capacity: 9);
        var crowded = New(capacity: 9);
        for (var t = 0; t <= 30; t++)
        {
            isolated.Step(1, t, 12, "clear", 9, Enumerable.Range(0, 9).Select(id => At(id, 80 + id * 10, 80)).ToArray(), []);
            crowded.Step(1, t, 12, "clear", 9, Enumerable.Range(0, 9).Select(id => At(id, 80, 80)).ToArray(), []);
        }

        Check(Snapshot(crowded).Residents[0].Needs.Comfort > Snapshot(isolated).Residents[0].Needs.Comfort + .03,
            "local crowding independently raises comfort deficit");
        var worker = New(capacity: 1);
        worker.Step(0, 0, 12, "clear", 1, [At(0, -12, 26.8)], []);
        var beforeWork = Snapshot(worker).Residents[0].Needs.WorkObligation;
        Check(worker.RequestActivity(0, "shift-0", true), "personal workplace supports work goal");
        for (var t = 1; t <= 180; t++)
        {
            var intent = worker.GetIntent(0);
            worker.Step(1, t, 12, "clear", 1, [At(0, intent.DestinationX, intent.DestinationZ, intent.Inside)], []);
            if (worker.GetIntent(0).AffordanceId == "shift-0" && worker.GetIntent(0).ActionProgress == 1) break;
        }
        Check(Snapshot(worker).Residents[0].Needs.WorkObligation < beforeWork &&
            Snapshot(worker).Residents[0].Memories.Any(m => m.Kind == "activity" && m.Text.Contains("work at shift-0")),
            "actually completed semi-Markov work satisfies obligation without assuming a fixed dwell");
    }

    private static void PlansAndReservations()
    {
        var w = New(capacity: 3);
        w.Step(0, 0, 12, "clear", 3, [At(0, 5, 4), At(1, 5, 4), At(2, 55, 55)], []);
        var e = w.NotifyEvent("breakdown", "Test stalled motor", 5, 4, 180, 0);
        w.Step(2, 2, 12, "clear", 2, [At(0, 5, 4), At(1, 5, 4)], []);
        Check(w.RequestActivity(0, "respond-" + e.Id, true), "known event can become an assistance goal");
        Check(w.GetIntent(0).Plan.Count == 4 && w.GetIntent(0).Plan[0].Name == "Navigate supply" &&
            w.GetIntent(0).Plan[0].AffordanceId == "hardware", "GOAP computes an actual hardware-store prerequisite detour before assistance");
        var oldPlan = w.GetIntent(0).Plan;
        try
        {
            ((IList<PlannedAction>)oldPlan).Add(oldPlan[0]);
            throw new InvalidOperationException("Intelligence check failed: intent plan must remain read-only");
        }
        catch (NotSupportedException) { assertions++; }
        for (var t = 3; t <= 10; t++) w.Step(1, t, 12, "clear", 2, [At(0, 5, 4), At(1, 5, 4)], []);
        Check(!Snapshot(w).Residents[0].HasTools && !e.Resolved, "elapsed time cannot complete navigation or manufacture tools");
        var seen = new HashSet<string>();
        for (var t = 11; t <= 90 && !e.Resolved; t++)
        {
            var intent = w.GetIntent(0);
            seen.Add(PlanStage(w, 0));
            w.Step(1, t, 12, "clear", 2, [At(0, intent.DestinationX, intent.DestinationZ, intent.Inside), At(1, 55, 55)], []);
        }
        Check(Snapshot(w).Residents[0].HasTools && seen.Contains("Acquire") && seen.Contains("Perform"),
            "observed arrival advances the plan through acquisition and performance");
        Check(e.Resolved && e.Resolution.Contains("GOAP"), "physical multistep assistance resolves breakdown with reported mechanism");
        Check(!w.Affordances.First(a => a.Id == "respond-" + e.Id).Reservations.Any(r => r.ResidentId == 0), "completion releases reservation");
        Check(w.RequestActivity(0, "barber", true) && w.RequestActivity(1, "barber", true), "two compatible residents reserve two barber chairs");
        Check(oldPlan.Count == 4 && oldPlan[0].AffordanceId == "hardware" &&
            w.GetIntent(0).Plan.All(action => action.AffordanceId != "hardware"),
            "a captured read-only plan remains attached to its original list when a new goal replaces it");
        Check(!w.RequestActivity(2, "barber", true), "a third resident cannot overbook two chairs");
        Check(w.Affordances.First(a => a.Id == "barber").Reservations.Count == 2, "capacity is enforced by real reservations");
        w.Step(1, 91, 12, "clear", 1, [At(0, -28, -13), At(1, -28, -13)], []);
        Check(w.Affordances.First(a => a.Id == "barber").Reservations.Count <= 1, "population/physical deactivation releases reservations");
        w.Step(1, 92, 23, "clear", 1, [At(0, -28, -13)], []);
        Check(!w.RequestActivity(0, "barber", true), "opening hours change eligibility");
        Check(!w.RequestActivity(0, "bed-1", true), "apartment unit belongs to its actual resident");
        Check(w.Residents.Select(r => r.Home.Id).Distinct().Count() == 3 &&
            w.Affordances.Where(a => a.Id.StartsWith("bed-")).Select(a => a.Name).Distinct().Count() == 3, "distinct semantic apartments, not three shared beds");
    }

    private static void SelfRepairPersistence()
    {
        var w = New(capacity: 1, vehicles: 1);
        VehicleObservation car = new(0, 0, 20, 20, 0, true, true, false, "parked");
        w.Step(0, 0, 12, "clear", 1, [At(0, 5, 4)], [car]);
        var incident = w.NotifyEvent("breakdown", "My motor needs repairs", 5, 4, 180, 0);
        w.Step(2, 2, 12, "clear", 1, [At(0, 5, 4)], [car]);
        Check(w.RequestActivity(0, "respond-" + incident.Id, true), "owner can plan assistance to their own vehicle");
        for (var t = 3; t < 100 && !incident.Resolved; t++)
        {
            var intent = w.GetIntent(0);
            w.Step(1, t, 12, "clear", 1, [At(0, intent.DestinationX, intent.DestinationZ, intent.Inside)], [car]);
        }
        var saved = Snapshot(w).Residents[0];
        Check(incident.Resolved && saved.Memories.Any(m => m.Kind == "help" && m.Text.Contains("repaired")),
            "successful self-repair preserves the repair episode");
        Check(saved.Relationships.All(r => r.OtherId != 0), "self-repair does not create a self relationship");
        var restored = New(capacity: 1, vehicles: 1);
        restored.ImportMemory(w.ExportMemory());
        Check(Durable(restored) == Durable(w), "self-repaired vehicle memory exports/imports without invalid identity relationships");
    }

    private static void Transport()
    {
        var w = New(capacity: 2, vehicles: 1);
        var owner = w.Residents.Single(r => r.VehicleId == 0).Id;
        var other = 1 - owner;
        VehicleObservation Car(double x, double z, bool parked) => new(0, owner, x, z, parked ? 0 : 2, true, parked, false, parked ? "parked" : "driving");
        w.Step(0, 0, 12, "clear", 2, [At(owner, 30, -28), At(other, 0, 0)], [Car(33, -28, true)]);
        Check(w.RequestActivity(owner, "barber", true), "owner can select distant errand");
        var intent = w.GetIntent(owner);
        Check(intent.WantsVehicle && intent.DestinationX == -28.05 && intent.DestinationZ == -13, "walk-to-car retains final destination and observable vehicle desire");
        for (var t = 1; t <= 5; t++) w.Step(1, t, 12, "clear", 2, [At(owner, 30, -28), At(other, 0, 0)], [Car(33, -28, true)]);
        Check(PlanStage(w, owner) == "Board vehicle", "boarding waits for physical occupant transition, not time");
        w.Step(1, 6, 12, "clear", 2, [At(owner, 33, -28, false, 0), At(other, 0, 0)], [Car(33, -28, true)]);
        Check(PlanStage(w, owner) == "Drive / park" && w.GetIntent(owner).WantsVehicle, "observed boarding advances to driving");
        w.Step(1, 7, 12, "clear", 2, [At(owner, -23, -13, false, 0), At(other, 0, 0)], [Car(-23, -13, false)]);
        Check(w.GetIntent(owner).WantsVehicle, "unparked vehicle cannot complete travel");
        w.Step(1, 8, 12, "clear", 2, [At(owner, -23, -13, false, 0), At(other, 0, 0)], [Car(-23, -13, true)]);
        Check(PlanStage(w, owner) == "Exit vehicle" && !w.GetIntent(owner).WantsVehicle, "physical parked state requests exiting");
        w.Step(1, 9, 12, "clear", 2, [At(owner, -23, -13), At(other, 0, 0)], [Car(-23, -13, true)]);
        Check(PlanStage(w, owner) == "Walk last leg" && !w.GetIntent(owner).WantsVehicle, "observed exit walks final leg without reboarding");
        w.Step(1, 10, 12, "clear", 2, [At(owner, -28.05, -13), At(other, 0, 0)], [Car(-23, -13, true)]);
        Check(w.GetIntent(owner).Inside, "physical arrival requests entry to interior activity");
        Check(w.InspectVehicle(0).Sections.Any(s => s.Title == "Transport intent"), "vehicle inspector has owner and physical routing state");
        var distant = New(capacity: 2, vehicles: 1);
        distant.Step(0, 0, 12, "clear", 2, [At(owner, 30, -28), At(other, 0, 0)], [Car(33, -28, true)]);
        Check(distant.RequestActivity(owner, "barber", true), "distant-parking test starts an owner trip");
        distant.Step(1, 1, 12, "clear", 2, [At(owner, 33, -28, false, 0), At(other, 0, 0)], [Car(33, -28, true)]);
        Check(PlanStage(distant, owner) == "Drive / park", "newly boarded parked car is not mistaken for completed parking");
        distant.Step(1, 2, 12, "clear", 2, [At(owner, 33, 35, false, 0), At(other, 0, 0)], [Car(33, 35, false)]);
        distant.Step(1, 3, 12, "clear", 2, [At(owner, 33, 35, false, 0), At(other, 0, 0)], [Car(33, 35, true)]);
        Check(PlanStage(distant, owner) == "Exit vehicle" && !distant.GetIntent(owner).WantsVehicle,
            "completed parking beyond 35 units from the goal still requests exit");
        distant.Step(1, 4, 12, "clear", 2, [At(owner, 33, 35), At(other, 0, 0)], [Car(33, 35, true)]);
        Check(PlanStage(distant, owner) == "Walk last leg" && !distant.GetIntent(owner).WantsVehicle &&
            distant.GetIntent(owner).DestinationX == -28.05, "distant parked bay continues final walk without reboarding");
        var authoritative = New(capacity: 2, vehicles: 1);
        authoritative.Step(0, 0, 12, "clear", 2, [At(owner, 30, -28), At(other, 0, 0)], [Car(33, -28, true)]);
        Check(authoritative.RequestActivity(owner, "barber", true), "host-disembark test starts trip");
        authoritative.Step(1, 1, 12, "clear", 2, [At(owner, 33, -28, false, 0), At(other, 0, 0)], [Car(33, -28, true)]);
        authoritative.Step(1, 2, 12, "clear", 2, [At(owner, 33, 35, false, 0), At(other, 0, 0)], [Car(33, 35, false)]);
        authoritative.Step(1, 3, 12, "clear", 2, [At(owner, 33, 35), At(other, 0, 0)], [Car(33, 35, true)]);
        Check(PlanStage(authoritative, owner) == "Walk last leg" && !authoritative.GetIntent(owner).WantsVehicle,
            "authoritative occupant-to-null transition suppresses reboarding even without a preceding Exit intent");
    }

    private static void PostalPerformance()
    {
        var w = New();
        w.Step(0, 0, 12, "clear", 12, Enumerable.Range(0, 12).Select(id => At(id, 0, 0)).ToArray(), []);
        Check(w.RequestActivity(11, "mailbox-0", true), "postal occupation can request actual mailbox");
        var observedProgress = new List<double>();
        for (var t = 1; t <= 20; t++)
        {
            var intent = w.GetIntent(11);
            var obs = Enumerable.Range(0, 12).Select(id => id == 11 ? At(id, intent.DestinationX, intent.DestinationZ) : At(id, 55, 55)).ToArray();
            w.Step(.5, t * .5, 12, "clear", 12, obs, []);
            intent = w.GetIntent(11);
            if (intent.MailboxIndex == 0 && intent.Gesture == "delivering") observedProgress.Add(intent.ActionProgress);
            if (observedProgress.LastOrDefault() == 1) break;
        }
        Check(observedProgress.Any(p => p > 0 && p < 1) && observedProgress.Last() == 1 &&
            observedProgress.SequenceEqual(observedProgress.Order()), "physical mailbox performance publishes monotonic progress through authoritative deposit completion");
        Check(w.RequestActivity(11, "shift-11", true), "postal carrier can return to a sorting shift at the post office");
        var sorted = false;
        for (var t = 0; t < 60 && !sorted; t++)
        {
            var intent = w.GetIntent(11);
            w.Step(.5, w.Elapsed + .5, 12, "clear", 12, Enumerable.Range(0, 12).Select(id => id == 11
                ? At(id, intent.DestinationX, intent.DestinationZ, intent.Inside) : At(id, 55, 55)).ToArray(), []);
            intent = w.GetIntent(11);
            Check(intent.MailboxIndex is null && intent.Gesture != "delivering", "sorting shift never emits a ghost mailbox delivery");
            sorted = intent.Activity == "work" && intent.Gesture == "sorting" && intent.ActionProgress > 0;
        }
        Check(sorted, "observed post-office work performs sorting rather than an unaddressed letter delivery");
    }

    private static void SocialAndInformation()
    {
        var w = New(capacity: 4);
        w.Step(0, 0, 12, "clear", 4, [At(0, 0, 0), At(1, 0, 0), At(2, 45, 35), At(3, 50, 35)], []);
        var old = Enumerable.Range(1, 3).Select(i => w.NotifyEvent("gathering", $"Previous meeting {i}", 0, 0, 2.5)).ToArray();
        var e = w.NotifyEvent("gathering", "Local news at the fountain", 0, 0, 300);
        w.Step(2, 2, 12, "clear", 4, [At(0, 0, 0), At(1, 0, 0), At(2, 45, 35), At(3, 50, 35)], []);
        Check(Snapshot(w).Residents[0].Information.Any(i => i.EventId == e.Id) &&
            !Snapshot(w).Residents[2].Information.Any(i => i.EventId == e.Id), "events are locally witnessed rather than globally injected");
        w.Step(1, 3, 12, "clear", 0, [], []);
        Check(old.All(ev => ev.Resolved && ev.KnownBy == 2),
            "Three earlier witnessed events remain in memory after resolution");
        w.Configure("sociability", 3);
        w.Step(0, 3, 12, "clear", 4, [At(0, 35, 35), At(1, 50, 35), At(2, 35, 35), At(3, 50, 35)], []);
        var accepted = false;
        var time = 3d;
        for (var i = 0; i < 40 && !accepted; i++)
        {
            w.NotifyInterrupted(0, "Host arrived at a social rendezvous.");
            w.NotifyInterrupted(2, "Host arrived at a social rendezvous.");
            accepted = w.OfferConversation(0, 2);
            if (accepted) break;
            time += 7;
            // Inactivity ends incidental goals but preserves honest invitations and cooldowns.
            w.Step(7, time, 12, "clear", 0, [], []);
            w.Step(0, time, 12, "clear", 4, [At(0, 35, 35), At(1, 50, 35), At(2, 35, 35), At(3, 50, 35)], []);
        }

        Check(accepted, "mutual probabilistic invitation eventually accepted");
        Check(w.GetIntent(0).PartnerId == 2 && w.GetIntent(2).PartnerId == 0, "social commitment is reciprocal");
        Check(w.GetIntent(0).Activity == "greeting" && w.GetIntent(2).Gesture == "greeting" &&
            !Snapshot(w).Residents[2].Information.Any(i => i.EventId == e.Id),
            "accepted partners genuinely greet before talking or exchanging information");
        for (var greeting = 0; greeting < 2; greeting++)
        {
            time++;
            w.Step(1, time, 12, "clear", 4, [At(0, 35, 35), At(1, 50, 35), At(2, 35, 35), At(3, 50, 35)], []);
        }
        Check(w.GetIntent(0).Activity == "conversation" && w.GetIntent(0).Gesture == "talking",
            "C# greeting phase progresses to actual talking");
        var received = Snapshot(w).Residents[2].Information;
        Check(received.Any(i => i.EventId == e.Id && i.SourceId == 0 && i.Confidence == .9) &&
            !received.Any(i => old.Any(stale => stale.Id == i.EventId)),
            "Resolved high-confidence memories do not displace a live story or spread during conversation");
        Check(e.KnownBy == 3, "Repeated conversations count a recipient only once");
        Check(!w.OfferConversation(0, 1), "committed residents reject competing social invitations");
        var end = w.GetIntent(0).CommitmentUntil;
        while (time <= end + 1)
        {
            time++;
            w.Step(1, time, 12, "clear", 4, [At(0, 35, 35), At(1, 50, 35), At(2, 35, 35), At(3, 50, 35)], []);
        }
        Check(Snapshot(w).Residents[0].Relationships.Any(r => r.OtherId == 2 && r.Trust > .15) &&
            Snapshot(w).Residents[2].Relationships.Any(r => r.OtherId == 0 && r.Conversations == 1), "completed conversation builds reciprocal persistent relationships");
        Check(!w.OfferConversation(0, 2), "pair cooldown prevents repetitive fixed-loop conversations");
        Check(w.Debug("propagation").Links.Any(l => l.FromId == 0 && l.ToId == 2), "debug propagation records real source links");
        w.Configure("sociability", 0);
        time += 60;
        w.Step(60, time, 12, "clear", 0, [], []);
        time += 5;
        w.Step(5, time, 12, "clear", 4, [At(0, 35, 35), At(1, 50, 35), At(2, 35, 35), At(3, 50, 35)], []);
        w.Configure("sociability", 3);
        var recognized = false;
        for (var attempt = 0; attempt < 10 && !recognized; attempt++)
        {
            w.NotifyInterrupted(0, "Host arranged a second meeting.");
            w.NotifyInterrupted(2, "Host arranged a second meeting.");
            recognized = w.OfferConversation(0, 2);
            if (recognized) break;
            time += 7;
            w.Step(7, time, 12, "clear", 4, [At(0, 35, 35), At(1, 50, 35), At(2, 35, 35), At(3, 50, 35)], []);
        }
        Check(recognized && w.GetIntent(0).Gesture == "greeting" && w.GetIntent(0).Narrative.Contains("Recognizes") &&
            Snapshot(w).Residents[0].Memories.Any(m => m.Kind == "greeting" && m.Text.Contains("Recognizes")),
            "repeat greeting recognizes the actual prior relationship and persists its episode");
        var copy = New(capacity: 4);
        copy.ImportMemory(w.ExportMemory());
        Check(Durable(copy) == Durable(w), "greeting/recognition memories persist while transient partner states reset");
    }

    private static void InformationRetention()
    {
        var w = New(capacity: 1);
        for (var i = 1; i <= 35; i++)
        {
            w.NotifyEvent("gathering", $"News {i}", 0, 0, 1.5);
            w.Step(1, i, 12, "clear", 1, [At(0, 0, 0)], []);
        }
        var retained = Snapshot(w).Residents[0].Information.Select(i => i.EventId).ToHashSet();
        Check(retained.Count == 32 && !retained.Contains(w.Events[0].Id) &&
            w.Events.All(e => e.KnownBy == (retained.Contains(e.Id) ? 1 : 0)),
            "Evicting old information also updates the informed count");
        var copy = New(capacity: 1);
        copy.ImportMemory(w.ExportMemory());
        Check(copy.Events.Select(e => e.KnownBy).SequenceEqual(w.Events.Select(e => e.KnownBy)),
            "Reload restores informed counts from retained information");
        for (var i = 1; i <= 6; i++) copy.Step(60, 35 + i * 60, 12, "clear", 0, [], []);
        Check(!copy.Events.Any(e => e.Kind == "gathering") && Snapshot(copy).Residents[0].Information.Count == 0,
            "Retiring events drops their information even for inactive residents");
    }

    private static void StoryAndRetirement()
    {
        var w = New(capacity: 3, vehicles: 1);
        var observations = new[] { At(0, 0, 0), At(1, 0, 1), At(2, 0, 2) };
        w.NotifyEvent("gathering", "Families visit the fountain", 0, 0);
        w.Step(1, 1, 12, "clear", 3, observations, []);
        Check(w.RequestActivity(2, "fountain", true), "Owner can choose a destination");
        var person = w.Inspect(2);
        var car = w.InspectVehicle(0);
        foreach (var (summary, detail) in new[] { (w.Inspect(2, false), person), (w.InspectVehicle(0, false), car) })
            Check(summary.Sections.Count == 0 && summary.DecisionHistory is null && summary.Forecast is null && detail.Sections.Count > 0 &&
                detail.CurrentDecision?.DestinationId == "fountain" &&
                summary with { Sections = detail.Sections, RecentMemories = detail.RecentMemories,
                    DecisionHistory = detail.DecisionHistory, Forecast = detail.Forecast } == detail &&
                summary.RecentMemories!.SequenceEqual(detail.RecentMemories!), "Lightweight story agrees with full inspector");
        Check(person.Destination == w.Affordances.Single(a => a.Id == "fountain").Name &&
            car.Destination == person.Destination && person.RecentMemories is { Length: > 0 and <= 3 } &&
            person.RecentMemories.Any(s => s.Contains("Families visit")) && person.RecentMemories.SequenceEqual(car.RecentMemories!),
            "Story and vehicle inspector carry the owner's current destination and recent experiences");
        var hunger = Snapshot(w).Residents[2].Needs.Hunger;
        for (var i = 2; i <= 20; i++) w.Step(1, i, 12, "clear", 0, observations, []);
        Check(w.Metrics.Reservations == 0 && w.Inspect(2).Destination is null &&
            w.GetIntent(2).CommitmentUntil == 20 && Snapshot(w).Residents[2].Needs.Hunger > hunger,
            "Repeated inactive ticks release claims once while preserving needs and the idle clock");
        w.Step(1, 21, 12, "clear", 3, observations, []);
        Check(w.RequestActivity(2, "fountain", true) &&
            w.Affordances.Single(a => a.Id == "fountain").Reservations.Count(r => r.ResidentId == 2) == 1,
            "Reactivation allows one fresh reservation");
    }

    private static void TownBulletin()
    {
        var town = new IsometricTownSimulation.TownSimulation(1946, true);
        town.Configure("people", 5);
        town.Configure("traffic", 0);
        town.Configure("eventFrequency", 0);
        town.Configure("weather", "rain");
        town.Advance(.3);
        var shower = town.GetIncidents().Single(e => e.Kind == "rain");
        Check(!shower.Resolved && shower.KnownBy == 5 && shower.Title.Contains("Rain"),
            "The town bulletin exposes a titled weather announcement and its witnesses");
        town.Configure("weather", "clear");
        town.Advance(.1);
        var cleared = town.GetIncidents().Single(e => e.Id == shower.Id);
        Check(cleared.Resolved && cleared.Resolution == "Weather cleared." && !shower.Resolved,
            "Resolved bulletins retain their IDs without changing past snapshots");
        for (var i = 0; i < 140; i++) town.Advance(.3);
        var train = town.GetIncidents().Single(e => e.Kind == "train");
        Check(train.X == -33 && train.Z == -47.5 && train.Title.Contains("train") && train.KnownBy > 0,
            "A scheduled train supplies the platform location and informed count even at zero event frequency");

        // Weather buttons are usable while the town is paused. A fresh
        // selection should be enough to update both the sky and the bulletin.
        town.Configure("paused", true);
        var before = town.Advance(0);
        town.Configure("weather", "rain");
        var wet = town.Advance(0);
        var rainId = wet.Moments!.Single(m => m.Kind == "rain").Id;
        var savedRain = town.ExportMemory();
        foreach (var sky in new[] { "windy", "cloudy", "clear" })
        {
            town.Configure("weather", sky);
            var frame = town.Advance(.35);
            Check(frame.Weather == sky && frame.Elapsed == before.Elapsed && !frame.Moments!.Any(m => m.Kind == "rain") &&
                town.PauseForMoment(rainId) == null, "Dry weather must immediately retire paused rain and its shortcut");
            town.Configure("weather", "rain");
            rainId = town.Advance(0).Moments!.Single(m => m.Kind == "rain").Id;
        }
        town.Configure("weather", "windy");
        town.ImportMemory(savedRain);
        var restored = town.Advance(0);
        Check(restored.Weather == "windy" && !restored.Moments!.Any(m => m.Kind == "rain"),
            "Restoring old memories changed the selected sky");
        town.Configure("dayCycle", true);
        town.Configure("time", 5);
        town.Configure("paused", false);
        Check(town.Advance(.2).Time > 5, "Setting the hour reset the running day cycle");
        town.Configure("dayCycle", false);
        town.Configure("time", 17);
        Check(town.Advance(.2).Time == 17, "Setting the hour restarted a held clock");
    }

    private static void CommitmentsAndPersistence()
    {
        var w = New(capacity: 4);
        w.Step(0, 0, 12, "clear", 4, [At(0, 5, 4), At(1, 5, 4), At(2, 5, 4), At(3, 5, 4)], []);
        Check(w.RequestActivity(0, "books", true), "explicit eligible goal accepted");
        Check(!w.RequestActivity(0, "diner"), "nonurgent goal cannot override protected commitment");
        var emergency = w.NotifyEvent("emergency", "Urgent assistance at the square", 5, 4, 100);
        w.Step(2, 2, 12, "clear", 4, [At(0, 5, 4), At(1, 5, 4), At(2, 5, 4), At(3, 5, 4)], []);
        Check(Snapshot(w).Residents.Any(r => r.GoalId == "respond-" + emergency.Id &&
            r.Memories.Any(m => m.Kind == "interruption")), "reactive emergency can interrupt commitment and records why");
        var saved = w.ExportMemory();
        var restored = New(capacity: 4);
        restored.ImportMemory(saved);
        Check(Durable(restored) == Durable(w) && restored.Elapsed == w.Elapsed, "versioned persistence roundtrips durable cognition and clock");
        Check(restored.Affordances.All(a => a.Reservations.Count == 0) && Enumerable.Range(0, 4).All(id => !restored.GetIntent(id).Inside),
            "reload discards stale reservations and interior/transport state");
        var normalized = restored.ExportMemory();
        Reject(() => restored.ImportMemory("{"), "malformed import rejected explicitly");
        var incompatible = JsonNode.Parse(saved)!.AsObject();
        incompatible["seed"] = 123;
        Reject(() => restored.ImportMemory(incompatible.ToJsonString()), "identity seed mismatch rejected");
        incompatible = JsonNode.Parse(saved)!.AsObject();
        incompatible["residents"]![0]!["needs"]!["comfort"] = 2;
        Reject(() => restored.ImportMemory(incompatible.ToJsonString()), "out of range comfort rejected");
        foreach (var field in new[] { "needs", "emotion" })
        {
            incompatible = JsonNode.Parse(saved)!.AsObject();
            incompatible["residents"]![0]![field] = null;
            Reject(() => restored.ImportMemory(incompatible.ToJsonString()), $"null {field} rejected before converting to internal state");
        }
        incompatible = JsonNode.Parse(saved)!.AsObject();
        incompatible["residents"]![0]!["relationships"] = new JsonArray((JsonNode?)null);
        Reject(() => restored.ImportMemory(incompatible.ToJsonString()), "null collection entries explicitly rejected");
        Check(restored.ExportMemory() == normalized, "failed imports are atomic");
        w.ImportMemory(saved);
        for (var t = 3; t < 20; t++)
        {
            var obs = Enumerable.Range(0, 4).Select(id => At(id, 5, 4)).ToArray();
            w.Step(1, t, 12, "clear", 4, obs, []);
            restored.Step(1, t, 12, "clear", 4, obs, []);
        }
        Check(w.ExportMemory() == restored.ExportMemory(), "two restored worlds advance deterministically from actual fresh observations");
        var next = restored.Elapsed + 1;
        restored.Step(1, next, 12, "clear", 4, Enumerable.Range(0, 4).Select(id => At(id, -55, -55)).ToArray(), []);
        Check(Enumerable.Range(0, 4).All(id => !restored.GetIntent(id).Inside), "fresh distant physical poses cannot inherit successful interior arrival");
    }

    private static void ScaleAndLod()
    {
        var w = New(capacity: 300, vehicles: 80);
        var far = New(capacity: 300, vehicles: 80);
        far.SetFocus(500, 500);
        var obs = Enumerable.Range(0, 300).Select(id => At(id, -35 + id % 20 * 3.5, -35 + id / 20 * 4.5)).ToArray();
        // Only the first three motorists are in a real line. The other bays
        // contain parked cars, each of which must be ignored for congestion.
        var vehicles = Enumerable.Range(0, 80).Select(id => new VehicleObservation(id, 80 + id, 20, -30 + id * 5, 0, true, id >= 3, false, "stopped")).ToArray();
        foreach (var car in vehicles.Take(3)) obs[car.OwnerId] = At(car.OwnerId, car.X, car.Z, vehicle: car.Id);
        var stopwatch = Stopwatch.StartNew();
        for (var t = 0; t <= 200; t++)
        {
            w.Step(.05, t * .05, 15, "clear", 300, obs, vehicles);
            far.Step(.05, t * .05, 15, "clear", 300, obs, vehicles);
        }
        stopwatch.Stop();
        Check(w.Residents.Count == 300 && w.Metrics.VehicleOwners == 80 && w.Residents.Where(r => r.VehicleId is not null).Select(r => r.Id).SequenceEqual(Enumerable.Range(80, 80)), "300 persistent residents and owners 80..159");
        Check(w.Metrics.CognitiveUpdates > 1500 && w.Metrics.PlannerExpansions > 0 && w.Metrics.PerceptionCandidates > 0, "scale run executes actual staggered cognition, GOAP and perception");
        Check(far.Metrics.CognitiveUpdates < w.Metrics.CognitiveUpdates * .6, "camera-distance LOD reduces cognition without freezing needs");
        Check(w.Events.Any(e => e.Kind == "congestion" && e.KnownBy > 0), "stopped observed traffic derives locally known congestion");
        Check(w.Affordances.All(a => a.Reservations.Count <= a.Capacity && a.Occupancy <= a.Capacity), "capacity invariant holds at scale");
        Check(w.Metrics.Memories <= 300 * 64 && w.Metrics.Relationships <= 300 * 32, "bounded histories at scale");
        Check(new IntelligenceWorld(capacity: 5).Residents.Count == 5, "default owner allocation safely adapts to small capacity");
        var saved = w.ExportMemory();
        var copy = New(capacity: 300, vehicles: 80);
        copy.ImportMemory(saved);
        Check(Durable(copy) == Durable(w) && copy.Elapsed == w.Elapsed, "300/80 source-generated durable persistence roundtrip");
        Console.WriteLine($"PASS · 300/80 native scale · {w.Metrics.CognitiveUpdates} cognitive updates · {w.Metrics.PlannerExpansions} GOAP expansions · {w.Metrics.PerceptionCandidates} spatial candidates · paired 10s runs {stopwatch.ElapsedMilliseconds}ms · snapshot {saved.Length} chars");
    }

    private static void OrganicEvents()
    {
        var w = new IntelligenceWorld(1946, 24, 4);
        var kinds = new HashSet<string>();
        var obs = Enumerable.Range(0, 24).Select(id => At(id, -30 + id % 6 * 10, -30 + id / 6 * 15)).ToArray();
        var cars = Enumerable.Range(0, 4).Select(id => new VehicleObservation(id, 20 + id, 20, -30 + id * 15, 2, true, false, false, "moving")).ToArray();
        // Include three common false positives in the random incident pool:
        // an empty vehicle, a motor still parked after boarding, and an inactive trip.
        cars[1] = cars[1] with { Parked = true, Speed = 0 };
        cars[2] = cars[2] with { Active = false };
        foreach (var car in cars.Skip(1)) obs[car.OwnerId] = At(car.OwnerId, car.X, car.Z, vehicle: car.Id);
        var rainOverride = false;
        var invalidFault = false;
        for (var t = 1; t <= 2200; t++)
        {
            w.Step(1, t, 15.5, "clear", 24, obs, cars);
            foreach (var e in w.Events)
            {
                kinds.Add(e.Kind);
                invalidFault |= e.Kind == "breakdown" && e.TargetId != 3;
            }
            rainOverride |= w.WeatherOverride == "rain";
        }
        Check(!invalidFault, "spontaneous breakdowns require an active trip with its owner at the wheel");
        Check(new[] { "breakdown", "emergency", "gathering", "train" }.All(kinds.Contains),
            "normal seeded controls generate vehicle breakdown, emergency, gatherings and elapsed-cycle trains without Broken input");
        Check(!rainOverride && !kinds.Contains("rain"), "random incidents cannot change the weather");
        Check(w.InspectVehicle(0).Sections.Any(s => s.Title == "Needs") &&
            w.InspectVehicle(0).Sections.Any(s => s.Title == "Live choices") &&
            w.InspectVehicle(0).Sections.Any(s => s.Title == "Memory"), "vehicle report composes the complete owner cognition");
        var restored = new IntelligenceWorld(1946, 24, 4);
        restored.ImportMemory(w.ExportMemory());
        Check(Durable(restored) == Durable(w), "mature event retirement keeps information persistence consistent");
        Console.WriteLine("PASS · normal-seed organic events · " + string.Join(", ", kinds.Order()));
    }
}
