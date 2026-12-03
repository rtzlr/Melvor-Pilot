using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

internal sealed class QueueActionCounter
{
    static readonly ConditionalWeakTable<object,QueueActionCounter> counters=new();
    static readonly string[] events={
        "TreeCut","RockMined","RecipeFished","AnimalTrapped","PotionBrewed","RecipeCreated",
        "ConstellationStudied","CourseCompleted","ThievingActionPerformed"
    };
    readonly Dictionary<string,long> values=new();
    ActionStep owned;
    string key;
    long stopSequence;

    QueueActionCounter(object component)
    {
        var signal=events.Select(name=>component.GetType().GetEvent(name)).FirstOrDefault(e=>e!=null);
        if(signal==null)return;
        Supported=Subscribe(component,signal,Count);
        if(Supported) Subscribe(component,component.GetType().GetEvent("Stopped"),_=>{
            stopSequence++;
            Clear();
        });
    }
    static bool Subscribe(object component,System.Reflection.EventInfo signal,Action<object> receive)
    {
        if(signal==null)return false;
        var parameters=signal.EventHandlerType.GetMethod("Invoke").GetParameters()
            .Select(p=>Expression.Parameter(p.ParameterType)).ToArray();
        Expression payload=parameters.Length==2?Expression.Convert(parameters[1],typeof(object)):Expression.Constant(null,typeof(object));
        var handler=Expression.Lambda(signal.EventHandlerType,Expression.Invoke(Expression.Constant(receive),payload),parameters).Compile();
        signal.AddEventHandler(component,handler);
        return true;
    }

    void Clear() { owned=null;key=null; }
    bool Supported {get;}
    internal static QueueActionCounter For(object component)
    {
        var counter=counters.GetValue(component,c=>new(c));
        return counter.Supported?counter:null;
    }

    internal long Value(string id)=>values.GetValueOrDefault(id);

    void Count(object args)
    {
        if(owned?.IsRunning()!=true || key==null)return;
        if(args?.GetType().GetProperty("WasSuccessful")?.GetValue(args) is false)return;
        values[key]=Value(key)+1;
    }

    internal ActionStep Track(ActionStep step,string id)
    {
        long observedStop=stopSequence;
        return new ActionStep(step.Name,step.CanStart,()=>{
            observedStop=stopSequence;
            owned=step;key=id;
            step.Start();
        },step.IsRunning,()=>{
            step.Stop();
            if(!step.IsRunning() && key==id)Clear();
        },step.CanContinue) {
            SourceId=step.SourceId,StableId=step.StableId,SourceSkill=step.SourceSkill,SecondsPerItem=step.SecondsPerItem,Outputs=step.Outputs,
            NeedsFood=step.NeedsFood,FoodTarget=step.FoodTarget,HasFood=step.HasFood,DoublingChance=step.DoublingChance,StopVersion=step.StopVersion,WatchDrops=step.WatchDrops,
            Release=()=>{if(key==id)Clear();step.Release?.Invoke();},
            StoppedAndRestarted=()=>step.StoppedAndRestarted?.Invoke()==true || stopSequence!=observedStop && step.IsRunning()
        };
    }
}
