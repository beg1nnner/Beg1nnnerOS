using Xunit;
using Beg1nnnerOS.Features;
using Beg1nnnerOS.Pro;

public class FreeDrawTests
{
    [Fact]
    public void EveryEntryHasOneTicket()
    {
        Assert.Equal(1, new Giveaway.Entry { Sub = true }.Tickets);
        Assert.Equal(1, new Giveaway.Entry { Sub = false }.Tickets);
        Assert.False(typeof(Giveaway.Entry).GetProperty(nameof(Giveaway.Entry.Tickets))!.CanWrite);
    }

    [Fact]
    public void LegacyMonetaryContributionsAreRemoved()
    {
        var mixed = new ViewerWheel.VSector { Id = "mixed", Adjust = 10,
            Contribs = new() {
                new() { Source = "reward", Points = 7 },
                new() { Source = "donation", Points = 100 }
            }
        };
        var obsolete = new ViewerWheel.VSector { Id = "obsolete",
            Contribs = new() { new() { Source = "donation", Points = 500 } }
        };
        var unchanged = new ViewerWheel.VSector { Id = "unchanged",
            Contribs = new() { new() { Source = "reward", Points = 3 } }
        };
        var st = new ViewerWheel.VState {
            Status = "between", Round = 4, WinnerId = "obsolete",
            Sectors = new() { mixed, obsolete }, Out = new() { unchanged }
        };
        Assert.True(ViewerWheel.StripDonatedContributions(st));
        Assert.Equal("closed", st.Status);
        Assert.Equal(0, st.Round);
        Assert.Empty(st.WinnerId);
        Assert.Empty(st.Out);
        Assert.Equal(7L, mixed.Points);
        Assert.Contains(unchanged, st.Sectors);
        Assert.DoesNotContain(obsolete, st.Sectors);
        Assert.False(ViewerWheel.StripDonatedContributions(st));
    }
}
