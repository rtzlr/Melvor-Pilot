@{
    Sources = @(
        'Advisor.cs', 'OfflinePlanner.cs', 'PilotControls.cs', 'PreferencesView.cs',
        'Save.cs', 'SkillMilestones.cs', 'WorkspaceView.cs', 'WorkspaceQueueControls.cs', 'PilotUpdates.cs', 'UpdateView.cs'
    )
    Tests = @('DashboardTest.cs', 'UpdateTest.cs')
    Assets = @('catalog.tsv', 'goal-catalog.tsv', 'milestones.tsv', 'CHANGELOG.txt', 'MelvorPilot.ico')
}
