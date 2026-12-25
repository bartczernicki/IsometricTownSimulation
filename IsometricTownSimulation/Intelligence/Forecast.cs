using System.Globalization;
using IsometricTownSimulation.Housing;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Transportation.Commuting;
using static IsometricTownSimulation.TownSimulation;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Projects one successful commitment and scores the next voluntary choice. The projection
    /// holds knowledge, weather and other residents' reservations fixed. It never calls
    /// <see cref="Decide"/>, samples a duration, reserves a place or records a decision.
    /// </summary>
    /// <param name="m">Resident whose needs, position and schedule are projected.</param>
    /// <param name="current">Pending decision and progress, or <see langword="null"/> if there is no active plan.</param>
    /// <returns>Candidates ranked by projected probability, or an explanation of why an estimate is unavailable.</returns>
    private DecisionForecast Forecast(Mind m, DecisionRecord? current)
    {
        var id = m.Identity.Id;
        var obligation = ScheduledAfter(hour);
        DecisionForecast Unavailable(string reason) => new([], reason, obligation, current?.DecisionId);
        if (current is null || ObservationOf(id) is not { Active: true } observed)
            return Unavailable("Waiting for a current plan.");
        if (Inspecting?.Invoke(id) == true || m.Stage == "Await repair")
            return Unavailable("The journey is on hold until the vehicle is ready.");
        if (m.Stage is "Await fresh observation" or "Await vehicle observation")
            return Unavailable("Waiting for a travel time estimate.");

        var position = observed;
        var needs = m.Needs;
        var elapsed = now;
        var atHour = hour;
        var rain = EffectiveRain;
        var receivedItem = false;
        var ateCarriedFood = false;
        var explanation = "Estimates after this activity, if free to choose.";
        if (m.Partner is not null)
        {
            Advance(m.CommitmentUntil - now, m.Intent);
            needs = NeedDynamics.AfterConversation(in needs);
            explanation = "Estimates after the conversation, if free to choose.";
        }
        else if (m.OnDuty)
        {
            // Controller intents can be renewed every tick. Only a known schedule window
            // provides an estimate of when the resident might be free again.
            if (!ClockAdvances || current.Trigger.EndHour is not { } end)
                return Unavailable("The finish time of this assignment is still unknown.");
            var duration = (end - hour + 24) % 24 / TownHoursPerSecond;
            // A returning commute carries the original shift hours, which have already ended.
            if (m.Decisions.DutyOwner is Commute { Phase: CommutePhase.Returning })
                duration = current.Commitment?.TravelSeconds ?? 0;
            if (current.Commitment?.TravelSeconds is { } travel)
            {
                Advance(Math.Min(travel, duration), m.Intent);
                duration = Math.Max(0, duration - travel);
            }
            position = position with { X = m.Intent.DestinationX, Z = m.Intent.DestinationZ, Inside = m.Intent.Inside };
            if (m.Decisions.DutyOwner is Household home)
            {
                // The same home commitment spans supper, sleep and waking. Count the remaining
                // portions of each, even when the householder works a shifted night schedule.
                var leave = Math.Abs(home.FirstLeave % 24 - end) < .001 ? home.FirstLeave : home.Leave;
                var wake = Math.Clamp((leave - home.Rise) / TownHoursPerSecond, 0, duration);
                var sleep = Math.Clamp((home.Rise - home.Bed) / TownHoursPerSecond, 0, duration - wake);
                position = position with { Inside = true };
                Advance(duration - sleep - wake, m.Intent with { Inside = true, Gesture = "relaxing" });
                Advance(sleep, m.Intent with { Inside = true, Gesture = "sleeping" });
                Advance(wake, m.Intent with { Inside = true, Gesture = "waking" });
            }
            else Advance(duration, m.Intent);
            obligation = m.Decisions.DutyOwner is Commute { Phase: CommutePhase.Outbound or CommutePhase.Working }
                ? $"Return home at {Clock(end)}" : ScheduledAfter(atHour);
            explanation = "Estimates when the scheduled plan ends, if free to choose.";
        }
        else if (m.Goal is { } goal)
        {
            if (goal.Id is "catch" or "hopscotch" && m.Playmate is null)
                return Unavailable("The game needs a playmate first.");
            if (goal.Activity == "assist" && !m.HasTools)
                return Unavailable("The resident needs to collect tools first.");
            if (m.Stage != "Perform" && m.Intent.Travelling)
            {
                if (current.Commitment?.TravelSeconds is not { } travel || !double.IsFinite(travel))
                    return Unavailable("Waiting for a travel time estimate.");
                position = position with { Inside = false };
                Advance(travel, m.Intent);
            }
            var (x, z) = Destination(m, goal, 1);
            position = position with { X = x, Z = z, Inside = goal.Indoor };
            var gesture = m.SlotGesture ?? (m.Slot is null ? null : SlotActivity(m, goal, elapsed, needs.Hunger));
            var duration = m.Stage == "Perform" ? m.PerformUntil - now :
                ActivityDuration.Estimate(goal.Duration, m.Identity.Personality.Patience, gesture);
            Advance(duration, m.Intent);
            if (!Available(goal))
                return Unavailable("This stop may be unavailable before the plan finishes.");
            needs = NeedDynamics.Apply(in needs, CompletionEffects(goal, gesture, m.Intent.Gesture));
            receivedItem = ItemReceived(goal.Id).Length > 0;
            ateCarriedFood = gesture == "eating" && goal.Id != "cafe";
            if (goal.Activity == "eat" || gesture == "eating")
                explanation = "Estimates after eating, if free to choose.";
        }
        else return Unavailable("Waiting for a destination.");

        var evaluation = new ActivityEvaluation(m.Identity.Personality, needs, m.Schedule, m.Memory,
            atHour, sociability, rain, expanded, elapsed, receivedItem || !ateCarriedFood && m.CarryUntil > elapsed);
        var hasTools = m.HasTools || expanded && m.Goal?.Id == "hardware";
        var canGetTools = hasTools || Available(byAffordance["hardware"]);
        var scores = activitySelection.ScoreBuffer(m.Memory.Discovered.Count);
        var count = 0;
        foreach (var key in m.Memory.Discovered.Ordered)
        {
            if (!byAffordance.TryGetValue(key, out var site) || !Available(site) ||
                !Compatible(m, site, canGetTools) || site.EventId is not null && site.EventId == m.Goal?.EventId)
                continue;
            var distance = Distance(position.X, position.Z, site.X, site.Z);
            if (!Feasible(m, site, distance, atHour) || !CanJoinResponse(site, position, elapsed, atHour, hasTools)) continue;
            scores[count++] = evaluation.Estimate(site, distance, m.Preferences.GetValueOrDefault(site.Activity),
                CalendarTravel(m, distance));
        }
        if (count == 0) return Unavailable("No known destinations are expected to be available then.");
        var choices = activitySelection.AssignProbabilities(scores[..count], ActivitySelection.Temperature(randomness));
        var ranked = choices.OrderByDescending(c => c.Probability)
            .Select(c => new ForecastCandidate(c.AffordanceId, byAffordance[c.AffordanceId].Name, c.Activity, c.Probability))
            .ToArray();
        return new(ranked, explanation, obligation, current.DecisionId);

        string? ScheduledAfter(double fromHour) =>
            ClockAdvances && NextObligation?.Invoke(id, fromHour) is { } next
                ? $"{next.Name} at {Clock(fromHour + next.InSeconds * TownHoursPerSecond)}" : null;

        static string Clock(double h) => TimeOnly.MinValue.AddMinutes(Math.Round(h * 60))
            .ToString("h:mm tt", CultureInfo.InvariantCulture);

        bool Available(SemanticAffordance a) =>
            AvailableAt(a, atHour, elapsed, rain, a.EventId is null ? null : FindIncident(a.EventId));

        void Advance(double seconds, AgentIntent intent)
        {
            if (seconds <= 0) return;
            var working = m.Schedule.Any(s => s.AppliesTo("work", atHour));
            needs = NeedDynamics.Advance(in needs, m.Identity.Personality, in position, intent,
                m.OnDuty, working, seconds, 0, rain);
            elapsed += seconds;
            if (ClockAdvances) atHour = (atHour + seconds * TownHoursPerSecond) % 24;
        }
    }
}
