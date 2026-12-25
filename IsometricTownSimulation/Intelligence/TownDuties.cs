using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal Func<int, int>? FaultPriority { get; set; }
    internal Func<int, bool>? Inspecting { get; set; }

    private bool CanYield(Mind m, bool deadline = false) => CommitmentPolicy.CanYield(m.Decisions.Priority,
        m.Goal is null || now >= m.CommitmentUntil, deadline);

    /// <summary>
    /// Checks whether a controller can book the resident before reserving a place.
    /// A mandatory shift can take priority over a leisure commitment.
    /// </summary>
    /// <param name="id">ID of the prospective participant.</param>
    /// <param name="scheduled">Whether an appointment can override the usual partner and reserved-slot checks.</param>
    /// <param name="mandatory">Whether a deadline can displace a noncritical commitment.</param>
    /// <returns>True if the resident can accept the assignment under these conditions.</returns>
    internal bool CanAttend(int id, bool scheduled = false, bool mandatory = false)
    {
        var m = minds[id];
        return !(expanded && TownStaff.Roster.ContainsKey(id)) && Inspecting?.Invoke(id) != true &&
            !m.OnDuty && CanYield(m, mandatory) && (scheduled || m.Partner is null && m.Slot is not { Viewing: false }) &&
            m.Goal?.Activity != "assist" &&
            m.Stage != "Acquire" && m.Identity.Role is not ("postal" or "mechanic" or "officer");
    }

    /// <summary>
    /// Checks whether the resident can leave for home. If a clock change skipped
    /// the journey, an eligible resident also ends any shared chat or game.
    /// </summary>
    /// <param name="id">ID of the resident considering the trip home.</param>
    /// <param name="missedJourney">Whether a clock change skipped the journey and permits ending shared activities.</param>
    /// <param name="deadline">Whether departure can override a noncritical commitment.</param>
    /// <returns>True if the resident can return home now.</returns>
    internal bool CanGoHome(int id, bool missedJourney, bool deadline = true)
    {
        var m = minds[id];
        if (m.OnDuty || m.Goal?.Activity == "assist" || m.Stage == "Acquire" || !CanYield(m, deadline || missedJourney)) return false;
        if (!missedJourney) return m.Playmate is null && m.Partner is null;
        if (m.Playmate != null || m.Partner != null)
            NotifyInterrupted(id, "Said goodnight and went home.");
        return true;
    }

    /// <summary>
    /// Rechecks availability after a clock or weather edit and releases reservations
    /// for activities that have closed, without advancing needs or movement.
    /// </summary>
    /// <param name="h">New town time in fractional hours.</param>
    /// <param name="sky">Selected weather used to refresh outdoor availability.</param>
    internal void SetClockWhilePaused(double h, string sky)
    {
        hour = h;
        SetWeather(sky);
        UpdateAvailability();
        foreach (var m in minds)
            if (m.Goal is { Available: false } goal && !m.OnDuty)
                LeaveUnavailableGoal(m, goal.Id, ObservationOf(m.Identity.Id));
    }

    /// <summary>
    /// Records the resident's current outdoor position so their next decision
    /// starts where the duty ended. They can reconsider on the next update.
    /// </summary>
    /// <param name="id">ID of the resident returning to independent decisions.</param>
    /// <param name="x">World X coordinate of the release point.</param>
    /// <param name="z">World Z coordinate of the release point.</param>
    /// <param name="narrative">Explanation of the handoff for the resident's idle state.</param>
    internal void ResumeFromPavement(int id, double x, double z, string narrative)
    {
        var m = minds[id];
        var observation = new AgentSample(id, x, z, true, false, false, null, narrative);
        observations.Set(id, observation);
        m.Reason = narrative;
        m.Intent = Idle(m, observation);
        m.NextThink = now;
    }

    internal bool Assigned(int id) => minds[id].OnDuty;
    internal SemanticAffordance Site(string key) => byAffordance[key];

    /// <summary>
    /// Interrupts the resident's routine when a controller takes charge.
    /// Repeated updates from the same owner refresh the intent without opening
    /// a new decision record.
    /// </summary>
    /// <param name="id">ID of the resident taking the assignment.</param>
    /// <param name="intent">Current movement and activity instructions from the controller.</param>
    /// <param name="owner">Controller instance used to recognize later updates and releases.</param>
    /// <param name="type">Decision category used when the assignment begins.</param>
    /// <param name="trigger">Rule and supporting evidence recorded for a new owner.</param>
    internal void Assign(int id, AgentIntent intent, object owner, DecisionType type, DecisionTrigger trigger)
    {
        var m = minds[id];
        if (!m.OnDuty)
        {
            Interrupt(m, intent.Narrative, false);
            m.OnDuty = true;
        }
        if (!ReferenceEquals(m.Decisions.DutyOwner, owner))
        {
            var destination = intent.AffordanceId is { } key ? byAffordance.GetValueOrDefault(key)?.Name : null;
            m.Decisions.Begin(now, ++decisionSequence, type, intent.Activity, intent.AffordanceId, destination, trigger,
                CommitmentPolicy.Classify(type, intent.Activity, intent.AffordanceId, in m.Needs), owner);
            m.InitialTravel = null;
        }
        m.GeneratedIntent = null;
        m.Intent = intent;
        if (intent.Travelling) m.InitialTravel ??= RemainingTravel(m);
        else m.InitialTravel = null;
        m.Reason = intent.Narrative;
    }

    /// <summary>Applies the benefits of a scheduled activity and records the shared experience.</summary>
    /// <param name="id">ID of the participant.</param>
    /// <param name="text">Description to remember.</param>
    /// <param name="benefit">Changes to the participant's unmet needs.</param>
    /// <param name="companion">ID of an accompanying resident, if any.</param>
    internal void RecallSaturday(int id, string text, NeedDelta benefit, int? companion = null)
    {
        var mind = minds[id];
        Satisfy(mind, benefit);
        mind.Memory.Remember(now, "saturday", text, companion, null, .73);
    }

    /// <summary>Ends the record at a direct handoff without resetting the resident's physical intent.</summary>
    /// <param name="id">ID of the resident assigned to the duty.</param>
    /// <param name="owner">Controller instance that must still own the assignment.</param>
    /// <param name="outcome">Final status of the duty.</param>
    /// <param name="reason">Explanation to retain with the decision.</param>
    internal void EndDutyDecision(int id, object owner, DecisionOutcome outcome, string reason)
    {
        var decisions = minds[id].Decisions;
        if (ReferenceEquals(decisions.DutyOwner, owner)) decisions.End(now, outcome, reason);
    }

    /// <summary>Releases only the assignment owned by this controller, ignoring stale callbacks.</summary>
    /// <param name="id">ID of the resident assigned to the duty.</param>
    /// <param name="owner">Controller instance that must still own the assignment.</param>
    /// <param name="outcome">Final status of the duty.</param>
    /// <param name="reason">Explanation to retain with the decision.</param>
    internal void ReleaseDuty(int id, object owner, DecisionOutcome outcome, string reason)
    {
        if (ReferenceEquals(minds[id].Decisions.DutyOwner, owner)) ReleaseDuty(id, outcome, reason);
    }

    /// <summary>
    /// Interrupts the current duty regardless of its owner. Reserved for town-wide
    /// resets and other unconditional interventions.
    /// </summary>
    /// <param name="id">ID of the resident to release unconditionally.</param>
    internal void ReleaseDuty(int id) => ReleaseDuty(id, DecisionOutcome.Interrupted, "The town released this assignment.");

    /// <summary>
    /// Closes any owned decision, ends recess reservations and makes the resident available for an immediate
    /// decision.
    /// </summary>
    /// <param name="id">ID of the resident assigned to the duty.</param>
    /// <param name="outcome">Final status of the duty.</param>
    /// <param name="reason">Explanation to retain with the decision.</param>
    private void ReleaseDuty(int id, DecisionOutcome outcome, string reason)
    {
        var m = minds[id];
        if (!m.OnDuty) return;
        if (m.Decisions.DutyOwner is not null) m.Decisions.End(now, outcome, reason);
        EndRecess(id);
        m.OnDuty = false;
        m.Reason = "Finished a stop and deciding where to go next.";
        m.Intent = Idle(m, ObservationOf(id));
        m.NextThink = now;
    }

    /// <summary>
    /// Resolves the breakdown and records the repair for both residents, strengthening the owner's trust in
    /// the mechanic.
    /// </summary>
    /// <param name="incident">Breakdown associated with the repaired vehicle.</param>
    /// <param name="owner">Resident ID of the vehicle owner.</param>
    /// <param name="mechanic">Resident ID of the mechanic who performed the repair.</param>
    internal void CompleteGarageRepair(TownEvent incident, int owner, int mechanic)
    {
        if (incident.Resolved) return;
        Resolve(incident, $"Assistance completed by {minds[mechanic].Identity.Name} at Miller’s Service Station.");
        minds[mechanic].Memory.Remember(now, "activity", "Completed assist at the garage after a tow.", owner, incident.Id, .85);
        minds[owner].Memory.Remember(now, "help", "Collected my repaired car from Miller’s.", mechanic, incident.Id, .9);
        UpdateRelationship(minds[owner], minds[mechanic], .2, conversation: false);
    }

    internal string? CurrentGoal(int id) => minds[id].Goal?.Id;

    // A guest who already has a patio reservation can join meal service
    // without another invitation, reservation or recorded decision.
    internal bool JoinMeal(int id)
    {
        var m = minds[id];
        if (m.Goal?.Id != "cafe" || m.OnDuty || m.Slot is null || m.Stage == "Perform") return false;
        m.Lunch = true;
        return true;
    }

    /// <summary>
    /// Invites an available resident to a scheduled diner meal and starts the trip when a seat is available.
    /// </summary>
    /// <param name="id">ID of the invited guest.</param>
    /// <param name="place">Destination key of the dining area.</param>
    /// <param name="dinner">True for evening service, false for lunch.</param>
    /// <returns>True if the guest started a meal plan.</returns>
    internal bool Meal(int id, string place, bool dinner)
    {
        var start = dinner ? 18 : 12;
        if (!CanAttend(id) || !RequestActivity(id, place, false, DecisionType.AssignedActivity,
            new(dinner ? "Dinner invitation" : "Lunch invitation", "The diner invited a nearby guest for the meal.",
                start, start + 1, Eligibility: "The resident was free to attend and a seat was available."))) return false;
        var m = minds[id];
        m.Lunch = true;
        m.Reason = dinner ? "Going for dinner at Zofia’s Diner." : "Taking a lunch break at Zofia’s Diner.";
        return true;
    }
}
