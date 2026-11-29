using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat.Statistics;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Hunting.Statistics;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.GameMenus.Pages;
using GamesByMalcs.Melvor2.Entities.Farming.Statistics;

internal static class UnlockSkills
{
    static readonly IReadOnlyDictionary<string,long> NoCost=new Dictionary<string,long>();
    internal const int Priority=2;

    internal static IReadOnlyCollection<string> Targets(Game game,string focus)
    {
        if(focus=="All skills") return SkillAdvisor.SkillNames;
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        var targets=new HashSet<string>(StringComparer.Ordinal);
        void Add(string skill)
        {
            if(!SkillAdvisor.SkillNames.Contains(skill) || !targets.Add(skill) ||
                !pages.TryGetObjectById("MelvorBase:"+skill,out var page)) return;
            foreach(var condition in new[]{page.Requirements,page.DisplayRequirements}.Where(g=>g?.AreMet==false)
                .SelectMany(g=>g.Conditions).Where(c=>!c.IsMet)) {
                if(condition is LevelCondition level) Add(level.Component.Entity.LocalId);
                if(condition is ItemStatisticCondition item && item.Statistic.LocalId.EndsWith("ItemGained",StringComparison.Ordinal))
                    Add(item.Statistic.LocalId[..^"ItemGained".Length]);
                if(condition is FarmingRecipeHarvestedStatisticCondition) Add("Farming");
                if(condition is HuntingAnimalStatisticCondition) Add("Hunting");
            }
        }
        Add(focus);
        return targets;
    }

