using System.Collections.Generic;
using System.Linq;

internal readonly record struct GoalQueuePolicy(bool QueueOnly, string Focus, bool QueueFirst, bool ResumeAfterQueue, bool MasteryMode=false)
{
    internal bool UsesQueue => QueueOnly || (!MasteryMode && Focus=="All skills");
    internal bool AutomaticBeforeQueue => !QueueOnly && !QueueFirst;
    internal bool AutomaticAfterQueue => !QueueOnly && QueueFirst;
    internal bool MayPrepareQueuedUnlock => QueueOnly || QueueFirst;

    internal bool WaitsWhenEmpty(bool hasSavedGoals)
        => QueueOnly || (UsesQueue && hasSavedGoals && !ResumeAfterQueue);

    internal string UpkeepFocus(bool tendDuringFocus, string queuedSkill)
        => QueueOnly ? queuedSkill : tendDuringFocus ? "All skills" : Focus;

    internal IEnumerable<GoalWorkspace.Entry> Candidates(IEnumerable<GoalWorkspace.Entry> pending)
    {
        if(!UsesQueue) return Enumerable.Empty<GoalWorkspace.Entry>();
        return QueueOnly ? pending.Take(1) : pending;
    }

    internal GoalWorkspace.Entry Current(IEnumerable<GoalWorkspace.Entry> pending, string activeId)
    {
        if(!UsesQueue) return null;
        if(QueueOnly) return pending.FirstOrDefault();
        return pending.FirstOrDefault(entry=>entry.Id==activeId) ?? pending.FirstOrDefault();
    }
}
