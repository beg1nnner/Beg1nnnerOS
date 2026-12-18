using Xunit;
using System.Text.Json.Nodes;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Web;

public class RuntimeTests
{
    [Fact]
    public void DeltasPreserveUnchangedFields()
    {
        var old = JsonNode.Parse("""{"music":{"queue":[1,2],"pos":1},"ready":{"online":true}}""").AsObject();
        var next = JsonNode.Parse("""{"music":{"queue":[1,2],"pos":2},"ready":{}}""").AsObject();
        var diff=WebServer.Changes(old,next);
        Assert.Null(diff.At("music.queue"));
        Assert.Equal(2,diff.Int("music.pos"));
        Assert.IsType<JsonObject>(diff.At("ready.$replace"));
        Assert.Empty(WebServer.Changes(next,next));
    }

    [Theory]
    [InlineData("settings.json","announce.tg_token")]
    [InlineData("settings.json","pro.cloud.password")]
    [InlineData("tokens.json","access_token")]
    [InlineData("bot_tokens.json","refresh_token")]
    [InlineData("remote.json","token")]
    public void SecretsRoundTrip(string file,string key)
    {
        var obj=new JsonObject();
        obj.Set(key,"private-marker");
        var raw=ProfileSecrets.Encode(file,obj);
        Assert.DoesNotContain("private-marker",raw);
        Assert.Equal("private-marker",obj.Str(key));
        Assert.Equal("private-marker",JsonNode.Parse(ProfileSecrets.Portable(file,raw)).Str(key));
    }

    [Fact]
    public void SettingsCanRecoverAfterDamage()
    {
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var path=Path.Combine(temp.FullName,"settings.json");
            var store=new JsonStore(path);
            store.Data.Set("ui.test",1);store.Save();
            store.Data.Set("ui.test",2);store.Save();
            File.WriteAllText(path,"{");
            Assert.Equal(1,new JsonStore(path).Data.Int("ui.test"));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void LogDrains()
    {
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var log=new ActionLog(temp.FullName);
            for (var i=0;i<500;i++)log.Add("test",i.ToString());
            log.Finish();
            Assert.Equal(500,File.ReadAllLines(Path.Combine(temp.FullName,"application.log")).Length);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void ChatConsistency()
    {
        var stats=new Stats(":memory:");
        for(int i=0;i<200;i++)stats.Chat("test","User","one","Test entry");
        stats.Flush();
        stats.Check();
        Assert.Equal("OK",stats.Integrity);
        Assert.Equal(200L,Convert.ToInt64(stats.TopChat("stream","one")[0][1]));
    }
}
