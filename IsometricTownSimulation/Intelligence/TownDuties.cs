using IsometricTownSimulation.Employment;
using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    internal Func<int, int>? FaultPriority { get; set; }
    internal Func<int, bool>? Inspecting { get; set; }

    // Physical appointments use the usual pedestrian controller. They are transient,
    // like vehicle boarding, and are rebuilt from the clock after a reload.
    internal bool CanAttend(int id, bool scheduled = false)
    {
        var m = minds[id];
        return !(expanded && TownStaff.Roster.ContainsKey(id)) && Inspecting?.Invoke(id) != true &&
            !m.OnDuty && (scheduled || m.Partner is null && m.Slot is null) && m.Goal?.Activity != "assist" &&
            m.Stage != "Acquire" && m.Identity.Role is not ("postal" or "mechanic" or "officer");
    }

    internal bool CanGoHome(int id, bool missedJourney)
    {
        var m = minds[id];
        if (m.OnDuty || m.Goal?.Activity == "assist" || m.Stage == "Acquire") return false;
        if (!missedJourney) return m.Playmate is null && m.Partner is null;
        // A chat or game in the afternoon cannot stay booked through a
        // jump to midnight. End both sides before the next reservation.
        if (m.Playmate != null || m.Partner != null)
            NotifyInterrupted(id, "Said goodnight and went home.");
        return true;
    }

    internal void SetClockWhilePaused(double h, string sky)
    {
        hour = h;
        SetWeather(sky);
        UpdateAvailability();
        // A weather or clock edit can close a patio or a game before the next
        // step. Release those reservations without advancing needs or motion.
        foreach (var m in minds)
            if (m.Goal is { Available: false } goal && !m.OnDuty)
                LeaveUnavailableGoal(m, goal.Id, ObservationOf(m.Identity.Id));
    }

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

    internal void Assign(int id, AgentIntent intent)
    {
        var m = minds[id];
        if (!m.OnDuty)
        {
            Interrupt(m, intent.Narrative, false);
            m.OnDuty = true;
        }
        m.GeneratedIntent = null;
        m.Intent = intent;
        m.Reason = intent.Narrative;
    }

    internal void RecallSaturday(int id, string text, NeedDelta benefit, int? companion = null)
    {
        var mind = minds[id];
        Satisfy(mind, benefit);
        mind.Memory.Remember(now, "saturday", text, companion, null, .73);
    }

    internal void ReleaseDuty(int id)
    {
        var m = minds[id];
        if (!m.OnDuty) return;
        EndRecess(id);
        m.OnDuty = false;
        m.Reason = "Finished a stop and deciding where to go next.";
        m.Intent = Idle(m, ObservationOf(id));
        m.NextThink = now;
    }

    internal void CompleteGarageRepair(TownEvent incident, int owner, int mechanic)
    {
        if (incident.Resolved) return;
        Resolve(incident, $"Assistance completed by {minds[mechanic].Identity.Name} at Miller’s Service Station.");
        minds[mechanic].Memory.Remember(now, "activity", "Completed assist at the garage after a tow.", owner, incident.Id, .85);
        minds[owner].Memory.Remember(now, "help", "Collected my repaired car from Miller’s.", mechanic, incident.Id, .9);
        UpdateRelationship(minds[owner], minds[mechanic], .2);
    }

    internal string? CurrentGoal(int id) => minds[id].Goal?.Id;
    internal bool Meal(int id, string place, bool dinner)
    {
        if (!CanAttend(id) || !RequestActivity(id, place, true)) return false;
        var m = minds[id];
        m.Lunch = true;
        m.Reason = dinner ? "Going for dinner at Zofia’s Diner." : "Taking a lunch break at Zofia’s Diner.";
        return true;
    }
}
