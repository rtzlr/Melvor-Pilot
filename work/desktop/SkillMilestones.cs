using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

internal static class SkillMilestones {
    sealed class Milestone {
        internal int Level;
        internal string Name;
    }

    static readonly Dictionary<string,List<Milestone>> milestones = Load();
    internal static IEnumerable<string> Skills { get { return milestones.Keys; } }

    static Dictionary<string,List<Milestone>> Load() {
        var result = new Dictionary<string,List<Milestone>>();
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("milestones.tsv"))) {
            string line;
            while ((line=reader.ReadLine())!=null) {
                var row=line.Split('\t');
                List<Milestone> list;
                if (!result.TryGetValue(row[0],out list)) result.Add(row[0],list=new List<Milestone>());
                list.Add(new Milestone {Level=int.Parse(row[1]),Name=row[2]});
            }
        }
        return result;
    }

    internal static void Append(StringBuilder text, Snapshot save, string focus) {
        var selected=Skills.Where(skill=>focus=="All skills" || skill==focus).OrderBy(skill=>skill).ToList();
        if(selected.Count==0) return;
        text.AppendLine("SKILL MILESTONES FROM YOUR SAVE");
        foreach(string skill in selected) {
            double xp;
            if(!save.XP.TryGetValue(skill,out xp)) continue;
            int level=Planner.Level(xp);
            text.Append(skill).Append(" ").Append(level).Append("  |  ");
            string gate=save.MissingUnlock(skill);
            if(gate!=null) { text.AppendLine("Locked. "+gate); continue; }
            var options=milestones[skill];
            var next=options.Where(m=>m.Level>level).OrderBy(m=>m.Level).FirstOrDefault();
            if(next!=null)
                text.Append("Next level milestone: ").Append(next.Name).Append(" at ").Append(next.Level).Append(". ");
            else
                text.Append(level==99?"Level cap reached. ":"All catalogued level requirements reached. ");
            if(focus!="All skills") {
                var current=options.Where(m=>m.Level<=level).OrderByDescending(m=>m.Level).FirstOrDefault();
                if(current!=null) text.Append("Current level qualifies for ").Append(current.Name).Append(". ");
            }
            text.AppendLine();
        }
        text.AppendLine("Milestones use base level requirements. Use live mode to check available actions, current equipment, materials and passive slots.").AppendLine();
    }
}
