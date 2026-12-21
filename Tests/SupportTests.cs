using Beg1nnnerOS.Features;
using Xunit;

public class SupportTests
{
    [Fact]
    public void Identity()
    {
        Assert.True(SupportGate.IsCreator("160084618","42","","42"));
        Assert.False(SupportGate.IsCreator("beg1nnner","42","","42"));
        Assert.False(SupportGate.IsCreator("160084618","43","","42"));
        Assert.False(SupportGate.IsCreator("160084618","42","43","42"));
        Assert.False(SupportGate.IsCreator("160084618","","",""));
    }

    [Fact]
    public void Access()
    {
        var g=new SupportGate();
        Assert.Equal("denied",g.Check("errors","42",10));
        Assert.Equal("limit",g.Check("support","42",20));
        Assert.Equal("ok",g.Check("support","42",5010));
        Assert.False(g.Grant("43",5020));
        Assert.False(g.Grant("42",125010));
        Assert.Equal("ok",g.Check("support","42",125020));
        Assert.True(g.Grant("42",125030));
        Assert.True(g.Active("42",1925029));
        Assert.False(g.Active("42",1925030));
        Assert.Equal("ok",g.Check("report","42",131000));
        Assert.True(g.Consume("42",131001));
        Assert.False(g.Consume("42",131002));
        Assert.Equal("limit",g.Check("report","42",137000));
        Assert.Equal("ok",g.Check("report","42",252000));
        Assert.False(g.Consume("42",372000));
        Assert.Equal("unknown",g.Check("execute","42",373000));
        g.Clear();
        Assert.Equal("denied",g.Check("performance","42",380000));
    }
}
