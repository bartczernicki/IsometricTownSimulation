using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    // Only the physical town can turn a grievance into an incident. Recheck
    // both residents before accepting, so nobody gets called back from a trip.
    private (int A, int B, double Until)? dispute;
    internal Dictionary<int, double> Custody { get; } = [];

    // Give the host one update to validate an argument before either party
    // commits to a new outing. This does not reserve a slot or create a decision.
    private bool AwaitingDispute(int id) =>
        dispute is { } pair && pair.Until >= now && (pair.A == id || pair.B == id);

    /// <summary>
    /// Tests whether a declined invitation damages both relationships and can lead to a dispute for the host
    /// to verify.
    /// </summary>
    /// <param name="a">Resident who offered the greeting and supplies the random draws.</param>
    /// <param name="b">Resident who declined the invitation.</param>
    private void ConsiderGrievance(Mind a, Mind b)
    {
        int first = a.Identity.Id, second = b.Identity.Id;
        if (a.Identity.Appearance?.Category == "child" || b.Identity.Appearance?.Category == "child" ||
            !CanAttend(first) || !CanAttend(second)) return;

        // Most declined greetings are harmless. A heated exchange needs
        // someone under pressure and little goodwill on either side.
        static double Irritation(Mind m) => m.Emotion.Stress + Math.Max(0, -m.Emotion.Valence) +
            .22 * (1 - m.Identity.Personality.Patience) + .18 * (1 - m.Identity.Personality.Agreeableness);
        var temper = Math.Max(Irritation(a), Irritation(b));
        var affinity = Math.Max(a.Relationships.GetValueOrDefault(second)?.Affinity ?? .1,
            b.Relationships.GetValueOrDefault(first)?.Affinity ?? .1);
        if (affinity > .18 || temper < .47 || a.Random.Next() > .45) return;

        Resent(a, b);
        Resent(b, a);
        if (eventFrequency > 0 && cascadeCooldown.GetValueOrDefault("fight") <= now &&
            (dispute == null || dispute.Value.Until < now) &&
            a.Random.Next() < eventFrequency * (affinity < .07 ? .8 : .45))
            dispute = (first, second, now + 1);

        void Resent(Mind who, Mind other)
        {
            UpdateRelationship(who, other, -.09, conversation: false);
            who.Emotion = EmotionDynamics.AfterGrievance(in who.Emotion);
            who.Memory.Remember(now, "grievance", $"Exchanged angry words with {other.Identity.Name}.", other.Identity.Id, null, .72);
        }
    }

    /// <summary>
    /// Consumes a pending dispute and rechecks both participants' availability and proximity.
    /// </summary>
    /// <param name="a">Receives the initiator's resident ID, or -1 on failure.</param>
    /// <param name="b">Receives the other resident's ID, or -1 on failure.</param>
    /// <returns>True if the host can start the fight.</returns>
    internal bool TryTakeFight(out int a, out int b)
    {
        a = b = -1;
        if (dispute is not { } pair) return false;
        dispute = null;
        if (pair.Until < now || eventFrequency <= 0 || EventSummary.Active >= 16 ||
            !Available(pair.A, out var first) || !Available(pair.B, out var second) ||
            Distance(first.X, first.Z, second.X, second.Z) > 3) return false;
        (a, b) = (pair.A, pair.B);
        return true;

        bool Available(int id, out AgentSample o) => observations.TryGetValue(id, out o) &&
            o.Active && !o.Inside && o.VehicleId == null && CanAttend(id) && !Custody.ContainsKey(id);
    }

    /// <summary>
    /// Records the fight for both residents and applies relationship penalties and cooldowns.
    /// </summary>
    /// <param name="a">First participant's resident ID.</param>
    /// <param name="b">Second participant's resident ID.</param>
    internal void CommitFight(int a, int b)
    {
        Record(minds[a], minds[b]);
        Record(minds[b], minds[a]);
        cascadeCooldown["fight"] = now + 120;

        void Record(Mind who, Mind other)
        {
            UpdateRelationship(who, other, -.25, conversation: false);
            who.Cooldowns[other.Identity.Id] = now + 24 / TownSimulation.TownHoursPerSecond;
            who.Memory.Remember(now, "grievance", $"A quarrel with {other.Identity.Name} turned into a fight.", other.Identity.Id, null, .95);
        }
    }

    internal void ClosePoliceEvent(TownEvent e, string resolution)
    {
        if (!e.Resolved) Resolve(e, resolution);
    }
}