    internal static (GoalRunner.Goal Goal,string Transaction) Prepare(Game game,BankEntity bank,Func<IReadOnlyList<SkillCandidate>> training,
        Func<GoalRunner.Goal,bool> available,Func<string,bool> routeAvailable,bool commit,string activeFunding,string focus="All skills")
    {
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        var targets=Targets(game,focus);
        var phases=Goals(game,routeAvailable,targets).ToList();
        var passive=new HashSet<string>();
        FarmingRecipe unlockCrop=null;
        foreach(var skill in targets) {
            if(!pages.TryGetObjectById("MelvorBase:"+skill,out var page)) continue;
            var unmet=new[]{page.Requirements,page.DisplayRequirements}.Where(g=>g?.AreMet==false)
                .SelectMany(g=>g.Conditions).Where(c=>!c.IsMet).Distinct().ToArray();
            if(unmet.Length==0 || unmet.Any(c=>c is EnemyStatisticCondition && !c.IsOr)) continue;
            foreach(var requirement in unmet.OfType<LevelCondition>()) {
                var xp=requirement.Component;
                if(xp.Entity.LocalId=="Farming") passive.Add("Farming");
                if(requirement.Level>xp.LevelCap || requirement.Level<=xp.Level) continue;
                var candidate=training().FirstOrDefault(c=>c.Skill==xp.Entity.LocalId && available(c.Goal));
                if(candidate==null) continue;
                int target=Math.Min(candidate.Level,requirement.Level);
                double total=xp.Table.GetXpForLevel(candidate.Level)-xp.Xp;
                double gap=xp.Table.GetXpForLevel(target)-xp.Xp;
                var step=candidate.Goal;
                if(candidate.ExactCycles>0 && total>0 && gap>0) {
                    int Remaining()=>(int)Math.Clamp(Math.Ceiling((xp.Table.GetXpForLevel(target)-xp.Xp)*candidate.ExactCycles/total),0,int.MaxValue);
                    step=step with { Complete=()=>xp.Level>=target,Remaining=Remaining,
                        SecondsPerRun=candidate.EstimatedSeconds/Math.Ceiling(candidate.ExactCycles),Observe=()=>xp.Xp };
                }
                string name=$"Unlock {skill}: train {xp.Entity.LocalId} to {target}";
                var goal=step with {Name=name,RetryKey=step.RetryKey??"skill-unlock:"+skill+":"+xp.Entity.LocalId,
                    NextAction="Recheck the "+skill+" unlock"};
                phases.Add(candidate with {Skill=skill,Goal=goal,
                    EstimatedSeconds=total>0?candidate.EstimatedSeconds*gap/total:candidate.EstimatedSeconds});
            }
            if(unmet.OfType<FarmingRecipeHarvestedStatisticCondition>().FirstOrDefault() is { } harvest) {
                unlockCrop=harvest.Recipe;
                passive.Add(skill);
            }
        }
        var estimates=new Dictionary<string,double>();
        var projectedBook=new Lazy<SupplyChain.Book>(()=>new SupplyChain.Book(game,bank,allowTraining:true));
        double Estimate(string skill,HashSet<string> chain)
        {
            if(estimates.TryGetValue(skill,out var known)) return known;
            if(!chain.Add(skill)) return double.PositiveInfinity;
            if(!pages.TryGetObjectById("MelvorBase:"+skill,out var page)) {chain.Remove(skill);return double.PositiveInfinity;}
            var groups=new[]{page.Requirements,page.DisplayRequirements}.Where(g=>g?.AreMet==false).Distinct().ToArray();
            var levels=new Dictionary<ExperienceComponent,int>();
            var accounted=new HashSet<Condition>();
            double seconds=0;
            foreach(var group in groups) {
                var alternatives=new List<Condition>();
                void FinishClause() {
                    if(alternatives.Count==0 || alternatives.Any(c=>c.IsMet)) return;
                    var options=alternatives.Select(c=>(Condition:c,Seconds:ConditionTime(c)))
                        .OrderBy(c=>c.Seconds).First();
                    if(!accounted.Add(options.Condition)) return;
                    if(options.Condition is LevelCondition requirement)
                        levels[requirement.Component]=Math.Max(levels.GetValueOrDefault(requirement.Component),requirement.Level);
                    else seconds+=options.Seconds;
                }
                foreach(var requirement in group.Conditions) {
                    if(!requirement.IsOr) {FinishClause();alternatives.Clear();}
                    alternatives.Add(requirement);
                }
                FinishClause();
            }
            seconds+=levels.Sum(pair=>LevelTime(pair.Key,pair.Value));
            chain.Remove(skill);
            return estimates[skill]=seconds;

            double LevelTime(ExperienceComponent xp,int target) {
                if(target<=xp.Level) return 0;
                if(target>xp.LevelCap) return double.PositiveInfinity;
                if(xp.Entity.LocalId=="Farming") {
                    var delivery=PassiveSkills.Forecast(game).Select(d=>d.Seconds).DefaultIfEmpty(180).Min();
                    return Math.Max(15,delivery)+(target-xp.Level)*90;
                }
                var option=training().FirstOrDefault(c=>c.Skill==xp.Entity.LocalId && c.ExactCycles>0);
                double gap=xp.Table.GetXpForLevel(target)-xp.Xp;
                if(option!=null) {
                    double baseline=xp.Table.GetXpForLevel(option.Level)-xp.Xp;
                    if(baseline>0) return (option.EstimatedSeconds+option.SupplySeconds)*gap/baseline;
                }
                double access=Estimate(xp.Entity.LocalId,chain);
                return access>0?access+Math.Max(45,gap*3):double.PositiveInfinity;
            }

            double ConditionTime(Condition gate) {
                if(gate is LevelCondition l) return LevelTime(l.Component,l.Level);
                if(gate is CurrencyStatisticCondition c)
                    return Math.Max(0,c.Value-c.Statistic.GetValue(c.Currency))/Math.Max(.01,BankSales.GoldPerSecond);
                if(gate is FarmingRecipeHarvestedStatisticCondition crop)
                    return PassiveSkills.Forecast(game).Where(d=>d.Item==crop.Recipe.Product.Item)
                        .Select(d=>d.Seconds).DefaultIfEmpty(Math.Max(60,crop.Recipe.BaseInterval/1000d)+90).Min();
                if(gate is HuntingAnimalStatisticCondition)
                    return phases.Where(p=>p.Skill==skill).Select(p=>p.EstimatedSeconds).DefaultIfEmpty(120).Min();
                if(gate is ItemStatisticCondition item) {
                    double count=Math.Max(0,item.Value-item.Statistic.GetValue(item.Item));
                    var direct=Gathering.Find(game,item.Item.Id)??FoodSkills.FindFish(game,item.Item.Id);
                    if(direct?.SecondsPerItem>0) return count*direct.SecondsPerItem;
                    var book=projectedBook.Value;
                    if(book.PlanBatch(new Dictionary<string,long>{{item.Item.Id,checked(book.Stock(item.Item.Id)+(long)Math.Ceiling(count))}},
                        1,book.Stock,out _,out var gates,out double duration))
                        return duration+gates.GroupBy(g=>g.Component).Sum(g=>LevelTime(g.Key,g.Max(l=>l.Level)));
                    return count*(item.Item.LocalId.Contains("Seed",StringComparison.Ordinal)?90:30);
                }
                return double.PositiveInfinity;
            }
        }
        var ranked=phases.Where(c=>available(c.Goal)).Select(c=>(Candidate:c,Full:Estimate(c.Skill,new HashSet<string>())))
            .OrderBy(c=>c.Full).ThenBy(c=>c.Candidate.EstimatedSeconds+c.Candidate.SupplySeconds)
            .ThenBy(c=>c.Candidate.Goal.Name,StringComparer.Ordinal).ToArray();
        if(ranked.Length>0) {
            var best=ranked[0];
            string alternatives=string.Join("\n",ranked.GroupBy(c=>c.Candidate.Skill).Take(4)
                .Select(g=>g.Key+" unlock • "+(double.IsFinite(g.First().Full)?GoalRunner.Duration(g.First().Full)+" estimated":"time unknown")));
            return (best.Candidate.Goal with { Decision=alternatives,UnlockTarget=best.Candidate.Skill,UnlockSeconds=best.Full },null);
        }
        var need=targets.Contains("Ranching")?BankSales.RanchingNeed(game):default;
        if(need.Shortage>0 && RuntimeState.Options.Sales) {
            const string purpose="the Ranching unlock";
            var sale=BankSales.Fund(game,bank,need.Currency,need.Shortage,purpose,commit:commit,activeFunding:activeFunding,waitForFull:true);
            if(sale!=null) return (null,sale);
            var earn=BankSales.Earn(game,bank,need.Currency,need.Shortage,purpose,routeAvailable:routeAvailable,salesOnly:true);
            if(available(earn)) return (earn,null);
        }
        foreach(var passiveSkill in passive.OrderByDescending(s=>s=="Herblore")) {
            var work=PassiveSkills.PrepareFocused(game,bank,available,routeAvailable,commit,activeFunding,passiveSkill,
                requiredCrop:passiveSkill=="Herblore"?unlockCrop:null);
            if(work.Transaction!=null) return work;
            if(available(work.Goal)) return (work.Goal with {Name="Unlock "+(passiveSkill=="Herblore"?"Herblore":focus=="All skills"?"Farming-gated skills":focus)+": "+work.Goal.Name},null);
        }
        return default;
    }
    internal static IEnumerable<SkillCandidate> Goals(Game game,Func<string,bool> routeAvailable,IReadOnlyCollection<string> targets)
    {
        if (!game.Entities.TryGetObjectById("MelvorBase:Bank",out var e) || e is not BankEntity bank) yield break;
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        if(targets.Contains("Beastcrafting") && pages.TryGetObjectById("MelvorBase:Beastcrafting",out var beast) &&
            pages.TryGetObjectById("MelvorBase:Hunting",out var huntPage) &&
            huntPage.Requirements?.AreMet!=false && huntPage.DisplayRequirements?.AreMet!=false &&
            game.Entities.TryGetObjectById("MelvorBase:Hunting",out var hunter) && hunter is HuntingEntity hunting &&
            beast.Requirements?.AreMet==false) {
            foreach(var gate in beast.Requirements.Conditions.OfType<HuntingAnimalStatisticCondition>().Where(c=>!c.IsMet)) {
                var action=SpecialSkills.HuntFor(hunting,bank,gate.Animal.Id);
                if(action==null) {
                    if(SpecialSkills.PrepareHuntFor(game,bank,hunting,routeAvailable,gate.Animal.Id) is { } traps)
                        yield return traps with {Skill="Beastcrafting",Goal=traps.Goal with {Name="Unlock Beastcrafting: "+traps.Goal.Name}};
                    continue;
                }
                var goal=new GoalRunner.Goal("Unlock Beastcrafting: "+action.Name,()=>gate.IsMet,()=>1,NoCost,_=>0,_=>false,_=>null,action,()=>!game.ActionManager.ActiveActions.Any());
                yield return new SkillCandidate("Beastcrafting",1,action.Name,90,goal);
            }
        }
        SupplyChain.Book supply=null;
        foreach(var skill in new[]{"Cooking","Firemaking","Ranching","Hunting","Farming"})
        {
            if (!targets.Contains(skill) || !pages.TryGetObjectById("MelvorBase:"+skill,out var page) || page.Requirements?.AreMet!=false) continue;
            foreach(var condition in page.Requirements.Conditions.OfType<ItemStatisticCondition>().Where(c=>!c.IsMet && !c.IsOr))
            {
                var item=condition.Item;
                var stat=condition.Statistic.LocalId;
                int left=(int)Math.Clamp(Math.Ceiling(condition.Value-condition.Statistic.GetValue(item)),1,int.MaxValue);
                Func<bool> complete=()=>condition.IsMet;
                double seconds=left;
                ActionStep step=null;
                bool Locked(string id)=>bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
                if (Locked(item.Id)) continue;
                if (stat=="FishingItemGained" && item.LocalId=="RawShrimp")
                {
                    step=FoodSkills.FindFish(game,item.Id);
                    seconds=left*5d;
                }
                else if (stat=="WoodcuttingItemGained" && item.LocalId=="NormalLog")
                    step=Gathering.Find(game,item.Id);
                else if (stat=="CraftingItemGained" && item.LocalId=="BasicSnare")
                {
                    supply??=new SupplyChain.Book(game,bank);
                    var result=supply.Next(item.Id,checked(supply.Stock(item.Id)+left),supply.Stock);
                    if(result.Step==null)continue;
                    step=result.Step;
                    // Replan when an intermediate ingredient batch is stocked.
                    string output=result.Item;
                    long target=result.Target;
                    complete=()=>condition.IsMet || supply.Stock(output)>=target;
                    seconds=left*2d;
                }
                else if (skill=="Farming" && (item.LocalId=="BirdNest" || item.LocalId=="PotatoSeed"))
                {
                    if (!game.Data.GetDataRegistryOutput<Item>().TryGetObjectById("MelvorBase:BirdNest",out var nest) || Locked(nest.Id)) continue;
                    int Count()=>bank.Inventory.GetQuantity(nest);
                    int count=Count();
                    if (item.LocalId=="PotatoSeed" && count>0)
                    {
                        if (bank.Inventory.StackCount>=bank.Inventory.MaxStacks-1) continue;
                        bool started=false;
                        step=new ActionStep("Open Bird Nest",()=>Count()>0 && !Locked(nest.Id),
                            ()=>{bank.ItemOpening.OpenItem(nest,1); started=Count()<count;},()=>started,()=>{});
                        complete=()=>started || condition.IsMet;
                        seconds=1;
                    }
                    else
                    {
                        step=Gathering.Find(game,"MelvorBase:NormalLog");
                        complete=()=>condition.IsMet || Count()>count;
                        seconds=400;
                    }
                }
                if(step==null || !step.CanStart())continue;
                var goal=new GoalRunner.Goal(skill+" prerequisite: "+step.Name,complete,()=>1,NoCost,_=>0,Locked,_=>null,step,()=>!game.ActionManager.ActiveActions.Any());
                yield return new SkillCandidate(skill,1,step.Name,seconds,goal);
            }
        }
    }
}
