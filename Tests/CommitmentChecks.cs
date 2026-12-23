using IsometricTownSimulation.Intelligence.DecisionMaking;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal static void CheckCommitments()
    {
        var world = TraceWorld("diner");
        var m = world.minds[0];
        m.Needs = m.Needs with { Hunger = .70 };
        world.ObserveTrace(1);
        var lunch = world.GetCurrentDecision(0)!;
        RequireDecision(lunch is { Priority: DecisionPriority.Important, Activity: "eat",
            DecisionType: DecisionType.ProbabilisticChoice, Commitment.TravelSeconds: > 20 },
            "A needed meal protects the walk, even on a probabilistic draw");
        m.Memory.Discovered.Add("clock");
        m.Preferences["explore"] = 1;
        for (var t = 2; t <= 40; t++) world.ObserveTrace(t, 101 - t, 100);
        RequireDecision(world.GetCurrentDecision(0)?.DecisionId == lunch.DecisionId &&
            !world.CanAttend(0) && world.CanAttend(0, mandatory: true) &&
            !world.CanGoHome(0, false, deadline: false) && world.CanGoHome(0, false, deadline: true),
            "Progress beyond the minimum blocks optional recruitment but permits a deadline");
        var observed = world.ObservationOf(0)!.Value;
        var changed = m.LastProgress;
        _ = world.InspectGraph(0);
        RequireDecision(m.LastProgress == changed && world.MakingProgress(m, observed),
            "Inspection observes progress without extending the deadline");
        m.NextThink = 90;
        world.ObserveTrace(61, observed.X, observed.Z);
        RequireDecision(!world.MakingProgress(m, observed), "Twenty minutes without progress permits review");
        world.ImportMemory(world.ExportMemory());
        RequireDecision(world.GetCurrentDecision(0)?.Priority == DecisionPriority.Important,
            "The original importance survives a reload");

        var casual = TraceWorld("clock");
        casual.ObserveTrace(1);
        casual.ObserveTrace(31);
        RequireDecision(casual.GetCurrentDecision(0)?.Priority == DecisionPriority.Flexible && casual.CanAttend(0),
            "An ordinary outing can yield after the initial commitment");

        var needs = m.Needs with { Hunger = .67, Fatigue = .70 };
        RequireDecision(CommitmentPolicy.Classify(DecisionType.ProbabilisticChoice, "rest", "bed-0", needs) == DecisionPriority.Important &&
            CommitmentPolicy.Classify(DecisionType.ProbabilisticChoice, "eat", "diner", needs) == DecisionPriority.Flexible &&
            CommitmentPolicy.Classify(DecisionType.ScheduledObligation, "pupil", "school", needs) == DecisionPriority.Important,
            "A necessary rest, a casual snack and a school journey use their own priority");
        CheckFriendResponse();
        CheckUrgentMeal();
        CheckTravelDeadlines();
        Console.WriteLine("PASS · priorities, travel progress, deadlines, friend eligibility and persistence");
    }

    private static void CheckUrgentMeal()
    {
        var world = new IntelligenceWorld(capacity: 1, vehicleCapacity: 0, expanded: true);
        var m = world.minds[0];
        m.NextThink = 100;
        var diner = world.Site("diner");
        world.Step(0, 1, 12, "clear", 1, [new(0, diner.X + 4, diner.Z, true, false, false, null, "walking")], []);
        RequireDecision(world.RequestActivity(0, "clock", true), "The resident accepts an errand");
        var prior = world.GetCurrentDecision(0)!;
        var observation = world.ObservationOf(0)!.Value;
        m.Needs = m.Needs with { Hunger = .89 };
        RequireDecision(!world.TryNearbyRelief(m, observation), "A visible diner cannot displace an accepted errand");
        m.Needs = m.Needs with { Hunger = .9 };
        RequireDecision(world.TryNearbyRelief(m, observation) &&
            world.GetCurrentDecision(0) is { Priority: DecisionPriority.Important, Trigger.Rule: "Visible food store" } meal &&
            meal.InterruptedDecisionId == prior.DecisionId, "An urgent need can displace the errand");
    }

    private static void CheckFriendResponse()
    {
        // Vehicle zero belongs to resident one. A stranger's stalled vehicle is not an
        // excuse to abandon an appointment, even if the volunteer carries tools.
        var world = new IntelligenceWorld(capacity: 3, vehicleCapacity: 1, expanded: true);
        world.Configure("eventFrequency", 0);
        var m = world.minds[2];
        foreach (var other in world.minds) other.NextThink = 100;
        var people = world.Residents.Select(r => new AgentObservation(r.Id, 5, 4, true, false, false, null, "standing")).ToArray();
        VehicleObservation[] cars = [new(0, 1, 5, 4, 0, true, true, true, "stalled")];
        world.Step(0, 1, 12, "clear", 3, people, cars);
        var call = world.Events.Single(e => e.Kind == "breakdown");
        world.knowledge.Witness(m.Memory, call, 1);
        RequireDecision(world.RequestActivity(2, "fountain", true), "Volunteer has an accepted appointment");
        var original = world.GetCurrentDecision(2)!;
        m.HasTools = true;
        m.Relationships[0] = new(0, .6, .5, 3, 1);
        var o = world.ObservationOf(2)!.Value;
        RequireDecision(!world.TryEmergency(m, o), "Vehicle ID is not a resident ID");
        m.Relationships[1] = new(1, .6, .5, 2, 1);
        m.HasTools = false;
        RequireDecision(!world.TryEmergency(m, o), "Friendship cannot supply missing tools");
        m.HasTools = true;
        RequireDecision(world.TryEmergency(m, o) &&
            world.GetCurrentDecision(2) is { Priority: DecisionPriority.Critical, Trigger.Rule: "Helping a friend" } response &&
            response.Trigger.EventId == call.Id && response.InterruptedDecisionId == original.DecisionId &&
            !world.CanGoHome(2, false), "An eligible friend's incident outranks a commitment and retains its link");
    }

    private static void CheckTravelDeadlines()
    {
        var town = TownSimulation.CreateGame(1946);
        var world = town.Brain;
        var m = world.minds[17];
        var diner = world.Site("diner");
        RequireDecision(!world.Feasible(m, diner, 35, diner.Closes - .01) &&
            !world.Feasible(m, diner, 500, 12), "Don't start a trip that cannot fit before closing or the hard limit");
        var travel = world.CalendarTravel(m, 100);
        ActivityScore Score(double hunger, double minutes) =>
            new ActivityEvaluation(m.Identity.Personality, m.Needs with { Hunger = hunger }, m.Schedule,
                m.Memory, 12, 1, false, true, 0, false).Estimate(diner, 100, 0, minutes);
        var casual = Score(.4, 0);
        var longer = Score(.4, 35);
        RequireDecision(travel > 25 && Score(.4, 25) == casual &&
            Math.Abs(casual.Utility - longer.Utility - .30) < 1e-9 &&
            Math.Abs(casual.Breakdown.TravelCost - longer.Breakdown.TravelCost - .30) < 1e-9 &&
            Score(.8, 35) == Score(.8, 0), "Only a long optional trip adds calendar time to the recorded travel cost");
        town.Configure("dayCycle", false);
        RequireDecision(world.CalendarTravel(m, 100) == 0 && world.Feasible(m, diner, 35, diner.Closes - .01),
            "The held clock removes the time penalty and does not count down until closing");
    }
}
