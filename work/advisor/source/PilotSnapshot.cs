using System;
using System.Collections.Generic;
using System.Linq;

internal static class PilotSnapshot
{
    internal enum Status { WrongProtocol, WrongBuild, MissingState, Ready }

    internal static Status Read(string[] lines, string protocol, string build, string pairId,
        out Dictionary<string,string> fields)
    {
        fields=new Dictionary<string,string>(StringComparer.Ordinal);
        if(lines.Length==0 || lines[0]!=protocol) return Status.WrongProtocol;

        foreach(string line in lines.Skip(1))
        {
            int separator=line.IndexOf('=');
            if(separator>0) fields[line.Substring(0,separator)]=line.Substring(separator+1);
        }

        string actualBuild, actualPairId, state;
        if(pairId.Length==0 || !fields.TryGetValue("ModBuild",out actualBuild) || actualBuild!=build ||
            !fields.TryGetValue("PairId",out actualPairId) || actualPairId!=pairId)
            return Status.WrongBuild;
        if(!fields.TryGetValue("State",out state) || string.IsNullOrWhiteSpace(state))
            return Status.MissingState;
        return Status.Ready;
    }

    internal static string Write(string header, IEnumerable<KeyValuePair<string,string>> fields)
    {
        return header+string.Join("\n",fields.Select(field=>field.Key+"="+SingleLine(field.Value)));
    }

    internal static string SingleLine(string value)
    {
        return (value??"").Replace("\r"," ").Replace("\n"," ");
    }
}
