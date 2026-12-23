using System.Text.Json.Serialization;

namespace IsometricTownSimulation.Intelligence.DecisionMaking;

/// <summary>
/// Preserves both thresholds and draws for a mutually accepted invitation. The initiator's
/// decision ID links both perspectives, even after the conversation has finished.
/// </summary>
public sealed record SocialDecisionEvidence(long InteractionId, [property: JsonRequired] int PartnerId,
    string PartnerName, [property: JsonRequired] bool IsInitiator, double Willingness, double Acceptance,
    [property: JsonRequired] double InitiatorDraw, [property: JsonRequired] double RecipientDraw);
