using System;

namespace Beg1nnnerOS.Features;

internal sealed class SupportGate
{
    internal const string CreatorId="160084618";
    internal static bool IsCreator(string id,string room,string source,string channel) =>
        id==CreatorId && !string.IsNullOrEmpty(channel) && room==channel &&
        (string.IsNullOrEmpty(source)||source==channel);
    internal static bool Basic(string command)=>command is "version" or "status" or "help" or "support";
    internal static bool Extended(string command)=>command is "errors" or "performance" or "doctor" or "report";
    private long until,request,report,next,nextRequest,nextReport;
    public string Channel {get; private set;}="";
    public void Clear(){Channel="";until=request=report=0;}
    public bool Active(string channel,long now)=>Channel==channel && now<until;
    public bool Requested(string channel,long now)=>Channel==channel && now<request;
    public bool Report(string channel,long now)=>Active(channel,now) && now<report;
    public int Seconds(long now)=>(int)Math.Max(0,(until-now+999)/1000);
    public bool Grant(string channel,long now)
    {
        if(!Requested(channel,now))return false;
        request=0;
        until=now+1800000;
        return true;
    }
    public bool Consume(string channel,long now)
    {
        if(!Report(channel,now))return false;
        report=0;
        return true;
    }
    public string Check(string command,string channel,long now)
    {
        if(now<next)return "limit";
        next=now+5000;
        if(!Basic(command)&&!Extended(command))return "unknown";
        if(Extended(command)&&!Active(channel,now))return "denied";
        if(command=="support"&&!Active(channel,now)){
            if(now<nextRequest)return "limit";
            Channel=channel;
            request=now+120000;
            nextRequest=now+120000;
        }
        if(command=="report"){
            if(now<nextReport)return "limit";
            report=now+120000;
            nextReport=now+120000;
        }
        return "ok";
    }
}
