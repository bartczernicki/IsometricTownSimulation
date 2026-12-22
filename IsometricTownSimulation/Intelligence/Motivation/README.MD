# Motivation

`IsometricTownSimulation.Intelligence.Motivation`

Each tick, [NeedDynamics](NeedDynamics.cs) updates a resident's seven needs from their previous intent, current surroundings, work schedule and personality. [EmotionDynamics](EmotionDynamics.cs) then uses the updated needs to adjust mood, arousal and stress. Completing an activity can also satisfy needs and provide immediate relief.

[NeedState](NeedState.cs) and [EmotionState](EmotionState.cs) hold the live values. The public [Needs](../Needs.cs) and [Emotion](../Emotion.cs) records carry those values through the API and saved histories.

## Related folders

- [Perception](../Perception/) — Supplies physical observations.
- [DecisionMaking](../DecisionMaking/) — Uses needs and emotions to score activities and social invitations.
