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
    internal static bool ShouldInitiate(in AgentSample resident, double socialNeed, double sociability) =>
        !resident.Inside && !resident.Moving && resident.VehicleId is null && socialNeed >= .35 && sociability != 0;

    /// <summary>Checks physical proximity. A passing walker may receive an invitation.</summary>
    internal static bool CanMeet(in AgentSample a, in AgentSample b)
    {
        if (!a.Active || !b.Active || a.Inside || b.Inside || a.VehicleId is not null || b.VehicleId is not null)
            return false;
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dz * dz) <= Range;
    }

    /// <summary>Checks a resident's existing conversation, goal commitment and cooldown with this neighbor.</summary>
    internal static bool IsAvailable(int? partner, bool hasGoal, double commitmentUntil, double cooldownUntil, double now) =>
        partner is null && (!hasGoal || now >= commitmentUntil) && now >= cooldownUntil;

    /// <summary>Scores one side of an invitation using the resident's trust in the other person.</summary>
    internal static double Acceptance(Personality personality, in NeedState needs, in EmotionState emotion,
        Relationship? relationship, double sociability) =>
        DecisionPolicy.SocialAcceptanceCore(personality, in needs, in emotion, relationship?.Trust ?? .1, sociability);

    /// <summary>Only a spoken invitation uses a draw from the recipient's random stream.</summary>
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
