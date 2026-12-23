using System.Collections.Generic;
using System.Linq;
namespace Beg1nnnerOS.Core;

internal enum Metric { Message, Command, Passport }
internal sealed class CommunityCounts
{
    internal sealed record Count(int Messages=0,int Commands=0,int Passports=0);
    public Dictionary<int,Count> Days {get;set;}=new();
    private readonly Dictionary<int,Count> sent=new();
    private void Trim(int today)
    {
        foreach(var day in Days.Keys.Where(x=>x<today-6||x>today).ToArray()){
            Days.Remove(day);
            sent.Remove(day);
        }
    }
    internal void Record(int day,Metric metric)
    {
        var c=Days.GetValueOrDefault(day)??new Count();
        Days[day]=metric switch {
            Metric.Message when c.Messages<5000000=>c with {Messages=c.Messages+1},
            Metric.Command when c.Commands<1000000=>c with {Commands=c.Commands+1},
            Metric.Passport when c.Passports<86400=>c with {Passports=c.Passports+1},
            _=>c
        };
    }
    internal KeyValuePair<int,Count>[] Pending(int today)
    {
        Trim(today);
        return Days.Where(p=>p.Value!=sent.GetValueOrDefault(p.Key)).OrderBy(p=>p.Key).ToArray();
    }
    internal void Accept(int day,Count value)=>sent[day]=value;
}
