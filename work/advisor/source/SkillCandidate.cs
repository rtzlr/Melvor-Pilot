internal sealed record SkillCandidate(string Skill, int Level, string ActionName, double EstimatedSeconds, GoalRunner.Goal Goal)
{
    internal string Detail { get; init; }
    internal bool NeedsSupplies { get; init; }
    internal bool OpensSkill { get; init; }
    internal double ExactCycles { get; init; }
    internal double XpMultiplier { get; init; }
    internal double SupplySeconds { get; init; }
    internal double MaxTrackingShare { get; init; }
    internal double CurrentPreservation { get; init; }
    internal bool MaterialGoal { get; init; }
}
