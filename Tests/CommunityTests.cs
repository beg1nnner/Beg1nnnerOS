using Beg1nnnerOS.Core;
using System.Text.Json;
using Xunit;
public class CommunityTests
{
    [Fact]
    public void CountDuringUploadAndRestart()
    {
        var c=new CommunityCounts();
        c.Record(15,Metric.Message);
        var p=Assert.Single(c.Pending(15));
        c.Record(15,Metric.Command);
        c.Accept(15,p.Value);
        c.Record(15,Metric.Passport);
        Assert.Equal(new CommunityCounts.Count(1,1,1),Assert.Single(c.Pending(15)).Value);
        var restored=JsonSerializer.Deserialize<CommunityCounts>(JsonSerializer.Serialize(c));
        Assert.Single(restored.Pending(21));
        Assert.Empty(restored.Pending(22));
    }
}
