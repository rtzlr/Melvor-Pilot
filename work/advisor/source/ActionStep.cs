using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Entities.Firemaking;

internal sealed record ActionStep
{
    internal string Name { get; }
    internal Func<bool> CanStart { get; }
    internal Action Start { get; }
    internal Func<bool> IsRunning { get; }
    internal Func<bool> CanContinue { get; }
    internal Func<bool> NeedsFood { get; init; }
    internal Func<int> FoodTarget { get; init; }
    internal Func<bool> HasFood { get; init; }
    internal double SecondsPerItem { get; init; }
    internal string SourceSkill { get; init; }
    internal string SourceId { get; init; }
    internal string StableId { get; init; }
    internal string SupplyKey => "supply:"+(StableId??SourceId??Name);
    internal double DoublingChance { get; init; }
    internal IReadOnlyCollection<Item> Outputs { get; init; }=Array.Empty<Item>();
    internal Action Stop { get; }
    internal Action Release { get; init; }
    internal bool Instant { get; init; }
    internal Func<bool> StoppedAndRestarted { get; init; }
    internal Func<long> StopVersion { get; init; }
    internal Func<string,Action<long>,Action> WatchDrops { get; init; }

    sealed class Lifetime
    {
        internal long Stops;
        internal Lifetime(ActionComponent component) => component.Stopped += (_,__) => Stops++;
    }

    static readonly ConditionalWeakTable<ActionComponent,Lifetime> lifetimes=new();
    internal static Func<string,Action<long>,Action> Drops(ActionComponent component) => (id,credit) => {
        var clock=Watch(component);
        long version=clock();
        void Added(object _,GamesByMalcs.Melvor2.Components.Inventories.ItemAddedEventArgs e)
        {
            if(e.Item.Id==id && e.Quantity>0 && version==clock()) credit(e.Quantity);
        }
        component.ItemAdded+=Added;
        return ()=>component.ItemAdded-=Added;
    };

    internal static Func<long> Watch(ActionComponent component) =>
        () => lifetimes.GetValue(component,c=>new(c)).Stops;

    internal ActionStep(string name, Func<bool> canStart, Action start, Func<bool> isRunning, Action stop, Func<bool> canContinue = null)
    {
        Name = name;
        CanStart = canStart;
        Start = start;
        IsRunning = isRunning;
        Stop = stop;
        CanContinue = canContinue ?? (() => true);
    }

    internal static bool NormalRewardsAvailable(ArtisanActionComponent component,ActiveArtisanRecipe recipe) =>
        BeastcraftingRewards.CanUse(component,recipe,null);

    internal static ActionStep For(ArtisanActionComponent component,ActiveArtisanRecipe recipe,AlternativeRewardMode mode=null)
    {
        var products=BeastcraftingRewards.Products(component,recipe,mode).Select(product=>product.Item);
        string name=recipe.DisplayName.Text+(mode==null?"":" ("+mode.DisplayName.Text+")");
        var step=ForRecipe(component,recipe.Recipe.Id+(mode==null?"":":"+mode.Id),name,
            () => BeastcraftingRewards.CanUse(component,recipe,mode) && recipe.Requirements?.AreMet!=false &&
                recipe.DisplayRequirements?.AreMet!=false && recipe.Category.Requirements?.AreMet!=false &&
                recipe.Category.DisplayRequirements?.AreMet!=false && component.CanCreateRecipe(recipe),
            () => {
                if(recipe.CurrentRewardMode!=mode) recipe.ToggleRewardMode(mode??recipe.CurrentRewardMode);
                if(recipe.CurrentRewardMode==mode) component.SelectRecipe(recipe);
            }, () => { if(recipe.CurrentRewardMode==mode && component.CanCreateRecipe(recipe)) component.StartCreating(); },
            () => ReferenceEquals(component.CreatingRecipe,recipe),()=>products);
        return step with {StoppedAndRestarted=()=>step.IsRunning() && recipe.CurrentRewardMode!=mode};
    }

    internal static ActionStep For(FiremakingActionComponent component, ActiveFiremakingRecipe recipe)
    {
        return ForRecipe(component, recipe.Recipe.Id, recipe.DisplayName.Text,
            () => (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
                && (recipe.Category.Requirements?.AreMet != false) && (recipe.Category.DisplayRequirements?.AreMet != false)
                && component.CanCreateRecipe(recipe),
            () => component.SelectRecipe(recipe), component.StartCreating,
            () => ReferenceEquals(component.CreatingRecipe, recipe),()=>recipe.Stats.ProductChances.Values.Select(n=>n.Value.Item));
    }

    static ActionStep ForRecipe(ActionComponent component, string id, string name, Func<bool> available,
        Action select, Action create, Func<bool> creatingRequestedRecipe,Func<IEnumerable<Item>> outputs)
    {
        bool Running() => component.IsStarted && creatingRequestedRecipe();
        void Start()
        {
            // StartCreating toggles an active recipe. Only start from rest.
            if (component.IsStarted || !available()) return;
            select();
            create();
        }
        void Stop()
        {
            if (Running()) component.TryStop();
        }
        return new ActionStep(name, available, Start, Running, Stop) { StopVersion=Watch(component),WatchDrops=Drops(component),SourceSkill=component.Entity.LocalId,SourceId=component.Entity.Id+":"+name,StableId=component.Entity.Id+":"+id,Outputs=outputs().Distinct().ToArray() };
    }
}
