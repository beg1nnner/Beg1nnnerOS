using Xunit;
using System.Text.Json.Nodes;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Features;
public class Regression
{
    [Theory]
    [InlineData("1ч30м",5400)]
    [InlineData("5s",5)]
    [InlineData("24h",86400)]
    [InlineData("90",5400)]
    [InlineData("25h",null)]
    [InlineData("10mistake",null)]
    [InlineData("999999999999999999999",null)]
    public void Timer(string token,int? expected) => Assert.Equal(expected,Timers.ParseDuration(token));

    [Fact]
    public void ProfileIsolation()
    {
        var dir = Directory.CreateTempSubdirectory();
        try {
            var p=Path.Combine(dir.FullName,"settings.json");
            File.WriteAllText(p,"""{"announce":{"tg_token":"marker"},"pro":{"cloud":{"password":"marker"}}}""");
            Profiles.Create(dir.FullName,"Test",dir.FullName);
            var copy=Path.Combine(Profiles.PathFor(dir.FullName,"Test"),"settings.json");
            Assert.False(File.Exists(copy)&&File.ReadAllText(copy).Contains("marker"));
            Assert.Contains("marker",File.ReadAllText(p));
            File.WriteAllText(p,"[]");
            Assert.Empty(new JsonStore(p).Data);
        } finally {dir.Delete(true);}
    }
}

public class DataContracts
{
    [Fact]
    public void BackupRedaction()
    {
        var settings=JsonNode.Parse("""{"announce":{"tg_token":"marker1","dc_webhook":"marker2","text":"keep"},"pro":{"cloud":{"password":"marker3"}}}""");
        Backup.ClearSecrets(settings);
        Assert.DoesNotContain("marker",settings.ToJsonString());
        Assert.Equal("keep",settings.Str("announce.text"));
    }

    [Theory]
    [InlineData(2_000_000,true)]
    [InlineData(4_000_000,false)]
    public async Task CoverBound(int length,bool success)
    {
        using var s=new MemoryStream(new byte[length]);
        var bytes=await Beg1nnnerOS.Web.WebServer.ReadCover(s,CancellationToken.None);
        Assert.Equal(success,bytes!=null);
        Assert.True(s.Position <= 2_000_001);
    }

    [Theory]
    [InlineData(27,30)]
    [InlineData(2,120)]
    [InlineData(65,180)]
    public void MetadataAndPosition(int pos,int duration)
    {
        var original=new Track { Vid="ym:1",Cover="test",Artist="artist",Channel="channel",Duration=duration };
        var t=original.Clone();
        t.Fallback=true; t.ResumeAt=pos;
        Assert.Equal((double)pos,Music.StartPosition(t));
        Assert.Equal(original.Cover,Music.CoverOf(t));
        Assert.Equal(original.Artist,t.Artist);
        Assert.Equal(original.Channel,t.Channel);
        Assert.False(original.Fallback);
    }

    [Fact]
    public void NoUnwantedInterrupt()
    {
        Assert.False(Music.ShouldInterrupt(true,true,0,"auto"));
        Assert.False(Music.ShouldInterrupt(false,true,0,"manual"));
        Assert.False(Music.ShouldInterrupt(false,false,0,"auto"));
        Assert.True(Music.ShouldInterrupt(false,true,0,"auto"));
    }

    [Fact]
    public void FailedCommitKeepsPreviousObject()
    {
        var dir=Directory.CreateTempSubdirectory();
        try {
            var path=Path.Combine(dir.FullName,"x.json");
            var store=new JsonStore(path);
            store.Data["old"]=true; store.Save();
            Directory.CreateDirectory(path+".tmp");
            Assert.ThrowsAny<Exception>(()=>store.Commit(new JsonObject()));
            Assert.True(store.Data.Bool("old"));
            Assert.True(new JsonStore(path).Data.Bool("old"));
        } finally {dir.Delete(true);}
    }
}

public class Settlement
{
    [Theory]
    [InlineData(29,false)]
    [InlineData(30,true)]
    [InlineData(31,true)]
    public void Threshold(double seconds,bool expected)
    {
        var t=new Track { Pay="pending" };
        Assert.Equal(expected,Music.ShouldConfirm(t,false,seconds));
        Assert.False(Music.ShouldConfirm(t,true,seconds));
        t.Pay="settling";
        Assert.False(Music.ShouldConfirm(t,false,seconds));
    }

    [Fact]
    public async Task LostReplyRechecksBeforeRetry()
    {
        string state="UNFULFILLED";
        int writes=0, reads=0;
        var ok=await Rewards.Reconcile("CANCELED",()=>{reads++;return Task.FromResult(state);},
            ()=>{writes++;state="CANCELED";throw new IOException();},_=>Task.CompletedTask,_=>{});
        Assert.True(ok);
        Assert.Equal(1,writes);
        Assert.Equal(2,reads);
        Assert.True(await Rewards.Reconcile("CANCELED",()=>Task.FromResult(state),
            ()=>{writes++;return Task.CompletedTask;},_=>Task.CompletedTask,_=>{}));
        Assert.Equal(1,writes);
    }

    [Fact]
    public async Task UnavailableNeverClaimsSuccess()
    {
        int writes=0;
        foreach (var state in new[]{"","FULFILLED"})
            Assert.False(await Rewards.Reconcile("CANCELED",()=>Task.FromResult(state),
                ()=>{writes++;return Task.CompletedTask;},_=>Task.CompletedTask,_=>{}));
        Assert.Equal(0,writes);
        Assert.False(await Rewards.Reconcile("CANCELED",()=>Task.FromResult("UNFULFILLED"),
            ()=>{writes++;throw new IOException();},_=>Task.CompletedTask,_=>{}));
        Assert.Equal(3,writes);
    }
}
