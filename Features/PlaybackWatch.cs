using System;

namespace Beg1nnnerOS.Features;

internal sealed class PlaybackWatch
{
    private object current;
    private double position;
    private long since, last;
    private int generation;
    private bool obs;

    internal bool Stalled(object track,int gen,bool browser,bool inactive,double pos,long now)
    {
        if(track==null || inactive || !double.IsFinite(pos))
        {
            current=null;
            return false;
        }
        // A sleeping PC or blocked UI loop is not evidence that the audio stopped.
        if(current!=track || generation!=gen || obs!=browser || now-last>4000 || Math.Abs(position-pos)>=0.1)
        {
            current=track; generation=gen; obs=browser; position=pos; since=now;
        }
        last=now;
        if(now-since<15000)return false;
        current=null;
        return true;
    }
}
