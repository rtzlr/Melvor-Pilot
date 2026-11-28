using System;
using System.IO;
using System.Globalization;

internal static class RuntimeState
{
    internal static string PathFor(string file) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MelvorSkillAdvisor",file);

    internal static string Read(string file)
    {
        try { return File.ReadAllText(PathFor(file)).Trim(); }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    internal static long LegacyGoldFloor()=>long.TryParse(Read("gold-floor.txt"),NumberStyles.None,CultureInfo.InvariantCulture,out var value) ? value : 0;
    internal static AutomationOptions Options { get; private set; } = new();
    internal static long GoldFloor=>Options.GoldFloor;
    internal static long Spendable(long quantity,string currency) =>
        currency=="GoldPieces" ? Math.Max(0,quantity-GoldFloor) : quantity;
    static string previousOptions;
    static string profileId="";
    internal static void UseProfile(string saveId)
    {
        if(profileId==saveId) return;
        profileId=saveId;
        previousOptions=null;
    }
    internal static string ProfilePath(string file)=>PathFor(GoalWorkspace.FileFor(file,profileId));
    internal static string ReadProfile(string file)
    {
        try { return File.ReadAllText(ProfilePath(file)); }
        catch(IOException) { return ""; }
        catch(UnauthorizedAccessException) { return ""; }
    }
    internal static string ReadQueue()
    {
        return File.Exists(ProfilePath(GoalWorkspace.QueueFile)) ? ReadProfile(GoalWorkspace.QueueFile) : Read(GoalWorkspace.QueueFile);
    }
    internal static void WriteProfile(string file,string text)
    {
        string destination=ProfilePath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        string temporary=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(temporary,text);
            File.Move(temporary,destination,true);
        } finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }
    internal static bool ReloadOptions()
    {
        string path=ProfilePath(AutomationOptions.FileName);
        if(!File.Exists(path)) path=PathFor(AutomationOptions.FileName);
        string text;
        try { text=File.ReadAllText(path); }
        catch(FileNotFoundException) { text=""; }
        catch(DirectoryNotFoundException) { text=""; }
        catch(IOException) { return false; }
        catch(UnauthorizedAccessException) { return false; }
        if(text==previousOptions) return false;
        Options=AutomationOptions.Parse(text,LegacyGoldFloor());
        previousOptions=text;
        return true;
    }

    internal static void Log(string message)
    {
        try
        {
            string path=PathFor("activity.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if(File.Exists(path) && new FileInfo(path).Length>512*1024) File.Move(path,PathFor("activity.previous.log"),true);
            File.AppendAllText(path,$"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  {message.Replace('\n',' ').Replace('\r',' ')}{Environment.NewLine}");
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }
}
