using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Twitch;

namespace Beg1nnnerOS.Features;

public sealed partial class Music
{
    // ---------- защита от повторов ----------
    public sealed record RecentPlay(string Vid, HashSet<string> Keys, double Ts, bool Order);
    private readonly List<RecentPlay> _recent = new();

    private static readonly Regex Variant = new(
        @"\b(live|концерт\w*|лайв|remix|rmx|ремикс|cover|кавер|acoustic|акусти\w*|slowed|замедл\w*|sped\s+up|speed\s+up|ускор\w*|nightcore|найткор|reverb|instrumental|минус|karaoke|караоке)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string NormText(string s) =>
        Regex.Replace((s ?? "").ToLowerInvariant().Replace('ё', 'е'), @"[^\p{L}\p{N}]+", " ").Trim();

    /// <summary>
    /// Ключи «исполнитель — название» для сравнения: без «(Official Video)» и знаков, «ё» → «е».
    /// Концертная версия, ремикс, кавер и т. п. дают другой ключ — это не повтор оригинала.
    /// </summary>
    public static HashSet<string> RepeatKeys(Track t)
    {
        var keys = new HashSet<string>();
        var clean = CleanTitle(t.Title);
        var title = NormText(clean);
        var variants = string.Join(",", Variant.Matches(title).Select(m => m.Value.Length > 4 ? m.Value[..4] : m.Value).Distinct().OrderBy(x => x));
        void Add(string k) { if (k.Length >= 4) keys.Add(k + "|" + variants); }
        if (TitleArtist.IsMatch(clean)) Add(title);   // в названии уже есть исполнитель
        var artist = t.Artist != "" ? t.Artist : Regex.Replace(t.Channel ?? "", @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase);
        if (artist != "" && !title.StartsWith(NormText(artist))) Add(NormText(artist) + " " + title);
        if (keys.Count == 0) Add(title);
        return keys;
    }

    private bool SameTrack(Track a, string vid, HashSet<string> keys) => vid != "" && a.Vid == vid || keys.Overlaps(RepeatKeys(a));

    /// <summary>Причина отказа, если этот трек играет, уже стоит в очереди или играл недавно; иначе null.</summary>
    public string RepeatReason(Track t) => RepeatReason(t.Vid, RepeatKeys(t));

    public string RepeatReason(string vid, HashSet<string> keys)
    {
        if (Current != null && SameTrack(Current, vid, keys)) return "этот трек уже играет";
        var i = Queue.FindIndex(x => !x.Fallback && SameTrack(x, vid, keys));
        if (i >= 0) return $"этот трек уже в очереди (№{i + 1})";
        var mins = Math.Clamp(Cfg.Int("repeat_minutes", 30), 0, 1440);
        if (mins > 0)
        {
            var r = _recent.LastOrDefault(x => x.Order && ActionLog.Now - x.Ts < mins * 60 && (vid != "" && x.Vid == vid || x.Keys.Overlaps(keys)));
            if (r != null)
            {
                var ago = Math.Max(1, (int)Math.Round((ActionLog.Now - r.Ts) / 60));
                return $"этот трек играл {ago} {L.Pl(ago, "минуту", "минуты", "минут")} назад, закажите его позже";
            }
        }
        return null;
    }

    public static bool IsRepeatText(string text) => text.StartsWith("этот трек уже") || text.StartsWith("этот трек играл");

    private void RememberPlayed(Track t)
    {
        _recent.Add(new RecentPlay(t.Vid, RepeatKeys(t), ActionLog.Now, !t.Fallback && t.Login != ""));
        _recent.RemoveAll(x => ActionLog.Now - x.Ts > 24 * 3600);
        if (_recent.Count > 500) _recent.RemoveRange(0, _recent.Count - 500);
    }

    // ---------- кэш звуковых файлов ----------
    /// <summary>Готовый файл трека в кэше (не пустой) или null.</summary>
    private static string CachedFile(string vid)
    {
        if (string.IsNullOrEmpty(vid)) return null;
        try
        {
            var name = vid.StartsWith("ym:") ? "ym_" + vid[3..] + ".mp3" : null;
            if (name != null) { var p = Path.Combine(Config.CacheDir, name); return File.Exists(p) && new FileInfo(p).Length > 0 ? p : null; }
            return Directory.GetFiles(Config.CacheDir, $"yt_{vid}.*").FirstOrDefault(f => !f.EndsWith(".part") && !f.EndsWith(".ytdl") && new FileInfo(f).Length > 0);
        }
        catch { return null; }
    }

    private static void Touch(string path)
    {
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { }
    }

    private static string VidOfFile(string name)
    {
        var n = Path.GetFileNameWithoutExtension(name);
        return n.StartsWith("yt_") ? n[3..] : n.StartsWith("ym_") ? "ym:" + n[3..] : "";
    }

    private static IEnumerable<FileInfo> AudioFiles()
    {
        try { return new DirectoryInfo(Config.CacheDir).GetFiles().Where(f => f.Name.StartsWith("yt_") || f.Name.StartsWith("ym_")).ToList(); }
        catch { return Array.Empty<FileInfo>(); }
    }

    /// <summary>
    /// Кэш музыки не больше заданного объёма: сначала уходят давно не игравшие файлы, последними — треки из
    /// понравившихся и резервного плейлиста. Лимит 0 — как раньше: удаляются файлы старше суток.
    /// </summary>
    private void TrimCache()
    {
        try
        {
            var inUse = new HashSet<string>(Queue.Select(q => q.Vid));
            if (Current != null) inUse.Add(Current.Vid);
            if (_suspendedFallback != null) inUse.Add(_suspendedFallback.Vid);
            foreach (var k in _downloads.Where(p => !p.Value.IsCompleted).Select(p => p.Key)) inUse.Add(k);
            var allFiles = AudioFiles().ToList();
            var files = allFiles.Where(f => !inUse.Contains(VidOfFile(f.Name))).ToList();
            var limitMb = Math.Max(0, Cfg.Int("cache_mb", 2048));
            if (limitMb == 0)
            {
                foreach (var f in files) if (f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)) { try { f.Delete(); } catch { } }
                return;
            }
            var total = allFiles.Sum(f => f.Length);
            var limit = limitMb * 1024L * 1024;
            if (total <= limit) return;
            var keep = new HashSet<string>(LikedItems.Select(x => x.Str("vid")).Concat(_fbList.Concat(_ymFbList).Select(t => t.Vid)));
            foreach (var f in files.OrderBy(f => keep.Contains(VidOfFile(f.Name)) ? 1 : 0).ThenBy(f => f.LastWriteTimeUtc))
            {
                if (total <= limit) break;
                try { var len = f.Length; f.Delete(); total -= len; _downloads.Remove(VidOfFile(f.Name)); } catch { }
            }
        }
        catch (Exception e) { _hub.Log.Add("skip", "Кэш музыки: " + e.Message); }
    }

