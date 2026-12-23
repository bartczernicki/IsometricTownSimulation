namespace IsometricTownSimulation.Intelligence.Social;

/// <summary>
/// Distinguishes an unavailable encounter, an unspoken invitation, a recipient's refusal
/// and a mutual commitment to talk.
/// </summary>
internal enum InvitationOutcome { Ineligible, Hesitated, Declined, Accepted }
