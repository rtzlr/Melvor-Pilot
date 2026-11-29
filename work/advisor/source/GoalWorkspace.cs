using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class GoalWorkspace
{
    internal const string QueueFile="goal-queue.txt", ProgressFile="goal-progress.txt";
    internal const int MaxEntries=100;
    const string QueueOnlyHeader="QueueOnly=1";
    internal static readonly string[] Kinds={"Purchase","Skill level","Item stock","Guild points","Guild rank","Recipe unlock","Quest preparation","Thieving loot"};

    internal sealed class Entry
    {
        internal readonly string Id,Kind,Target;
        internal readonly int Quantity;
        internal Entry(string id,string kind,string target,int quantity) { Id=id;Kind=kind;Target=target;Quantity=quantity; }
        public override string ToString() { return Kind+"  |  "+Target+(Kind=="Purchase"||Kind=="Quest preparation"?"":"  |  "+Quantity.ToString("N0")); }
    }

    internal static string FileFor(string name,string saveId)
    {
        Guid guid;
        return Guid.TryParse(saveId,out guid) ? "profile-"+guid.ToString("N")+"-"+name : name;
    }

    internal static List<Entry> Parse(string text)
    {
        var result=new List<Entry>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(string line in text.Split('\n').Skip(QueueOnly(text)?1:0).Take(MaxEntries)) {
            string[] f=line.TrimEnd('\r').Split('\t');
            int amount;
            Guid id;
            if(f.Length!=4 || !Guid.TryParseExact(f[0],"N",out id) || Array.IndexOf(Kinds,f[1])<0 ||
                String.IsNullOrWhiteSpace(f[2]) || f[2].Length>160 ||
                !Int32.TryParse(f[3],NumberStyles.None,CultureInfo.InvariantCulture,out amount) || amount<1 ||
                !ids.Add(f[0])) continue;
            result.Add(new Entry(f[0],f[1],f[2],amount));
        }
        return result;
    }

    internal static bool QueueOnly(string text)
    {
        return text==QueueOnlyHeader || text.StartsWith(QueueOnlyHeader+"\n",StringComparison.Ordinal) ||
            text.StartsWith(QueueOnlyHeader+"\r\n",StringComparison.Ordinal);
    }

    internal static string Serialize(IEnumerable<Entry> entries,bool queueOnly=false)
    {
        return (queueOnly?QueueOnlyHeader+"\n":"")+
            String.Join("\n",entries.Select(e=>e.Id+"\t"+e.Kind+"\t"+e.Target+"\t"+e.Quantity.ToString(CultureInfo.InvariantCulture)));
    }

    internal static List<Entry> CopyTemplate(IEnumerable<Entry> entries)
    {
        return entries.Select(entry=>new Entry(Guid.NewGuid().ToString("N"),entry.Kind,entry.Target,entry.Quantity)).ToList();
    }
}
