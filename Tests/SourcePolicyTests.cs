using Beg1nnnerOS.Features;
using Xunit;

public class SourcePolicyTests
{
    static YandexTrack Song(string artist,int seconds) =>
        new("1",artist+" — Помоги мне",seconds,"",true,artist);

    [Fact]
    public void Fallback()
    {
        var right=Song("Бета",182);
        var wrong=Song("Альфа",272);
        Assert.Same(right,SourcePolicy.Match(new[]{wrong,right},"Помоги мне","",180));
        Assert.Same(right,SourcePolicy.Match(new[]{Song("Альфа",180),right},"Бета - Помоги мне","",180));
        Assert.Null(SourcePolicy.Match(new[]{Song("Альфа",181),right},"Помоги мне","",180));
        Assert.Null(SourcePolicy.Match(new[]{right},"Помоги мне","Альфа",180));
        Assert.Null(SourcePolicy.Match(new[]{right},"Другая песня","Бета",180));
        Assert.Null(SourcePolicy.Match(new[]{right with {Variant="Remix"}},"Помоги мне","",180));
        Assert.Null(SourcePolicy.Match(Enumerable.Repeat(wrong,10).Append(right),"Помоги мне","",180));
        Assert.Same(right,SourcePolicy.Match(Enumerable.Repeat(wrong,9).Append(right),"Помоги мне","",180));
    }
    [Fact]
    public void Errors()
    {
        var text=SourcePolicy.Diagnostic("WARNING: test\nERROR:\nHTTP Error 503\nhttps://example.org/?token=PRIVATE",1);
        Assert.Contains("503",text);
        Assert.DoesNotContain("PRIVATE",text);
        Assert.DoesNotContain("PRIVATE",SourcePolicy.Diagnostic("ERROR: Cookie: PRIVATE",1));
        Assert.True(SourcePolicy.Transient(YtDlp.Explain(SourcePolicy.Diagnostic("ERROR:",1))));
        Assert.Contains("17",SourcePolicy.Diagnostic("ERROR:\n",17));
        Assert.True(SourcePolicy.Transient(YtDlp.Explain(text)));
        Assert.True(SourcePolicy.Transient(YtDlp.Explain("connection reset")));
        Assert.True(SourcePolicy.Transient(YtDlp.Explain("timed out")));
        foreach(var msg in new[]{"private video","HTTP Error 429","not a bot","certificate verify failed","copyright","HTTP Error 403"})
            Assert.False(SourcePolicy.Transient(YtDlp.Explain(msg)));
    }
}
