using IsometricTownSimulation.Intelligence.DecisionMaking;
using IsometricTownSimulation.Intelligence.Memory;
using IsometricTownSimulation.Intelligence.Motivation;
using IsometricTownSimulation.Layouts;

namespace IsometricTownSimulation.Intelligence;

public sealed partial class IntelligenceWorld
{
    /// <summary>
    /// Holds the state <see cref="IntelligenceWorld"/> uses to make decisions for one resident
    /// and track their progress toward a goal.
    /// </summary>
    /// <remarks>
    /// Each mind holds the resident's identity and seeded random stream, along with their needs,
    /// emotions, schedule, preferences, relationships, memories, and knowledge of the town.
    /// It tracks the current goal, plan step, and commitment timing. The world uses physical
    /// observations to advance the plan and updates <see cref="Intent"/> to guide the resident's actions.
    /// </remarks>
    private sealed class Mind
    {
        /// <summary>Links a resident's decision history, memory, and reservation checks to one identity.</summary>
        /// <param name="identity">Resident whose ID determines ownership of decisions and activity slots.</param>
        /// <param name="random">Independent random stream for this resident's choices.</param>
        public Mind(ResidentIdentity identity, SeededRandom random)
        {
            Identity = identity;
            Random = random;
            OwnsSlot = slot => slot.ResidentId == identity.Id;
            Decisions = new(identity.Id, Memory);
        }

        public ResidentIdentity Identity { get; }
        public SeededRandom Random { get; }
        public DecisionLifecycle Decisions { get; }
        public NeedState Needs = new(.2, .2, .3, .2, .05);
        public EmotionState Emotion = new(.1, .2, .1);
        public Dictionary<string, double> Preferences { get; } = [];
        public List<ScheduleEntry> Schedule { get; } = [];
        public Dictionary<int, Relationship> Relationships { get; } = [];
        public MemoryRetention Memory { get; } = new();
        public Dictionary<int, double> Cooldowns { get; } = [];
        public List<ChoiceEstimate> Choices { get; set; } = [];
        public Predicate<ReservationSlot> OwnsSlot { get; }
        public SemanticAffordance? Goal { get; set; }
        public TownLayout.ActivitySlot? Slot { get; set; }
        public string? SlotGesture { get; set; }
        public List<PlannedAction> Plan { get; set; } = [];
        private List<PlannedAction>? planViewSource;
        private IReadOnlyList<PlannedAction>? planView;
        private string? narrativeStage, narrativeReason;
        private string goalNarrative = "";
        // Multiple intents can share one read-only view while the plan is current.
        // Replacing the list gives the next plan its own view and keeps old intents intact.
        public IReadOnlyList<PlannedAction> PlanView
        {
            get
            {
                if (!ReferenceEquals(planViewSource, Plan))
                {
                    planViewSource = Plan;
                    planView = Plan.AsReadOnly();
                }
                return planView!;
            }
        }
        public string GoalNarrative
        {
            get
            {
                if (narrativeStage != Stage || narrativeReason != Reason)
                {
                    narrativeStage = Stage;
                    narrativeReason = Reason;
                    goalNarrative = $"{Stage}: {Reason}";
                }
                return goalNarrative;
            }
        }
        public int PlanIndex { get; set; }
        public string Stage { get; set; } = "Idle";
        public double PerformUntil { get; set; }
        public double PerformStarted { get; set; }
        public double CommitmentUntil { get; set; }
        public double NextThink { get; set; }
        public double GoalStarted { get; set; }
        public double LastProgress, LastX, LastZ;
        public string? LastLeg;
        public double? InitialTravel { get; set; }
        public double LastDecay { get; set; }
        public bool HasTools { get; set; }
        public string CarriedItem { get; set; } = "";
        public double CarryUntil { get; set; }
        public bool HasRidden { get; set; }
        public bool RideMoved { get; set; }
        public double RideOriginX { get; set; }
        public double RideOriginZ { get; set; }
        public bool OnDuty, Lunch;
        public int? Playmate { get; set; }
        public int? Partner { get; set; }
        public double GreetingUntil { get; set; }
        // Hesitation delays only outgoing invitations. Pair cooldowns block both directions.
        public double NextInvitationAt { get; set; }
        public string Reason { get; set; } = "Discovering the neighborhood.";
        public AgentIntent? GeneratedIntent { get; set; }
        // An inactive resident's idle intent usually changes only in timestamp.
        // Keep the latest time separately until a caller requests the full record.
        // A new assignment (including a host duty) always ends this reuse.
        public double? InactiveAt { get; set; }
        public AgentIntent Intent
        {
            get;
            set { field = value; InactiveAt = null; }
        } = new("idle", "Awaiting physical observation", 0, 0, false, false, false, null, null, null, "", 0, []);
        public double IntentUntil => InactiveAt ?? Intent.CommitmentUntil;
    }
}
