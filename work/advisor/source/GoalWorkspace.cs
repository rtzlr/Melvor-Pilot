using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class GoalWorkspace
{
    internal const string QueueFile="goal-queue.txt", ProgressFile="goal-progress.txt";
    internal const string HistoryFile="goal-history.txt", PreviewRequest="queue-preview-request.txt", PreviewResult="queue-preview-result.txt";
    internal const int MaxEntries=100;
    const string QueueOnlyHeader="QueueOnly=1", SettingsHeader="QueueSettings=";
    internal static readonly string[] Kinds={"Purchase","Skill level","Item stock","Gather more","Action count","Upgrade materials",
        "Guild points","Guild rank","Recipe unlock","Quest preparation","Thieving loot"};
    internal static readonly string[] StopKinds={"","Minutes","Bank stock","Skill level","Stock remaining"};
    internal static readonly string[] ConditionKinds={"","Bank stock","Skill level"};
    internal static readonly string[] FinishModes={"Default","Idle","Progression","Fallback goal"};

    internal sealed class Entry
    {
        internal readonly string Id,Kind,Target;
        internal readonly int Quantity;
        internal string Activity="", Condition="", ConditionTarget="", Stop="", StopTarget="";
        internal int ConditionAmount, StopAmount;
        internal bool SkipIfFalse;
        internal Entry(string id,string kind,string target,int quantity) { Id=id;Kind=kind;Target=target;Quantity=quantity; }
        internal Entry Copy(string id) {
            return new Entry(id,Kind,Target,Quantity) {Activity=Activity,Condition=Condition,ConditionTarget=ConditionTarget,
                ConditionAmount=ConditionAmount,Stop=Stop,StopTarget=StopTarget,StopAmount=StopAmount,SkipIfFalse=SkipIfFalse};
        }
        public override string ToString() {
            string result;
            switch(Kind) {
                case "Item stock": result="Stockpile "+Quantity.ToString("N0")+" "+Target; break;
                case "Gather more": result="Gather "+Quantity.ToString("N0")+" more "+Target; break;
                case "Skill level": result="Reach "+Target+" level "+Quantity.ToString("N0"); break;
                case "Purchase": result="Buy "+Target; break;
                case "Upgrade materials": result="Gather materials for "+Target; break;
                case "Action count": result="Run "+Target+" "+Quantity.ToString("N0")+" times"; break;
                default: result=Kind+"  |  "+Target+(Kind=="Quest preparation"||Kind=="Recipe unlock"?"":"  |  "+Quantity.ToString("N0")); break;
            }
            return Activity.Length==0?result:result+" using "+Activity;
        }
    }

    internal sealed class Settings
    {
        internal string Start="", Fallback="", Next="", End="Default", WhenBlocked="Default", Stop="", StopTarget="";
        internal int StopAmount;
        internal bool Repeat;
        internal string Origin="", Run="";
    }

    internal static string FileFor(string name,string saveId)
    {
        Guid guid;
        return Guid.TryParse(saveId,out guid) ? "profile-"+guid.ToString("N")+"-"+name : name;
    }
    internal static bool RuleMet(string kind,string target,int amount,long elapsedMs,Func<string,long?> stock,Func<string,long?> level)
    {
        if(kind.Length==0 || amount<1 && kind!="Stock remaining")return false;
        if(kind=="Minutes")return elapsedMs>=amount*60000L;
        if(kind=="Skill level")return level(target)>=amount;
        if(kind=="Bank stock")return stock(target)>=amount;
        return kind=="Stock remaining" && stock(target)<=amount;
    }

    internal static bool IsId(string text) { Guid id; return Guid.TryParseExact(text,"N",out id); }
    internal static string NamedFile(string id) { return IsId(id)?"named-queue-"+id+".txt":null; }
    internal static bool QueueOnly(string text) { return text.Split('\n').Take(2).Any(line=>line.TrimEnd('\r')==QueueOnlyHeader); }

    internal static List<Entry> Parse(string text)
    {
        var result=new List<Entry>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(string line in text.Split('\n').Where(x=>!x.StartsWith(SettingsHeader,StringComparison.Ordinal) &&
            x.TrimEnd('\r')!=QueueOnlyHeader).Take(MaxEntries)) {
            string[] f=line.TrimEnd('\r').Split('\t');
            int amount;
            if((f.Length!=4 && f.Length!=12) || !IsId(f[0]) || Array.IndexOf(Kinds,f[1])<0 ||
                String.IsNullOrWhiteSpace(f[2]) || f[2].Length>160 ||
                !Int32.TryParse(f[3],NumberStyles.None,CultureInfo.InvariantCulture,out amount) || amount<1 ||
                !ids.Add(f[0])) continue;
            var entry=new Entry(f[0],f[1],f[2],amount);
            if(f.Length==12) {
                entry.Activity=Token(f[4]);
                entry.Condition=Choice(f[5],ConditionKinds);
                entry.ConditionTarget=Token(f[6]);
                entry.ConditionAmount=Number(f[7]);
                entry.SkipIfFalse=f[8]=="1";
                entry.Stop=Choice(f[9],StopKinds);
                entry.StopTarget=Token(f[10]);
                entry.StopAmount=Number(f[11]);
            }
            result.Add(entry);
        }
        return result;
    }

    static int Number(string s) { int value;return int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out value)?value:0; }
    static string Choice(string value,string[] options) { return Array.IndexOf(options,value)>=0?value:options[0]; }
    static string Token(string value) { return value!=null && value.Length<=160 && value.All(c=>!char.IsControl(c))?value:""; }
    static string Id(string value) { return IsId(value)?value:""; }
    internal static Settings ReadSettings(string text)
    {
        var s=new Settings();
        string line=text.Split('\n').Take(2).FirstOrDefault(t=>t.StartsWith(SettingsHeader,StringComparison.Ordinal));
        var f=(line??"").TrimEnd('\r').Split('\t');
        if(f.Length<8 || f.Length>11)return s;
        s.End=Choice(f[0].Substring(SettingsHeader.Length),FinishModes);
        s.Start=Id(f[1]);s.Fallback=Id(f[2]);s.Next=Id(f[3]);s.Repeat=f[4]=="1";
        s.Stop=Choice(f[5],StopKinds);s.StopTarget=Token(f[6]);s.StopAmount=Number(f[7]);
        if(f.Length>=9)s.WhenBlocked=Choice(f[8],FinishModes);
        if(f.Length>=10)s.Origin=Id(f[9]);
        if(f.Length>=11)s.Run=Id(f[10]);
        return s;
    }

    internal static string Serialize(IEnumerable<Entry> entries,bool queueOnly=false,Settings settings=null)
    {
        string header=queueOnly?QueueOnlyHeader+"\n":"";
        if(settings!=null)
            header+=SettingsHeader+string.Join("\t",new[]{Choice(settings.End,FinishModes),Id(settings.Start),Id(settings.Fallback),Id(settings.Next),
                settings.Repeat?"1":"0",Choice(settings.Stop,StopKinds),Token(settings.StopTarget),settings.StopAmount.ToString(CultureInfo.InvariantCulture),Choice(settings.WhenBlocked,FinishModes),Id(settings.Origin),Id(settings.Run)})+"\n";
        return header+String.Join("\n",entries.Select(SerializeEntry));
    }

    internal static string SerializeEntry(Entry entry)
    {
        string result=string.Join("\t",new[]{entry.Id,entry.Kind,entry.Target,entry.Quantity.ToString(CultureInfo.InvariantCulture)});
        if(entry.Activity.Length==0 && entry.Condition.Length==0 && entry.Stop.Length==0)return result;
        return result+"\t"+string.Join("\t",new[]{Token(entry.Activity),Choice(entry.Condition,ConditionKinds),Token(entry.ConditionTarget),
            entry.ConditionAmount.ToString(CultureInfo.InvariantCulture),entry.SkipIfFalse?"1":"0",Choice(entry.Stop,StopKinds),
            Token(entry.StopTarget),entry.StopAmount.ToString(CultureInfo.InvariantCulture)});
    }

    internal static string ShareCode(IEnumerable<Entry> entries,bool only,Settings settings)
    {
        var portable=ReadSettings(Serialize(new Entry[0],only,settings));
        portable.Next=portable.Origin=portable.Run="";
        return "MPQ1:"+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Serialize(entries,only,portable)));
    }

    internal static string DecodeShareCode(string value)
    {
        if(value.Length>180000 || !value.StartsWith("MPQ1:",StringComparison.Ordinal))return null;
        try {
            var bytes=Convert.FromBase64String(value.Substring(5));
            return bytes.Length<=128*1024?new System.Text.UTF8Encoding(false,true).GetString(bytes):null;
        } catch(FormatException){return null;} catch(System.Text.DecoderFallbackException){return null;}
    }

    internal static List<Entry> CopyTemplate(IEnumerable<Entry> entries) { return entries.Select(e=>e.Copy(Guid.NewGuid().ToString("N"))).ToList(); }

    internal static List<Entry> CopyQueue(IEnumerable<Entry> entries,Settings settings)
    {
        var copy=new List<Entry>();
        var ids=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var entry in entries) {
            var next=entry.Copy(Guid.NewGuid().ToString("N"));
            ids.Add(entry.Id,next.Id);
            copy.Add(next);
        }
        Func<string,string> map=id=>{ string next;return ids.TryGetValue(id,out next)?next:""; };
        settings.Start=map(settings.Start);settings.Fallback=map(settings.Fallback);
        return copy;
    }
}
