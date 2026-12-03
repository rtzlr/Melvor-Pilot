using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Woodcutting;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class HarvestSkills
{
    sealed record Option(ActionStep Step, double XpPerCycle, double CycleSeconds, double XpMultiplier);
    static readonly IReadOnlyDictionary<string,long> NoCosts = new Dictionary<string,long>();

    internal static IEnumerable<SkillCandidate> Goals(Game game)
    {
        if (!game.Entities.TryGetObjectById("MelvorBase:Bank", out var bankEntity) || bankEntity is not BankEntity bank)
            yield break;
        bool Unlocked(string id) => game.Data.GetDataRegistryOutput<SkillNavigationOption>()
            .TryGetObjectById(id,out var page) && page.Requirements?.AreMet != false && page.DisplayRequirements?.AreMet != false;
        bool Room(string id) => bank.Inventory.Stacks.Any(s => s.Item.Id == id) || bank.Inventory.StackCount < bank.Inventory.MaxStacks;

        if (game.Entities.TryGetObjectById("MelvorBase:Woodcutting",out var woodEntity) &&
            woodEntity is WoodcuttingEntity wood && Unlocked(wood.Id) && wood.Experience.Level < wood.Experience.LevelCap)
        {
            var options = new List<Option>();
            var action = wood.Action;
            foreach (var tree in action.Trees.Values)
            {
                var recipe = tree.Recipe;
                var stats = tree.Stats;
                bool Eligible() => !tree.IsHidden && recipe.Requirements?.AreMet != false && recipe.DisplayRequirements?.AreMet != false &&
                    recipe.Category?.Requirements?.AreMet != false && recipe.Category?.DisplayRequirements?.AreMet != false && Room(recipe.Product.Item.Id);
                if (!Eligible()) continue;
                bool Running() => action.IsStarted && ReferenceEquals(action.CuttingTree,tree);
                var step = new ActionStep(recipe.DisplayName.Text, Eligible,
                    () => { if (!action.IsStarted && Eligible()) action.SelectTree(tree); },Running,
                    () => { if (Running()) action.TryStop(); }) { StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SourceSkill=action.Entity.LocalId,SourceId=action.Entity.Id+":"+recipe.Id,Outputs=new[]{recipe.Product.Item}.Concat(stats.OnHitItemChances.Values
                        .Concat(stats.OnCutItemChances.Values).Select(n=>n.Value).Where(n=>n.Chance>0).Select(n=>n.Item)).Distinct().ToArray() };
                double hits = TreeHits(stats.MaxHealth.Value,stats.InstantCutChance.Total.Value,
                    stats.WeakSpotChance.Total.Value,stats.DoubleDamageChance.Total.Value);
                options.Add(new(step,stats.Experience.XpToAdd.Value,hits*stats.Interval.Value/1000,1+stats.Experience.PercentXPGained.Total.Value));
            }
            var best = Best(game,wood.LocalId,wood.Experience,options);
            if (best!=null) yield return best;
        }
        if (game.Entities.TryGetObjectById("MelvorBase:Mining",out var miningEntity) &&
            miningEntity is MiningEntity mining && Unlocked(mining.Id) && mining.Experience.Level < mining.Experience.LevelCap)
        {
            var options = new List<Option>();
            var action = mining.Action;
            foreach (var rock in action.Rocks.Values)
            {
                var recipe = rock.Recipe;
                var stats = rock.Stats;
                bool Eligible() => !rock.IsHidden && recipe.Requirements?.AreMet != false && recipe.DisplayRequirements?.AreMet != false &&
                    recipe.Category?.Requirements?.AreMet != false && recipe.Category?.DisplayRequirements?.AreMet != false && Room(recipe.Product.Item.Id);
                if (!Eligible()) continue;
                bool Running() => action.IsStarted && ReferenceEquals(action.CurrentRock,rock);
                var step = new ActionStep(recipe.DisplayName.Text, Eligible,
                    () => { if (!action.IsStarted && Eligible()) action.SelectRock(rock); },Running,
                    () => { if (Running()) action.TryStop(); }) { StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SourceSkill=action.Entity.LocalId,SourceId=action.Entity.Id+":"+recipe.Id,Outputs=new[]{recipe.Product.Item}.Concat(stats.OnHitItemChances.Values
                        .Select(n=>n.Value).Where(n=>n.Chance>0).Select(n=>n.Item)).Distinct().ToArray() };
                double chance = Math.Clamp(stats.RockBreakChance.Value,0,1);
                if (chance <= 0) continue;
                double cap = Math.Max(1,Math.Ceiling((0.9999-stats.MinimumProspecting.Value)/chance));
                // Each miss also advances prospecting until a break is guaranteed.
                double hits = (1-Math.Pow(1-chance,cap))/chance;
                double xp = stats.Experience.XpToAdd.Value*(1+Math.Clamp(stats.ShatterChance.Total.Value,0,1));
                options.Add(new(step,xp,hits*stats.Interval.Value/1000,1+stats.Experience.PercentXPGained.Total.Value));
            }
            var best=Best(game,mining.LocalId,mining.Experience,options);
            if (best!=null) yield return best;
        }
    }

    // The action awards XP on a completed cut. A weak spot, double damage and an instant cut
    // change the expected number of swings; a pending overgrowth effect can change future stats.
    internal static double TreeHits(int hp, double instant, double weak, double twice)
    {
        if(hp<=1) return 1;
        instant=Math.Clamp(instant,0,1); weak=Math.Clamp(weak,0,1); twice=Math.Clamp(twice,0,1);
        int weakDamage=3+hp/10;
        if (hp>10000) return hp/((1+twice)*(1+weak*(weakDamage-1)));
        var expected=new double[hp+1];
        for(int i=1;i<=hp;i++)
        {
            double regular=(1-twice)*expected[i-1]+twice*expected[Math.Max(0,i-2)];
            double weakHit=(1-twice)*expected[Math.Max(0,i-weakDamage)]+twice*expected[Math.Max(0,i-weakDamage*2)];
            expected[i]=1+(1-instant)*((1-weak)*regular+weak*weakHit);
        }
        return expected[hp];
    }

    static SkillCandidate Best(Game game,string skill,ExperienceComponent xp,List<Option> options)
    {
        int target=xp.Level+1;
        double gap=xp.Table.GetXpForLevel(target)-xp.Xp;
        var plan=options.Where(o=>o.XpPerCycle>0 && double.IsFinite(o.XpPerCycle) && o.CycleSeconds>0 && double.IsFinite(o.CycleSeconds))
            .Select(o=>new {Option=o, Seconds=Math.Ceiling(gap/o.XpPerCycle)*o.CycleSeconds}).OrderBy(o=>o.Seconds).FirstOrDefault();
        if (plan==null || !(plan.Seconds>0) || !double.IsFinite(plan.Seconds)) return null;
        int Remaining() => (int)Math.Clamp(Math.Ceiling((xp.Table.GetXpForLevel(target)-xp.Xp)/plan.Option.XpPerCycle),0,int.MaxValue);
        var goal=new GoalRunner.Goal(skill+" "+target,()=>xp.Level>=target,Remaining,NoCosts,_=>0,_=>false,_=>null,
            plan.Option.Step,()=>!game.ActionManager.ActiveActions.Any());
        return new SkillCandidate(skill,target,plan.Option.Step.Name,plan.Seconds,goal) { ExactCycles=gap/plan.Option.XpPerCycle, XpMultiplier=plan.Option.XpMultiplier };
    }
}

