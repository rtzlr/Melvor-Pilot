using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Entities.Firemaking;

internal sealed class ActionStep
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
    internal double DoublingChance { get; init; }
    internal IReadOnlyCollection<Item> Outputs { get; init; }=Array.Empty<Item>();
    internal Action Stop { get; }

    internal ActionStep(string name, Func<bool> canStart, Action start, Func<bool> isRunning, Action stop, Func<bool> canContinue = null)
    {
        Name = name;
        CanStart = canStart;
        Start = start;
        IsRunning = isRunning;
        Stop = stop;
        CanContinue = canContinue ?? (() => true);
    }

    internal static ActionStep For(ArtisanActionComponent component, ActiveArtisanRecipe recipe)
    {
        return ForRecipe(component, recipe.DisplayName.Text,
            () => recipe.CurrentRewardMode == null && (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
                && (recipe.Category.Requirements?.AreMet != false) && (recipe.Category.DisplayRequirements?.AreMet != false)
                && component.CanCreateRecipe(recipe),
            () => component.SelectRecipe(recipe), component.StartCreating,
            () => ReferenceEquals(component.CreatingRecipe, recipe),()=>recipe.Stats.Products.Values.Select(n=>n.Value.Item));
    }

    internal static ActionStep For(FiremakingActionComponent component, ActiveFiremakingRecipe recipe)
    {
        return ForRecipe(component, recipe.DisplayName.Text,
            () => (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
                && (recipe.Category.Requirements?.AreMet != false) && (recipe.Category.DisplayRequirements?.AreMet != false)
                && component.CanCreateRecipe(recipe),
            () => component.SelectRecipe(recipe), component.StartCreating,
            () => ReferenceEquals(component.CreatingRecipe, recipe),()=>recipe.Stats.ProductChances.Values.Select(n=>n.Value.Item));
    }

    static ActionStep ForRecipe(ActionComponent component, string name, Func<bool> available,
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
        return new ActionStep(name, available, Start, Running, Stop) { SourceId=component.Entity.Id+":"+name,Outputs=outputs().Distinct().ToArray() };
    }
}
