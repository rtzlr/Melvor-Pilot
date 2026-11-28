using Godot;

internal static class AutomationClock
{
    internal static Timer Create() => new() {
        Name="SkillAdvisorTimer", WaitTime=0.1, Autostart=true, ProcessMode=Node.ProcessModeEnum.Always
    };
}
