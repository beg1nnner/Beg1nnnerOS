using Xunit;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Features;

public class EnhancedTests
{
    [Fact]
    public void PortraitAndRarity()
    {
        const string url="https://static-cdn.jtvnw.net/avatar.png";
        var user=new System.Text.Json.Nodes.JsonObject { ["login"]="Alice",["profile_image_url"]=url };
        Assert.Equal(url,Hub.AvatarUrl(user,"alice"));
        Assert.Empty(Hub.AvatarUrl(user,"bob"));
        user["profile_image_url"]="https://example.org/avatar.png";
        Assert.Empty(Hub.AvatarUrl(user,"alice"));
        var p=new Stats.ViewerCard("alice",null,null,0,0,new(),0,0,Array.Empty<string>(),"");
        Assert.Equal("Обычная",p.rarity);
        Assert.Equal(1,(p with {orders=10}).tier);
        Assert.Equal(2,(p with {orders=10,streams=25}).tier);
        Assert.Equal(3,(p with {orders=10,streams=25,messages=100}).tier);
        Assert.Equal("Легендарная",(p with {orders=10,streams=25,messages=500}).rarity);
    }

    [Fact]
    public void AdaptiveAudio()
    {
        Assert.Equal(0d,PlaybackPolicy.Fade(0,200,200,0));
        Assert.Equal(0d,PlaybackPolicy.Fade(4,200,4,0));
        Assert.Equal(4d,PlaybackPolicy.Fade(4,200,200,0));
        Assert.Equal(1d,PlaybackPolicy.Fade(4,20,180,12));
        Assert.Equal(1,PlaybackPolicy.Window(30,40,5,true));
        Assert.Equal(4,PlaybackPolicy.Window(30,40,5,false));
        Assert.Equal(1,PlaybackPolicy.Window(1,200,120,false));
    }
    [Fact]
    public void PassportPointsAndRecap()
    {
        var db=new Stats(":memory:");
        for(int i=1;i<=3;i++){
            string id=i.ToString();
            db.StreamSample(id,ActionLog.Now-500+i,"Test","Music",12);
            db.Chat("alice","Alice",id,"Hi");
            db.StreamEnded(id);
        }
        db.Played("3","id","Artist - Track","","","Alice","alice",100,false);
        db.Music("3","order","ok","alice","Alice","Artist - Track");
        db.Music("3","paid","ok","alice","Alice","Song",150);
        db.Music("3","refund","refunded","alice","Alice","Other",500);
        var p=db.Passport("ALICE");
        Assert.Equal(150L,p.points);
        Assert.Equal(1L,p.orders);
        Assert.Equal("Artist",p.artist);
        Assert.Contains("Первый заказ",p.badges);
        db.StreamSample("4",ActionLog.Now,"New","Music",10);
        Assert.Equal(3L,db.Passport("alice").streams);
        var png=Recap.Render(db.SummaryData("3"));
        Assert.Equal(new byte[]{137,80,78,71},png.Take(4).ToArray());
    }
}
