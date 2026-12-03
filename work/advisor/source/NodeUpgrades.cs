using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class NodeUpgrades
{
    internal sealed record Decision(SkillCandidate Detour, double StudySeconds, double NetSeconds, string Label, Func<bool> Unlock);

    internal static double SavedSeconds(double exactCycles, double seconds, double multiplier, double bonus)
    {
        if (!double.IsFinite(exactCycles) || !double.IsFinite(seconds) || !double.IsFinite(multiplier) ||
            exactCycles <= 0 || seconds <= 0 || multiplier <= 0 || bonus <= 0) return 0;
        double cycles = Math.Ceiling(exactCycles);
        double upgraded = Math.Ceiling(exactCycles * multiplier / (multiplier + bonus));
        return (cycles - upgraded) * (seconds / cycles);
    }

    internal static Decision Evaluate(Game game, SkillCandidate grind)
    {
        if(!RuntimeState.Options.Astrology) return null;
        if (!game.Entities.TryGetObjectById("MelvorBase:Astrology", out var entity) || entity is not AstrologyEntity astrology) return null;
        var pages = game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        if (!pages.TryGetObjectById(astrology.Id, out var page) || page.Requirements?.AreMet == false || page.DisplayRequirements?.AreMet == false)
            return null;

        var action = astrology.Action;
        double horizon=1;
        var skill=game.LeveledEntities.FirstOrDefault(s=>s.Id=="MelvorBase:"+grind.Skill)?.Experience;
        if(skill!=null && grind.Level>skill.Level && grind.EstimatedSeconds>0)
        {
            int end=Math.Min(skill.LevelCap,Math.Max(grind.Level,skill.Level+3));
            double committed=skill.Table.GetXpForLevel(grind.Level)-skill.Xp;
            if(committed>0)
                horizon=Math.Clamp((skill.Table.GetXpForLevel(end)-skill.Xp)/committed,1,Math.Min(3,1+7200/grind.EstimatedSeconds));
        }
        Decision best = null;
        foreach (var active in action.ActiveConstellations.Values.OrderBy(c => c.Constellation.Id, StringComparer.Ordinal))
        {
            var constellation = active.Constellation;
            bool Available() => constellation.Requirements?.AreMet != false && constellation.DisplayRequirements?.AreMet != false &&
                constellation.SecondaryRequirements?.AreMet != false && constellation.Category?.Requirements?.AreMet != false &&
                constellation.Category?.DisplayRequirements?.AreMet != false;
            if (!Available()) continue;

            void Consider(AstrologyNode node, bool major)
            {
                if (node.UnlockRequirements == null || !NodeBonuses.ByNode.TryGetValue(node.LocalId, out var bonuses)) return;
                if (major ? active.IsMajorNodeUnlocked(node) : active.IsMinorNodeUnlocked(node)) return;
                double Bonus(string stat)=>bonuses.Where(b=>b.Skill==grind.Skill && b.Stat==stat)
                    .Select(b=>b.Magnitude).DefaultIfEmpty(0).Max();
                double training=grind.EstimatedSeconds*horizon;
                double saved = grind.MaterialGoal ? 0 : SavedSeconds(grind.ExactCycles*horizon,training,grind.XpMultiplier,Bonus("PercentXPGained"));
                if(grind.MaterialGoal)
                {
                    double prior=1+grind.Goal.Train.DoublingChance;
                    double upgraded=1+Math.Min(1,grind.Goal.Train.DoublingChance+Bonus("DoublingChance"));
                    saved+=training*(1-prior/upgraded);
                }
                saved+=Math.Max(0,training-saved)*grind.MaxTrackingShare*Math.Clamp(Bonus("PercentMaxTrackingInterval"),0,0.25);
                if(double.IsFinite(grind.SupplySeconds) && grind.SupplySeconds>0)
                {
                    double remaining=1-Math.Clamp(grind.CurrentPreservation,0,1);
                    if(remaining>0)
                        saved+=grind.SupplySeconds*Math.Clamp(Bonus("PreservationChance")/remaining,0,1);
                }
                if (saved <= 0) return;
                bool SlotAvailable() => major ? active.MajorNodeUnlockCount < active.AvailableMajorNodeCount :
                    active.MinorNodeUnlockCount < active.AvailableMinorNodeCount;
                bool Ready() => SlotAvailable() && node.UnlockRequirements.AreMet;
                bool Unlock() => Available() && Ready() &&
                    (major ? active.UnlockMajorNode(node) : active.UnlockMinorNode(node));
                string label = constellation.DisplayName.Text + " " + node.DisplayName.Text;
                SkillCandidate detour = null;
                double studySeconds = 0;
                if (!Ready())
                {
                    int slot = active.MinorNodeUnlockCount;
                    if (grind.Skill == "Astrology" || (!SlotAvailable() && (major || slot >= constellation.MinorNodeUnlockKnowledge.Count))) return;
                    double threshold = SlotAvailable() ? 0 : constellation.MinorNodeUnlockKnowledge[slot];
                    double perStudy = active.Stats.Knowledge.Value;
                    double cycleSeconds = active.Stats.Interval.Value / 1000.0;
                    if (!(cycleSeconds > 0) || !double.IsFinite(cycleSeconds) ||
                        (threshold>0 && (!(perStudy>0) || !double.IsFinite(perStudy)))) return;
                    var unmet = node.UnlockRequirements.Conditions.Where(c => !c.IsMet).ToArray();
                    if (!node.UnlockRequirements.AreMet && (unmet.Length == 0 || unmet.Any(c =>
                            c is not LevelCondition level || c.IsOr || level.Component != astrology.Experience))) return;
                    int levelRequired = node.UnlockRequirements.AreMet ? 0 : unmet.Cast<LevelCondition>().Max(c => c.Level);
                    double studyXp = active.Stats.Experience.XpToAdd.Value;
                    if (levelRequired > 0 && (levelRequired > astrology.Experience.LevelCap || !(studyXp > 0) || !double.IsFinite(studyXp))) return;
                    double xpTarget = levelRequired == 0 ? 0 : astrology.Experience.Table.GetXpForLevel(levelRequired);
                    int Remaining()
                    {
                        if (Ready()) return 0;
                        double knowledgeRuns = threshold == 0 ? 0 : (threshold - active.Knowledge) / perStudy;
                        double xpRuns = xpTarget == 0 ? 0 : (xpTarget - astrology.Experience.Xp) / studyXp;
                        return (int)Math.Clamp(Math.Ceiling(Math.Max(knowledgeRuns, xpRuns)), 1, int.MaxValue);
                    }
                    int runs = Remaining();
                    if (runs == 0) return;
                    studySeconds = runs * cycleSeconds;
                    if (studySeconds >= saved) return;
                    bool Running() => action.IsStarted && action.StudiedConstellation == active;
                    var step = new ActionStep(constellation.DisplayName.Text, Available,
                        () => { if (!action.IsStarted && Available()) action.StudyConstellation(active); },
                        Running, () => { if (Running()) action.TryStop(); }, Available) {StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action)};
                    var goal = new GoalRunner.Goal("Astrology for " + label, Ready, Remaining,
                        new Dictionary<string,long>(), _ => 0, _ => false, _ => null, step,
                        () => !game.ActionManager.ActiveActions.Any()) { SecondsPerRun = cycleSeconds };
                    detour = new SkillCandidate("Astrology", astrology.Experience.Level, step.Name, studySeconds, goal);
                }
                double net = saved - studySeconds;
                if (best == null || net > best.NetSeconds) best = new Decision(detour, studySeconds, net, label, Unlock);
            }
            foreach (var node in constellation.MinorNodes) Consider(node, false);
            foreach (var node in constellation.MajorNodes) Consider(node, true);
        }
        return best;
    }

    internal sealed record Choice(string Id,bool Major,NodeBonuses.Bonus Bonus,Func<bool> Unlock,string Label);
    internal static Choice Select(IEnumerable<Choice> choices,string focus,string current)
    {
        bool general=focus is "Astrology" or "All skills";
        return choices.Where(c=>general || c.Bonus.Skill==focus)
            .OrderByDescending(c=>c.Major)
            .ThenByDescending(c=>c.Bonus.Skill==current)
            .ThenByDescending(c=>c.Bonus.Priority)
            .ThenBy(c=>c.Bonus.Stat,StringComparer.Ordinal)
            .ThenByDescending(c=>c.Bonus.Magnitude)
            .ThenBy(c=>c.Id,StringComparer.Ordinal).FirstOrDefault();
    }
    internal static string Poll(Game game,string focus)
        => PlanPassive(game,focus,true);

    internal static string PlanPassive(Game game,string focus,bool commit)
    {
        if(!RuntimeState.Options.Astrology) return null;
        if(!game.Entities.TryGetObjectById("MelvorBase:Astrology",out var e) || e is not AstrologyEntity astrology) return null;
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        if(!pages.TryGetObjectById(astrology.Id,out var page) || page.Requirements?.AreMet==false || page.DisplayRequirements?.AreMet==false) return null;
        var choices=new List<Choice>();
        foreach(var active in astrology.Action.ActiveConstellations.Values) {
            var c=active.Constellation;
            if(c.Requirements?.AreMet==false || c.DisplayRequirements?.AreMet==false || c.SecondaryRequirements?.AreMet==false ||
               c.Category?.Requirements?.AreMet==false || c.Category?.DisplayRequirements?.AreMet==false) continue;
            void Add(IEnumerable<AstrologyNode> nodes,bool major) {
                foreach(var node in nodes) {
                    if(node.UnlockRequirements?.AreMet!=true || !NodeBonuses.ByNode.TryGetValue(node.LocalId,out var bonuses)) continue;
                    if(major ? active.IsMajorNodeUnlocked(node) : active.IsMinorNodeUnlocked(node)) continue;
                    foreach(var bonus in bonuses) choices.Add(new(node.Id,major,bonus,
                        ()=>major ? active.UnlockMajorNode(node) : active.UnlockMinorNode(node),
                        c.DisplayName.Text+" "+node.DisplayName.Text));
                }
            }
            if(active.MajorNodeUnlockCount<active.AvailableMajorNodeCount) Add(c.MajorNodes,true);
            if(active.MinorNodeUnlockCount<active.AvailableMinorNodeCount) Add(c.MinorNodes,false);
        }
        string current=game.ActionManager.ActiveActions.LastOrDefault()?.Entity.LocalId;
        var choice=Select(choices,focus,current);
        return choice==null?null:PlannedTransaction.Propose($"Unlock {choice.Label}",
            ()=>choice.Unlock()?$"Astrology unlocked {choice.Label} ({choice.Bonus.Skill}, {choice.Bonus.Stat}).":null,commit);
    }
}
