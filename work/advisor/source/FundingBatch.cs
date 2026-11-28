using System;
using System.IO;
using System.Text.Json;

internal sealed record FundingBatch(string Purpose,string Route,double Baseline,double Target)
{
    const string FileName="funding-batch.json";
    sealed record Checkpoint(string Focus,FundingBatch Batch);
    static Checkpoint current;

    internal static void Load(string focus)
    {
        var batch=Decode(focus,RuntimeState.ReadProfile(FileName));
        current=batch==null?null:new(focus,batch);
    }

    internal static FundingBatch Decode(string focus,string text)
    {
        if(text.Length==0 || text.Length>4096) return null;
        try {
            var saved=JsonSerializer.Deserialize<Checkpoint>(text);
            if(saved?.Focus==focus && saved.Batch is { } batch &&
                double.IsFinite(batch.Target) && batch.Target>0 && double.IsFinite(batch.Baseline))
                return batch;
        } catch(JsonException) { }
        return null;
    }

    internal string Encode(string focus)=>JsonSerializer.Serialize(new Checkpoint(focus,this));

    internal static FundingBatch For(string purpose)=>current?.Batch is { } batch && batch.Purpose==purpose?batch:null;

    internal static void Save(string focus,FundingBatch batch)
    {
        if(current?.Focus==focus && current.Batch==batch) return;
        current=new(focus,batch);
        Write(batch.Encode(focus));
    }

    internal static void Clear()
    {
        current=null;
        Write("");
    }

    static void Write(string data)
    {
        try { RuntimeState.WriteProfile(FileName,data); }
        catch(IOException) { RuntimeState.Log("Could not save funding progress."); }
        catch(UnauthorizedAccessException) { RuntimeState.Log("Could not save funding progress."); }
    }
}
