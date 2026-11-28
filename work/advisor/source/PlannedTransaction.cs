using System;

internal sealed class PlannedTransaction : IDisposable
{
    [ThreadStatic] static PlannedTransaction active;
    readonly PlannedTransaction previous;
    Func<string> execute;

    internal PlannedTransaction()
    {
        previous=active;
        active=this;
    }

    internal static string Propose(string text,Func<string> execute,bool commit)
    {
        if(commit) return execute();
        if(active!=null) active.execute=execute;
        return text;
    }

    internal string Execute()=>execute?.Invoke();
    internal string Select(string label,bool commit)
        => execute==null?label:Propose(label,execute,commit);
    internal bool HasAction=>execute!=null;
    public void Dispose()=>active=previous;
}
