using Beg1nnnerOS.Features;
using Xunit;

public class YtDownloadTests
{
    [Fact]
    public void RetryOnlyConfirmedAudioOnce()
    {
        const string error="unable to download video data: HTTP Error 403: Forbidden";
        var job=new YtJob("sample") {Id="abcdefghijk"};
        Assert.False(YtDlp.RetryAudio(error,true,false,job));
        job.InfoTcs.SetResult(new Track {Vid=job.Id});
        Assert.True(YtDlp.RetryAudio(error,true,false,job));
        Assert.False(YtDlp.RetryAudio(error,false,false,job));
        Assert.False(YtDlp.RetryAudio(error,true,true,job));
        foreach(var reason in new[]{"HTTP Error 429","private video","confirm your age","not a bot","copyright","members-only"})
            Assert.False(YtDlp.RetryAudio(reason+" HTTP Error 403",true,false,job));
        job.Cancel();
        Assert.False(YtDlp.RetryAudio(error,true,false,job));
    }
}
