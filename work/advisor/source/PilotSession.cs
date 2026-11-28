using System;
using System.IO;
using System.Text;

internal sealed class PilotSession : IDisposable
{
    internal const string Protocol = "MELVOR-AUTO/3";
    internal const string Build = "1.0.0";
    internal static readonly string PairId = typeof(PilotSession).Assembly.GetName().Name=="SkillAdvisor"
        ?typeof(PilotSession).Module.ModuleVersionId.ToString("N"):ReadEmbeddedPairId();
    internal static readonly string SnapshotHeader = Protocol+"\nModBuild="+Build+"\nPairId="+PairId+"\n";
    static string ReadEmbeddedPairId()
    {
        using(var stream=typeof(PilotSession).Assembly.GetManifestResourceStream("PilotPairId"))
        using(var reader=stream==null?null:new StreamReader(stream))
            return reader==null?"":reader.ReadToEnd().Trim();
    }
    internal const string FileName = "pilot-session.lock";
    readonly FileStream handle;
    internal readonly string Id = Guid.NewGuid().ToString("N");

    internal PilotSession(string path, bool startPaused, bool launchedGame=false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        handle = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete,
            4096, FileOptions.DeleteOnClose);
        try {
            byte[] contents = Encoding.ASCII.GetBytes(Id + (launchedGame ? (startPaused ? "S" : "L") : (startPaused ? "P" : "R")));
            handle.Write(contents, 0, contents.Length);
            handle.Flush();
        } catch {
            handle.Dispose();
            throw;
        }
    }

    internal static string Read(string path, out bool startPaused)
    {
        bool launchedGame;
        return Read(path,out startPaused,out launchedGame);
    }

    internal static string Read(string path, out bool startPaused,out bool launchedGame)
    {
        startPaused = false;
        launchedGame = false;
        try {
            using(var handle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using(var reader = new StreamReader(handle, Encoding.ASCII)) {
                if(handle.Length != 33) return "";
                string value = reader.ReadToEnd();
                Guid id;
                if(value.Length != 33 || !Guid.TryParseExact(value.Substring(0,32), "N", out id)
                    || "PRSL".IndexOf(value[32])<0) return "";
                startPaused = value[32]=='P' || value[32]=='S';
                launchedGame = value[32]=='L' || value[32]=='S';
                return value.Substring(0,32);
            }
        } catch(IOException) { return ""; }
        catch(UnauthorizedAccessException) { return ""; }
    }

    public void Dispose() { handle.Dispose(); }
}
