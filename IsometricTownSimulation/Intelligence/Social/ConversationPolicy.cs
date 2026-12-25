using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Intelligence.Perception;

namespace IsometricTownSimulation.Intelligence.Social;

/// <summary>
/// Checks when nearby residents can talk and samples each side of a social invitation in order.
/// </summary>
internal static class ConversationPolicy
{
    internal const double Range = 3;
    internal const double RetryDelay = 6;

    /// <summary>Checks whether a resident should actively seek a conversation.</summary>
    /// <param name="resident">Current physical state of the potential initiator.</param>
    /// <param name="socialNeed">Unmet need for contact, from zero to one.</param>
    /// <param name="sociability">Town setting that disables new approaches at zero.</param>
    /// <returns>True for a stationary outdoor pedestrian with enough social need while approaches are enabled.</returns>
    internal static bool ShouldInitiate(in AgentSample resident, double socialNeed, double sociability) =>
        !resident.Inside && !resident.Moving && resident.VehicleId is null && socialNeed >= .35 && sociability != 0;

    /// <summary>Checks physical proximity. A passing walker may receive an invitation.</summary>
    /// <param name="a">Physical observation of the initiator.</param>
    /// <param name="b">Physical observation of the potential recipient.</param>
    /// <returns>True if both are active pedestrians outdoors within three world units of each other.</returns>
    internal static bool CanMeet(in AgentSample a, in AgentSample b)
    {
        if (!a.Active || !b.Active || a.Inside || b.Inside || a.VehicleId is not null || b.VehicleId is not null)
            return false;
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dz * dz) <= Range;
    }

    /// <summary>Checks a resident's existing conversation, goal commitment and cooldown with this neighbor.</summary>
    /// <param name="partner">Current conversation partner's ID, if any.</param>
    /// <param name="hasGoal">Whether the resident has a goal to protect.</param>
    /// <param name="commitmentUntil">Elapsed simulation time in seconds when the goal can be reconsidered.</param>
    /// <param name="cooldownUntil">Elapsed simulation time in seconds when this neighbor can be approached again.</param>
    /// <param name="now">Current elapsed simulation time in seconds.</param>
    /// <returns>True if there is no conflicting conversation, protected goal or cooldown.</returns>
    internal static bool IsAvailable(int? partner, bool hasGoal, double commitmentUntil, double cooldownUntil, double now) =>
        partner is null && (!hasGoal || now >= commitmentUntil) && now >= cooldownUntil;

    /// <summary>Scores one side of an invitation using the resident's trust in the other person.</summary>
    /// <param name="personality">Traits of the resident considering the encounter.</param>
    /// <param name="needs">Social need and fatigue at the time of the invitation.</param>
    /// <param name="emotion">Emotional state used to account for stress.</param>
    /// <param name="relationship">Resident's view of the neighbor, or <see langword="null"/> to use initial trust of 0.1.</param>
    /// <param name="sociability">Town multiplier for willingness to converse.</param>
    /// <returns>Probability that this resident will participate.</returns>
    internal static double Acceptance(Personality personality, in NeedState needs, in EmotionState emotion,
        Relationship? relationship, double sociability) =>
        DecisionPolicy.SocialAcceptanceCore(personality, in needs, in emotion, relationship?.Trust ?? .1, sociability);

    /// <summary>Only a spoken invitation uses a draw from the recipient's random stream.</summary>
    /// <param name="initiator">Initiating resident's random stream.</param>
    /// <param name="willingness">Probability of offering the greeting.</param>
    /// <param name="recipient">Other resident's random stream.</param>
    /// <param name="acceptance">Probability of accepting an offered greeting.</param>
    /// <param name="initiatorDraw">Receives the draw tested against willingness.</param>
    /// <param name="recipientDraw">Receives the response draw, or <see langword="null"/> if the initiator hesitated.</param>
    /// <returns>Whether the initiator hesitated, the recipient declined or both agreed.</returns>
    internal static InvitationOutcome Sample(SeededRandom initiator, double willingness,
        SeededRandom recipient, double acceptance, out double initiatorDraw, out double? recipientDraw)
    {
        initiatorDraw = initiator.Next();
        recipientDraw = null;
        if (initiatorDraw > willingness) return InvitationOutcome.Hesitated;
        recipientDraw = recipient.Next();
        return recipientDraw > acceptance ? InvitationOutcome.Declined : InvitationOutcome.Accepted;
    }
}
