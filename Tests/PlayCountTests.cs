using Beg1nnnerOS.Core;
using System.Text.Json;
using Xunit;

public class PlayCountTests
{
    [Fact]
    public void RetryRestartAndUtcRollover()
    {
        var c=new PlayCounts();
        c.Record(15);
        var pending=Assert.Single(c.Pending(15));
        c.Record(15);
        c.Acknowledge(pending.Key,pending.Value);
        Assert.Equal(2,Assert.Single(c.Pending(15)).Value);
        c.Acknowledge(15,2);
        Assert.Empty(c.Pending(15));
        var restored=JsonSerializer.Deserialize<PlayCounts>(JsonSerializer.Serialize(c));
        restored.Record(16);
        Assert.Equal(2,restored.Pending(16).Length);
        Assert.Equal(16,Assert.Single(restored.Pending(22)).Key);
        Assert.Empty(restored.Pending(23));
    }
}