    public (long Used, long Limit) CacheInfo() => (AudioFiles().Sum(f => f.Length), Math.Max(0, Cfg.Int("cache_mb", 2048)) * 1024L * 1024);

    /// <summary>«Очистить»: удаляет все файлы кэша, кроме играющего, стоящих в очереди и скачиваемых.</summary>
    public long ClearCache()
    {
        var inUse = new HashSet<string>(Queue.Select(q => q.Vid));
        if (Current != null) inUse.Add(Current.Vid);
        if (_suspendedFallback != null) inUse.Add(_suspendedFallback.Vid);
        foreach (var k in _downloads.Where(p => !p.Value.IsCompleted).Select(p => p.Key)) inUse.Add(k);
        long freed = 0;
        foreach (var f in AudioFiles().Where(f => !inUse.Contains(VidOfFile(f.Name))))
        {
            try { var len = f.Length; f.Delete(); freed += len; _downloads.Remove(VidOfFile(f.Name)); } catch { }
        }
        _hub.Log.Add("music", $"Кэш музыки очищен: освобождено {freed / 1048576.0:0.#} МБ");
        return freed;
    }

    /// <summary>Убирает отменённую загрузку: процесс yt-dlp завершается, недокачанный файл удаляется.</summary>
    private void ForgetDownload(Track t)
    {
        if (t == null || t.Vid == "") return;
        if (Current?.Vid == t.Vid || Queue.Any(q => q.Vid == t.Vid)) return;   // этот же трек ещё нужен
        if (_downloads.TryGetValue(t.Vid, out var task) && !task.IsCompleted)
        {
            t.Job?.Cancel();
            _downloads.Remove(t.Vid);
        }
    }
}
