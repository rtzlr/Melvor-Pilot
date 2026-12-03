using System;
using System.Linq;
using System.Collections.Generic;

internal enum SupplyPhaseKind { Gather, Craft, Purchase, Funding, PassiveDelivery }

internal static class RoutePlanner
{
    internal sealed record Recipe(string Name, double Xp, double Seconds, Dictionary<string,long> Cost);
    internal static bool MaterialsReady(bool projected,IEnumerable<SupplyPhaseKind> phases,bool requiresTraining) =>
        projected && !requiresTraining && phases.All(kind=>kind==SupplyPhaseKind.Craft);

    internal static long SaleFloor(long reserve,long opening) => Math.Max(reserve,opening);
    internal static double SaleGrowth(long stock,long floor,double change) =>
        Math.Max(0,stock-floor+change)-Math.Max(0,stock-floor);

    internal static bool MatchesIncomeFocus(string focus,string skill) =>
        focus=="All skills" || string.Equals(focus,skill,StringComparison.Ordinal);

    internal static double RepeatedSupplySeconds(double first,double replacement,int runs,int batch) =>
        first+Math.Max(0,runs-batch)*(replacement/batch);

    internal static double TimeForExperience(double experience,double rate,double setup,double bonusAt,double bonusFraction)
    {
        if(!(rate>0) || !double.IsFinite(rate)) return double.PositiveInfinity;
        double baseSeconds=experience/rate;
        if(!double.IsFinite(bonusAt) || bonusAt>=baseSeconds) return setup+baseSeconds;
        return setup+bonusAt+(baseSeconds-bonusAt)/(1+Math.Max(0,bonusFraction));
    }

    internal static double AttemptSeconds(double interval,double success,double stun,double replacement) =>
        interval+(1-Math.Clamp(success,0,1))*stun+Math.Max(0,replacement);

    internal static double ProgressionValueSeconds(double seconds,double netValue,double gpPerSecond) =>
        -Math.Clamp(netValue/Math.Max(.01,gpPerSecond),-seconds*.2,seconds*.2);

    internal static bool ShouldKeepBatch(bool committed,bool productive,bool fits) =>
        committed && productive && fits;

    internal static double AtLeastOne(double chance,int tries) =>
        1-Math.Pow(1-Math.Clamp(chance,0,1),Math.Max(0,tries));

    internal static bool CanTargetCatch(bool retarget,bool pinned,bool sameCatch) =>
        retarget || !pinned || sameCatch;

    internal sealed record Unlock(int Level, Recipe Recipe);
    internal static (bool Random,bool Background,double Seconds) MasteryRank(bool random,bool background,double seconds,bool current)
        => (random,background,seconds*(current?0.9:1));
    internal sealed record Route(string Skill, Unlock Goal, Recipe Train, int Runs, double Seconds,
        bool GoalStocked, Dictionary<string,long> Missing, double Coverage);

    // Goals are independent alternatives. Each starts from the same current inventory.
    internal static Route Best(string skill, double xpGap, IReadOnlyList<Unlock> targets,
        IEnumerable<Recipe> choices, IReadOnlyDictionary<string,long> bank, Func<Route,double> supplyTime = null)
    {
        var routes = new List<Route>();
        long Have(string item) => bank.TryGetValue(item, out long amount) ? amount : 0;
        foreach (var choice in choices)
        {
            double runs = Math.Ceiling(xpGap / choice.Xp);
            if (!(runs >= 1 && runs <= int.MaxValue && choice.Seconds > 0)) continue;
            int n = (int)runs;
            if (choice.Cost.Values.Any(v => v > long.MaxValue / n)) continue;
            var spent = choice.Cost.ToDictionary(c => c.Key, c => c.Value * n);
            var missing = spent.Where(c => c.Value > Have(c.Key))
                .ToDictionary(c => c.Key, c => c.Value - Have(c.Key));
            bool CanFund(Unlock target) => target.Recipe.Cost.All(c =>
                Have(c.Key) - spent.GetValueOrDefault(c.Key) >= c.Value);
            var funded = targets.FirstOrDefault(CanFund);
            double coverage = spent.Count == 0 ? 1 : spent.Min(c => Math.Min(1, Have(c.Key) / (double)c.Value));
            routes.Add(new(skill, funded ?? targets[0], choice, n, n * choice.Seconds,
                funded != null, missing, coverage));
        }
        if(supplyTime==null) return Rank(routes).FirstOrDefault();
        return routes.Select(route=>(Route:route, Seconds:route.Seconds+supplyTime(route)))
            .Where(option=>double.IsFinite(option.Seconds))
            .OrderBy(option=>option.Seconds).ThenByDescending(option=>option.Route.GoalStocked)
            .Select(option=>option.Route).FirstOrDefault();
    }

    internal static IOrderedEnumerable<Route> Rank(IEnumerable<Route> routes) =>
        routes.OrderBy(r => r.Missing.Count != 0)
            .ThenByDescending(r => r.Missing.Count == 0 && r.GoalStocked)
            .ThenByDescending(r => r.Coverage)
            .ThenBy(r => r.Missing.Count)
            .ThenBy(r => r.Seconds);
}
