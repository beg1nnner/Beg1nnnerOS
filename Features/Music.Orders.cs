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
    // ---------- поиск ----------
    private async Task<string> SpotifyQuery(string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        using var resp = await _hub.Http.SendAsync(req);
        var page = await resp.Content.ReadAsStringAsync();
        var m = Regex.Match(page, "<title>(.*?)</title>", RegexOptions.Singleline);
        var title = m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
        title = Regex.Replace(title, @"\s*\|\s*Spotify\s*$", "");
        title = Regex.Replace(title, @"\s+-\s+song( and lyrics)? by\s+", " ", RegexOptions.IgnoreCase);
        if (title.Trim() == "") throw new ResolveException("не удалось прочитать трек Spotify");
        return title.Trim();
    }

    private List<string> SearchOrder()
    {
        var src = Cfg.Obj("sources");
        var order = Cfg.Str("search_first") == "yandex" ? new[] { "yandex", "youtube" } : new[] { "youtube", "yandex" };
        return order.Where(s => (s == "youtube" && src.Bool("search")) ||
                                (s == "yandex" && src.Bool("yandex") && _hub.Yandex.Token != "")).ToList();
    }

    private static Track FromYandex(YandexTrack y, string source)
    {
        if (!y.Available) throw new ResolveException("трек недоступен в Яндекс Музыке");
        return new Track { Vid = "ym:" + y.Id, Title = y.Title, PageUrl = y.Url, Duration = y.Duration, Source = source, Artist = y.Artists, Cover = y.Cover };
    }

    private static string Short(string s) => s.Length > 120 ? s[..120] : s;
    private static string Short(string s, int n) => s.Length > n ? s[..(n - 1)] + "…" : s;

    /// <summary>Найденный трек и, если она уже идёт, загрузка его звука (сведения и звук одним запуском yt-dlp).</summary>
    private sealed class Resolved
    {
        public Track Track;
        public YtJob Job;                 // загрузка, начатая сразу после поиска (может быть null)
        public bool Speculative;          // занят один из двух слотов опережающей загрузки
        public string QueryKey = "";      // запрос → ролик: запомнить, если заказ принят
        public SemaphoreSlim Slots;
        public void Release()
        {
            if (!Speculative) return;
            Speculative = false;
            Slots.Release();
        }
        /// <summary>Заказ отклонён: загрузка прерывается, недокачанный файл удаляется.</summary>
        public void Drop() { Job?.Cancel(); Release(); }
    }

    private static readonly Regex YtIdInUrl = new(@"(?:[?&]v=|youtu\.be/|/shorts/|/live/|/embed/)([A-Za-z0-9_-]{11})", RegexOptions.Compiled);

    private static string NormQuery(string q) => Regex.Replace((q ?? "").Trim().ToLowerInvariant(), @"\s+", " ");

    private void RememberQuery(string key, string vid)
    {
        if (key == "" || vid == "") return;
        if (!_qCache.ContainsKey(key)) _qOrder.AddLast(key);
        _qCache[key] = vid;
        while (_qOrder.Count > 500) { _qCache.Remove(_qOrder.First.Value); _qOrder.RemoveFirst(); }
    }

    private void RememberInfo(Track t)
    {
        if (t.Vid == "" || t.Vid.StartsWith("ym:")) return;
        _infoCache[t.Vid] = (t.Clone(), ActionLog.Now);
        if (_infoCache.Count > 500)
            foreach (var k in _infoCache.OrderBy(p => p.Value.Ts).Take(_infoCache.Count - 500).Select(p => p.Key).ToList()) _infoCache.Remove(k);
    }

    private Track CachedInfo(string vid) =>
        vid != "" && _infoCache.TryGetValue(vid, out var c) && ActionLog.Now - c.Ts < 6 * 3600 ? c.T.Clone() : null;

    /// <summary>
    /// Сведения о ролике YouTube и сразу его загрузка. Сведения из кэша (6 ч) — без обращения к YouTube;
    /// файл в кэше — без загрузки. Загрузка начинается до проверок; если заказ отклонят, её прервут.
    /// </summary>
    private async Task<Resolved> YtById(string vid, string url, string source, OrderTiming tm, Track flat = null)
    {
        var info = CachedInfo(vid);
        var hasFile = CachedFile(vid) != null;
        if (info != null)
        {
            info.Source = source;
            tm.Info = 0; tm.Cache += (tm.Cache == "" ? "" : ", ") + "сведения";
            if (hasFile) return new Resolved { Track = info };
        }
        // свободен слот опережающей загрузки — качаем звук тем же запуском, что и сведения
        var spec = !hasFile && Queue.Count < TargetWindow() && _speculative.Wait(0);
        if (info != null && !spec) return new Resolved { Track = info };   // скачается обычным порядком, когда подойдёт очередь
        var job = _hub.YtDlp.Fetch(url, source, Config.CacheDir, download: spec);
        // сведения уже есть — ждать их от yt-dlp не нужно, нужен только звук
        if (info != null) return new Resolved { Track = info, Job = job, Speculative = true, Slots = _speculative };
        var sw = Stopwatch.StartNew();
        try
        {
            var got = await job.Info;
            if (info == null)
            {
                info = got;
                tm.Info = sw.Elapsed.TotalSeconds;
                tm.Launch = job.LaunchSec;
                if (flat != null && info.Views < 0) info.Views = flat.Views;
                RememberInfo(info);
            }
        }
        catch
        {
            job.Cancel();
            if (spec) _speculative.Release();
            throw;
        }
        return new Resolved { Track = info, Job = spec ? job : null, Speculative = spec, Slots = _speculative };
    }

    /// <summary>Проверки по данным быстрого поиска — до загрузки, чтобы не качать заведомо неподходящее. Тексты — как у полной проверки.</summary>
    private string PreCheck(Track c, long minViews)
    {
        var maxSec = Cfg.Int("max_duration_min", 8) * 60;
        if (c.Duration > maxSec) return $"трек длиннее {Cfg.Int("max_duration_min")} мин";
        if (Banned(c.Title) != null) return "запрещённое слово в названии трека";
        if (minViews > 0 && c.Views >= 0 && c.Views < minViews) return $"у видео меньше {YtDlp.FormatViews(minViews)} просмотров";
        if (TrackBlocked(c)) return "этот трек заблокирован";
        return BlockedBy(c);
    }

    private async Task<Resolved> YtSearchOrder(string q, string source, long minViews, OrderTiming tm, bool manual)
    {
        var key = NormQuery(q);
        // этот запрос уже заказывали — сразу к ролику, без поиска
        if (_qCache.TryGetValue(key, out var known))
        {
            var url = "https://www.youtube.com/watch?v=" + known;
            if (!manual)
            {
                var rep = RepeatReason(known, CachedInfo(known) is { } ci ? RepeatKeys(ci) : new HashSet<string>());
                if (rep != null) throw new ResolveException(rep);
            }
            try
            {
                tm.Search = 0; tm.Cache += (tm.Cache == "" ? "" : ", ") + "запрос";
                var r = await YtById(known, url, source, tm);
                r.QueryKey = key;
                return r;
            }
            catch (ResolveException) { _qCache.Remove(key); _qOrder.Remove(key); tm.Search = -1; }
        }
        var sw = Stopwatch.StartNew();
        var cands = await _hub.YtDlp.SearchFlat(q, source, minViews);
        tm.Search = sw.Elapsed.TotalSeconds;
        ResolveException last = null;
        foreach (var c in cands.Take(3))
        {
            if (!manual)
            {
                var pre = PreCheck(c, minViews) ?? RepeatReason(c);
                if (pre != null) throw new ResolveException(pre);
            }
            try
            {
                var r = await YtById(c.Vid, c.PageUrl, source, tm, c);
                r.QueryKey = key;
                return r;
            }
            catch (ResolveException e) when (YtDlp.CandidateError(e))
            {
                last = e;   // это видео недоступно (18+, удалено…) — загрузка прервана, берём следующее
            }
        }
        throw new ResolveException("подходящие видео недоступны: " + last?.Message);
    }

    private async Task<Resolved> SearchAny(string q, string source, long minViews, OrderTiming tm, bool manual)
    {
        var order = SearchOrder();
        if (order.Count == 0) throw new ResolveException("поиск по названию отключён, пришлите ссылку");
        var errors = new List<string>();
        foreach (var s in order)
        {
            try
            {
                if (s == "yandex")
                {
                    var sw = Stopwatch.StartNew();
                    var y = FromYandex(await _hub.Yandex.Search(q), source);
                    tm.Search = sw.Elapsed.TotalSeconds;
                    return new Resolved { Track = y };
                }
                return await YtSearchOrder(q, source, minViews, tm, manual);
            }
            catch (Exception e)   // пробуем следующий источник
            {
                // отказ по правилам (длительность, повтор…) — не ошибка источника, другой источник не нужен
                if (e is ResolveException re && s == "youtube" && IsRuleReject(re.Message)) throw;
                var why = e switch
                {
                    YandexException or ResolveException => e.Message,
                    HttpRequestException or TaskCanceledException when s == "yandex" => "нет связи с Яндекс Музыкой",
                    _ when s == "yandex" => "ошибка ответа Яндекс Музыки",
                    _ => YtDlp.Explain(e.Message),
                };
                if (e is not (YandexException or ResolveException)) _hub.Log.Add("skip", $"Поиск ({s}): {Short(e.Message)}");
                errors.Add(order.Count > 1 ? (s == "yandex" ? "Яндекс Музыка: " : "YouTube: ") + why : why);
            }
        }
        throw new ResolveException(string.Join("; ", errors));
    }

    /// <summary>Отказ по правилам заказа (а не ошибка поиска): его возвращаем зрителю как есть.</summary>
    private static bool IsRuleReject(string m) =>
        IsRepeatText(m) || m.StartsWith("трек длиннее") || m.StartsWith("запрещённое слово") || m.StartsWith("у видео меньше")
        || m == "этот трек заблокирован" || m.EndsWith("в чёрном списке");

    /// <summary>Находит трек по ссылке или названию (для панели и проверок, без заказа).</summary>
    public async Task<Track> Resolve(string query, long minViews = 0)
    {
        var r = await ResolveOrder(query, minViews, new OrderTiming(), true);
        r.Drop();
        return r.Track;
    }

    private async Task<Resolved> ResolveOrder(string query, long minViews, OrderTiming tm, bool manual)
    {
        if (ResolveOverride != null) return new Resolved { Track = await ResolveOverride(query) };
        var q = query.Trim();
        var src = Cfg.Obj("sources");
        if (SpotifyRe.IsMatch(q))
        {
            if (!src.Bool("spotify")) throw new ResolveException("ссылки Spotify отключены");
            return await SearchAny(await SpotifyQuery(q), "spotify", minViews, tm, manual);
        }
        var ym = YandexMusic.TrackRe.Match(q);
        if (ym.Success)
        {
            if (!src.Bool("yandex")) throw new ResolveException("ссылки Яндекс Музыки отключены");
            try { return new Resolved { Track = FromYandex(await _hub.Yandex.Track(ym.Groups[1].Value), "yandex") }; }
            catch (ResolveException) { throw; }
            catch (Exception e) { throw new ResolveException($"Яндекс Музыка: {e.Message}"); }
        }
        if (YtRe.IsMatch(q))
        {
            if (!src.Bool("youtube")) throw new ResolveException("ссылки YouTube отключены");
            var m = YtIdInUrl.Match(q);
            var vid = m.Success ? m.Groups[1].Value : "";
            // повтор проверяем сразу по ID из ссылки — до обращения к YouTube
            if (!manual && vid != "")
            {
                var rep = RepeatReason(vid, CachedInfo(vid) is { } ci ? RepeatKeys(ci) : new HashSet<string>());
                if (rep != null) throw new ResolveException(rep);
            }
            return await YtById(vid, q, "youtube", tm);
        }
        if (UrlRe.IsMatch(q)) throw new ResolveException("поддерживаются ссылки YouTube, Яндекс Музыки, Spotify или название трека");
        return await SearchAny(q, "search", minViews, tm, manual);
    }

    private string Banned(string text)
    {
        var low = text.ToLowerInvariant();
        return Cfg.StrList("banned_words").FirstOrDefault(w => w != "" && low.Contains(w.ToLowerInvariant()));
    }

    private bool TrackBlocked(Track t)
    {
        var bt = Cfg.StrList("blocked_tracks").Select(b => b.ToLowerInvariant()).ToList();
        return bt.Contains(t.Vid.ToLowerInvariant()) || bt.Contains(t.Title.ToLowerInvariant()) || bt.Contains(t.PageUrl.ToLowerInvariant());
    }

    /// <summary>Проверки найденного трека — те же, что и раньше, плюс защита от повторов (последней).</summary>
    private string CheckTrack(Track track, long minViews)
    {
        var maxSec = Cfg.Int("max_duration_min", 8) * 60;
        if (track.Duration <= 0) return "не удалось определить длительность";
        if (track.Duration > maxSec) return $"трек длиннее {Cfg.Int("max_duration_min")} мин";
        if (Banned(track.Title) != null) return "запрещённое слово в названии трека";
        // Фильтр просмотров — только для YouTube (у Яндекс Музыки просмотров нет)
        if (minViews > 0 && !track.Vid.StartsWith("ym:") && track.Views >= 0 && track.Views < minViews)
            return $"у видео меньше {YtDlp.FormatViews(minViews)} просмотров";
        if (TrackBlocked(track)) return "этот трек заблокирован";
        return BlockedBy(track) ?? RepeatReason(track);
    }

    internal static bool ShouldInterrupt(bool preserve,bool enabled,int index,string mode) =>
        !preserve && enabled && index == 0 && mode != "manual";

    public async Task<(bool Ok, string Text, Track Track)> Request(string query, string name, string login,
        int priority = 0, bool manual = false, (string, string, int)? redemption = null,
        Task<int> priorityTask = null, OrderTiming timing = null, bool preserveCurrent = false)
    {
        if (string.IsNullOrWhiteSpace(query)) return (false, "пустой заказ: укажите ссылку или название", null);
        if (!manual)
        {
            var blocked = Cfg.StrList("blocked_users").Select(u => u.ToLowerInvariant().TrimStart('@'));
            if (blocked.Contains(login.ToLowerInvariant())) return (false, "заказы музыки для вас ограничены", null);
            if (Banned(query) != null) return (false, "запрещённое слово в заказе", null);
            if (Queue.Count(x=>!x.Fallback) >= Cfg.Int("queue_limit", 15)) return (false, $"очередь заполнена ({Cfg.Int("queue_limit")})", null);
            if (Queue.Count(t => !t.Fallback && t.Login == login) >= Cfg.Int("per_user_limit", 2))
                return (false, $"лимит заказов от зрителя: {Cfg.Int("per_user_limit")}", null);
        }
        var minViews = manual ? 0L : (long)Cfg.Num("min_views", 0);
        var tm = timing ?? new OrderTiming();
        Resolved r;
        try { r = await ResolveOrder(query, minViews, tm, manual); }
        catch (ResolveException e) { return (false, e.Message, null); }
        catch (Exception e) { return (false, $"не удалось найти трек: {YtDlp.Explain(e.Message)}", null); }
        var track = r.Track;
        if (!manual)
        {
            var why = CheckTrack(track, minViews);
            if (why != null) { r.Drop(); return (false, why, null); }
        }
        // приоритет (VIP, подписка) проверялся параллельно с поиском
        if (priorityTask != null)
        {
            try { priority = await priorityTask; } catch { priority = 0; }
        }
        // пока искали — этот же трек мог успеть заказать другой зритель
        if (!manual)
        {
            var reject = Queue.Count(x=>!x.Fallback) >= Cfg.Int("queue_limit",15) ? "очередь заполнена" :
                Queue.Count(x=>!x.Fallback && x.Login == login) >= Cfg.Int("per_user_limit",2) ? "лимит заказов от зрителя" :
                Cfg.StrList("blocked_users").Any(x=>string.Equals(x.TrimStart('@'),login,StringComparison.OrdinalIgnoreCase)) ? "заказы музыки для вас ограничены" :
                Banned(query) != null ? "запрещённое слово в заказе" : CheckTrack(track,(long)Cfg.Num("min_views",0));
            if (reject != null) { r.Drop(); return (false,reject,null); }
        }
        track.Requester = name;
        track.Login = login;
        track.Priority = priority;
        track.Redemption = redemption;
        track.Pay = redemption != null ? "pending" : "";   // баллы спишутся, когда трек заиграет
        track.Timing = tm;
        track.Job = r.Job;
        tm.Immediate = (Current == null || (!preserveCurrent && Current.Fallback)) && !Queue.Any(q => !q.Fallback);
        if (Queue.RemoveAll(q => q.Fallback) > 0) _fbVersion++;   // заранее выбранный резервный трек уступает заказу
        var idx = priority == int.MaxValue
            ? Queue.FindLastIndex(x => x.Priority >= priority) + 1
            : Queue.FindIndex(x => x.Priority < priority);
        if (idx < 0) idx = Queue.Count;
        Queue.Insert(idx, track);
        if (r.Job != null) _downloads[track.Vid] = FromJob(track, r.Job);
        r.Release();
        RememberQuery(r.QueryKey, track.Vid.StartsWith("ym:") ? "" : track.Vid);
        // Заказ прерывает резервный фон без потери позиции: очередь играет первой,
        // затем резервный трек продолжается с того же места.
        if (Current?.Fallback == true && ShouldInterrupt(preserveCurrent,Cfg.Bool("fallback_interrupt",true),idx,Cfg.Str("play_mode","auto")))
            SuspendFallbackForOrders();
        Wake();
        Prefetch();
        if (!manual) PlayChime();
        return (true, $"«{track.Title}» добавлен в очередь (позиция {idx + 1})", track);
    }

    /// <summary>Музыкальный заказ за донат: следующий после текущего трека, перед обычной очередью.</summary>
    public async Task<(bool Ok, string Text, Track Track)> RequestDonation(string query, string name)
    {
        var login = (name ?? "viewer").Trim().TrimStart('@').ToLowerInvariant();
        var result = await Request(query, name, login, priority: int.MaxValue, manual: false, preserveCurrent: true);
        if (result.Ok)
            _hub.Log.Add("music", $"Донат-заказ от {name}: «{result.Track.Title}» добавлен следующим в очередь");
        return result;
    }
}
