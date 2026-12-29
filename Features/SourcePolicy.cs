using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Beg1nnnerOS.Features;

internal static class SourcePolicy
{
    // Do not store URLs, local paths, cookies or headers from subprocess output.
    internal static string Diagnostic(string text,int code)
    {
        var lines = text.Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();
        var i=Array.FindLastIndex(lines,x=>x.StartsWith("ERROR:",StringComparison.OrdinalIgnoreCase));
        var body=string.Join(" | ",lines.Skip(Math.Max(i,0)).Take(12));
        body=Regex.Replace(body,@"(?i)^ERROR:\s*(\|\s*)?","").Trim();
        if(body=="")
        {
            var context=string.Join(" | ",lines.Where(x=>x!="ERROR:").TakeLast(3));
            if(context!="") body=$"yt-dlp завершился без пояснения (код {code}) · "+context;
        }
        if(body=="") return $"yt-dlp завершился без пояснения (код {code})";
        body=Regex.Replace(body,@"(?i)(authorization|cookie|token|password|signature|api.key)\s*['""]?\s*[:=].*","[скрыто]");
        body=Regex.Replace(body,@"(?i)https?://\S+|[a-z]:\\[^|]+|/home/[^|]+","[…]");
        return body.Length>1200?body[..1200]:body;
    }

    internal static bool Transient(string message) =>
        message is "нет связи с YouTube" or "YouTube не ответил вовремя" or "временная ошибка сервера YouTube"
        || message.StartsWith("yt-dlp завершился без пояснения (код 1)",StringComparison.Ordinal)
        || message.StartsWith("соединение с YouTube обрывается",StringComparison.Ordinal);

    static string Norm(string s) => Regex.Replace((s??"").ToLowerInvariant().Replace('ё','е'),@"[^\p{L}\p{N}]+"," ").Trim();

    internal static YandexTrack Match(IEnumerable<YandexTrack> items,string query,string artist,int seconds)
    {
        if(Regex.IsMatch(query,@"(?i)\b(live|remix|cover|кавер|ремикс|концерт|караоке)\b")) return null;
        var parts=Regex.Split(query,@"\s+[-–—]\s+");
        var name=Norm(parts.Length>1?parts[0]:artist);
        var title=Norm(parts.Length>1?string.Join(" ",parts.Skip(1)):query);
        if(title=="") return null;
        var matches=new List<(YandexTrack track,double diff)>();
        foreach(var y in items.Where(x=>x.Available).Take(10))
        {
            if(!string.IsNullOrWhiteSpace(y.Variant)) continue;
            var who=Norm(y.Artists);
            var song=Norm(y.Title);
            if(who!="" && song.StartsWith(who+" ",StringComparison.Ordinal)) song=song[(who.Length+1)..];
            if(name!="" && who!=name && !y.Artists.Split(',').Any(x=>Norm(x)==name)) continue;
            if(song!=title && Norm(y.Title)!=title) continue;
            var diff=seconds>0 && y.Duration>0?Math.Abs((double)seconds-y.Duration):double.PositiveInfinity;
            if(seconds>0 && diff>Math.Max(25,seconds*.15)) continue;
            matches.Add((y,diff));
        }
        var best=matches.OrderBy(x=>x.diff).ToList();
        if(best.Count==0) return null;
        if(name=="" && best.Skip(1).Any(x=>Norm(x.track.Artists)!=Norm(best[0].track.Artists)
            && (seconds<=0 || x.diff<=best[0].diff+3))) return null;
        return best[0].track;
    }
}

internal sealed class SourceCounters
{
    internal int YoutubeErrors,YandexErrors,Retries,Recovered,NoMatch,Fallback;
    internal string LastError="";
    internal object Snapshot()=>new {youtube=YoutubeErrors,yandex=YandexErrors,retries=Retries,
        recovered=Recovered,misses=NoMatch,fallback=Fallback,last=LastError};
}
