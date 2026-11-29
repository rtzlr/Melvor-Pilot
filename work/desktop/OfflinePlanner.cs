using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Collections.Generic;

internal sealed class Recipe {
    internal string Skill,Name; internal int Level; internal double Xp,Seconds;
    internal Dictionary<string,int> Cost;
    internal static readonly Recipe[] All=Load();
    static Recipe[] Load(){
        var list=new List<Recipe>();
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.tsv"))){
            string line;while((line=r.ReadLine())!=null){
                if(line.Length==0) continue;
                string[] v=line.Split('\t');
                var parts=v[5].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(c=>c.Split('='));
                list.Add(new Recipe{Skill=v[0],Level=int.Parse(v[1]),Name=v[2],Xp=double.Parse(v[3],CultureInfo.InvariantCulture),Seconds=double.Parse(v[4],CultureInfo.InvariantCulture),Cost=parts.ToDictionary(p=>p[0],p=>int.Parse(p[1]))});
            }
        }
        return list.ToArray();
    }
}
internal static class Planner{
    static readonly int[] Threshold=Thresholds();
    static int[] Thresholds(){var t=new int[100];int sum=0;for(int i=1;i<99;i++){sum+=(int)Math.Floor(i+300*Math.Pow(2,i/7d));t[i+1]=sum/4;}return t;}
    internal static int Level(double xp){int n=1;while(n<99&&Threshold[n+1]<=xp)n++;return n;}
    internal static string Pretty(string id){return System.Text.RegularExpressions.Regex.Replace(id,"(?<=[a-z0-9])(?=[A-Z])"," ");}
    sealed class Option{internal Recipe Train,Goal;internal int Runs;internal double Time;internal bool Ready;}
    internal static string Advice(Snapshot s,string focus){
        var options=new List<Option>();var missing=new List<string>();var prerequisites=new List<string>();
        foreach(var group in Recipe.All.GroupBy(r=>r.Skill)){
            if(focus!="All skills" && focus!=group.Key)continue;
            var requirement=s.MissingUnlock(group.Key);
            if(requirement!=null){prerequisites.Add(group.Key+": "+requirement);continue;}
            double xp;if(!s.XP.TryGetValue(group.Key,out xp))continue;
            int lv=Level(xp);
            var future=group.Where(r=>r.Level>lv && r.Level<Threshold.Length).OrderBy(r=>r.Level).ToList();
            if(future.Count==0)continue;
            int target=future[0].Level;
            var targets=future.TakeWhile(r=>r.Level==target).ToArray();
            var plans=new List<Option>();
            foreach(var train in group.Where(r=>r.Level<=lv && r.Xp>0 && r.Seconds>0)){
                int runs=(int)Math.Ceiling((Threshold[target]-xp)/train.Xp);
                if(runs<1 || train.Cost.Any(c=>Stock(s,c.Key)<(long)runs*c.Value))continue;
                var ready=targets.FirstOrDefault(t=>t.Cost.All(c=>{
                    int spent;train.Cost.TryGetValue(c.Key,out spent);
                    return Stock(s,c.Key)-(long)runs*spent>=c.Value;
                }));
                plans.Add(new Option{Train=train,Goal=ready??targets[0],Runs=runs,Time=runs*train.Seconds,Ready=ready!=null});
            }
            if(plans.Count>0)options.Add(plans.OrderByDescending(p=>p.Ready).ThenBy(p=>p.Time).First());
            else{
                var choices=group.Where(r=>r.Level<=lv && r.Xp>0 && r.Cost.Count>0).Select(r=>{
                    long n=(long)Math.Ceiling((Threshold[target]-xp)/r.Xp);
                    var deficits=r.Cost.Select(c=>new {Item=c.Key,Quantity=Math.Max(0L,n*c.Value-Stock(s,c.Key))}).Where(c=>c.Quantity>0).ToArray();
                    return new {Recipe=r,Runs=n,Deficits=deficits, Coverage=r.Cost.Min(c=>Math.Min(1d,Stock(s,c.Key)/(double)(n*c.Value)))};
                }).OrderByDescending(a=>a.Coverage).ThenBy(a=>a.Deficits.Length).ThenBy(a=>a.Runs*a.Recipe.Seconds).FirstOrDefault();
                if(choices!=null)missing.Add(String.Format("{0} {1}: {2:N0} x {3}. Still needed: {4}.",group.Key,target,choices.Runs,choices.Recipe.Name,String.Join(", ",choices.Deficits.Select(c=>c.Quantity.ToString("N0")+" "+Pretty(c.Item)))));
            }
        }
        var b=new StringBuilder();
        b.AppendLine("STOCKED ROUTES TO YOUR NEXT RECIPE UNLOCK").AppendLine();
        int rank=0;
        foreach(var p in options.OrderByDescending(p=>p.Ready).ThenBy(p=>p.Time).Take(5)){
            b.AppendFormat("{0}. {1} {2}  |  {3}\r\n",++rank,p.Train.Skill,p.Goal.Level,p.Goal.Name);
            b.AppendFormat("    Do {0:N0} x {1}  |  approx. {2}\r\n",p.Runs,p.Train.Name,Duration(p.Time));
            if(p.Train.Cost.Count>0)b.Append("    Uses ").AppendLine(String.Join(", ",p.Train.Cost.Select(c=>((long)c.Value*p.Runs).ToString("N0")+" "+Pretty(c.Key))));
            b.AppendLine(p.Ready?"    Enough inputs remain for the unlocked recipe.":"    Further inputs may be needed for the unlocked recipe.").AppendLine();
        }
        if(rank==0 && (focus=="All skills" || !SkillMilestones.Skills.Contains(focus)))b.AppendLine("No single stocked recipe reaches the next modeled unlock.").AppendLine();
        if(missing.Count>0){b.AppendLine("ROUTES THAT NEED MORE MATERIALS");foreach(string line in missing.Take(6))b.AppendLine(line);b.AppendLine();}
        if(prerequisites.Count>0){b.AppendLine("LOCKED SKILLS");foreach(var text in prerequisites)b.AppendLine(text);b.AppendLine();}
        SkillMilestones.Append(b,s,focus);
        b.Append("Save estimates use base XP and intervals. Routes each use one recipe and your unlocked bank stacks. Ranking favors an unlock you can immediately use, then the shortest training time. Quests, gathering, trade-offs between competing goals, and material resale are outside this estimate.");
        return b.ToString();
    }
    static long Stock(Snapshot s,string item){long n;return !s.Locked.Contains(item)&&s.Items.TryGetValue(item,out n)?n:0;}
    static string Duration(double seconds){return seconds<60?seconds.ToString("0")+" sec":seconds<3600?(seconds/60).ToString("0.#")+" min":(seconds/3600).ToString("0.#")+" hr";}
}
