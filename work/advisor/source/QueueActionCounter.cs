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

    QueueActionCounter(object component)
    {
        var signal=events.Select(name=>component.GetType().GetEvent(name)).FirstOrDefault(e=>e!=null);
        if(signal==null)return;
        var parameters=signal.EventHandlerType.GetMethod("Invoke").GetParameters()
            .Select(p=>Expression.Parameter(p.ParameterType)).ToArray();
        if(parameters.Length!=2)return;
        var count=new Action<object>(Count);
        var handler=Expression.Lambda(signal.EventHandlerType,
            Expression.Invoke(Expression.Constant(count),Expression.Convert(parameters[1],typeof(object))),parameters).Compile();
        signal.AddEventHandler(component,handler);
        Supported=true;
    }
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
        return new ActionStep(step.Name,step.CanStart,()=>{
            owned=step;key=id;
            step.Start();
        },step.IsRunning,()=>{
            step.Stop();
            if(!step.IsRunning() && key==id){owned=null;key=null;}
        },step.CanContinue) {
            SourceId=step.SourceId,SourceSkill=step.SourceSkill,SecondsPerItem=step.SecondsPerItem,Outputs=step.Outputs,
            NeedsFood=step.NeedsFood,FoodTarget=step.FoodTarget,HasFood=step.HasFood
        };
    }
}
