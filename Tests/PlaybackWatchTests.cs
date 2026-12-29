using Xunit;
using Beg1nnnerOS.Features;
public class PlaybackWatchTests
{
    [Fact]
    public void StallOnlyAfterContinuousObservation()
    {
        var w=new PlaybackWatch();
        var t=new object();
        for(int i=0;i<70;i++)
            Assert.Equal(i==15,w.Stalled(t,1,false,i>=16 && i<40,i<40?0:i,i*1000));
        Assert.False(w.Stalled(t,1,false,false,69,99000));
        Assert.False(w.Stalled(t,2,true,false,69,100000));
        for(int i=1;i<=15;i++)Assert.Equal(i==15,w.Stalled(t,2,true,false,69,100000+i*1000));
    }
}
