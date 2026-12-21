using Xunit;
using System.Text.Json;
using Beg1nnnerOS.Core;

public class InsightsTests
{
    [Fact]
    public void StreamAndViewerUseLocalHistory()
    {
        var db=new Stats(":memory:");
        var start=ActionLog.Now-80;
        db.StreamSample("older",start-600,"Old","x",1);
        db.StreamEnded("older");
        db.StreamSample("current",start,"Now","x",5);
        db.Chat("alice","Alice","current","!play hi");
        db.Chat("alice","Alice","current","!play");
        db.Played("current","v","Artist - Song","","","Alice","alice",100,false);
        db.Flush();
        var info=JsonSerializer.SerializeToElement(db.StreamDetails("current")).GetProperty("insights");
        var p=JsonSerializer.SerializeToElement(db.Passport("@ALICE"));
        Assert.Equal(2,info.GetProperty("commands")[0][1].GetInt32());
        Assert.Equal(1,info.GetProperty("minutes")[0][0].GetInt32());
        Assert.Equal("Artist",info.GetProperty("artists")[0][0].GetString());
        Assert.Equal("older",info.GetProperty("previous").GetProperty("id").GetString());
        Assert.Equal(2,p.GetProperty("messages").GetInt32());
        Assert.Null(db.Passport("unknown"));
    }
}
