using System.Collections.Generic;
using System.Linq;

namespace Beg1nnnerOS.Core;

// UTC totals survive a restart. A lost acknowledgement only repeats the same total.
internal sealed class PlayCounts
{
    public Dictionary<int,int> Days {get;set;}=new();
    private readonly Dictionary<int,int> sent=new();

    internal void Trim(int today)
    {
        foreach(var day in Days.Keys.Where(d=>d<today-6 || d>today).ToArray()){
            Days.Remove(day);
            sent.Remove(day);
        }
    }

    internal void Record(int today)
    {
        Trim(today);
        if(Days.GetValueOrDefault(today)<14400)Days[today]=Days.GetValueOrDefault(today)+1;
    }

    internal KeyValuePair<int,int>[] Pending(int today)
    {
        Trim(today);
        return Days.Where(p=>p.Value>sent.GetValueOrDefault(p.Key)).OrderBy(p=>p.Key).ToArray();
    }

    internal void Acknowledge(int day,int value)=>sent[day]=value;
}
