using System;

namespace Beg1nnnerOS.Features;

internal static class PlaybackPolicy
{
    internal static double Fade(double limit,double current,double next,double difference)
    {
        if(limit<=0 || current<6 || next is >0 and <6) return 0;
        var shorter=next>0?Math.Min(current,next):current;
        var length=Math.Min(limit,shorter*0.10);
        return Math.Round(length*Math.Clamp(1-Math.Abs(difference)/24,0.5,1),2);
    }

    internal static int Window(double seconds,double duration,double remaining,bool busy)
    {
        if(busy) return 1;
        var n=seconds>=15?3:seconds<3?1:2;
        if(duration is >0 and <60 || remaining>0 && remaining<seconds*2+8) n++;
        return Math.Min(n,4);
    }
}
