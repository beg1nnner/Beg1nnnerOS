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
    // ---------- резервный плейлист ----------
    private List<Track> _fbList = new();
    private List<Track> _ymFbList = new();
    private string _fbUrl = "", _ymFbUrl = "";
    private bool _manualStartRequested;
    // Резервный трек временно приостанавливается на время заказанной очереди.
    // После её завершения он возобновляется с сохранённой позиции.
    private Track _suspendedFallback;
    private int _fbGeneration, _fbVersion;
    private string _fbConfig = "";
    private bool _fbRetry;
    private Task<int> _loadingFallback;
    private DateTime _retryAfter;
    private bool YoutubeOn => Cfg.Bool("fallback_enabled");
    private bool YandexOn => Cfg.Bool("yandex_fallback_enabled");
    private async Task RetryFallback(int generation)
    {
        if (_fbRetry) return;
        _fbRetry = true;
        _retryAfter = DateTime.UtcNow.AddMinutes(2);
        await Task.Delay(TimeSpan.FromMinutes(2));
        if (generation != _fbGeneration) return;
        _fbRetry = false;
        _fbBad.Clear();
        if (FallbackOn) { if (Current != null) await LoadFallback(); else Wake(); }
    }
    private DateTime _fbLoaded = DateTime.MinValue, _ymFbLoaded = DateTime.MinValue, _fbPauseUntil = DateTime.MinValue;
    private readonly List<string> _fbOrder = new();
    private readonly HashSet<string> _fbBad = new();
    private int _fbFails;
    public string FallbackStatus { get; private set; } = "выключен";

    private bool FallbackOn =>
        (Cfg.Bool("fallback_enabled") && Cfg.Str("fallback_url").Trim() != "") ||
        (Cfg.Bool("yandex_fallback_enabled") && Cfg.Str("yandex_fallback_url").Trim() != "") ||
        (Cfg.Bool("fallback_enabled") && LikedInFallback);

    /// <summary>Загружает резервные плейлисты YouTube и Яндекс Музыки независимо друг от друга.</summary>
    public Task<int> LoadFallback(bool force = false)
    {
        if (_loadingFallback is { IsCompleted:false }) return _loadingFallback;
        return _loadingFallback = RefreshFallback(force);
    }

    private async Task<int> RefreshFallback(bool force)
    {
        var ytUrl = Cfg.Str("fallback_url").Trim();
        var ymUrl = Cfg.Str("yandex_fallback_url").Trim();
        var generation = _fbGeneration;
        if (!force && _fbRetry && DateTime.UtcNow < _retryAfter) return _fbList.Count + _ymFbList.Count;
        var changed = false;
        var errors = new List<string>();
        if (force || ytUrl != _fbUrl || (ytUrl != "" && (_fbList.Count == 0 || DateTime.UtcNow - _fbLoaded >= TimeSpan.FromHours(6))))
        {
            _fbUrl = ytUrl;
            if (ytUrl != "" && Cfg.Bool("fallback_enabled"))
            {
                try
                {
                    var list = await _hub.YtDlp.Playlist(ytUrl);
                    if (generation != _fbGeneration) return 0;
                    changed = true;
                    var maxSec = Cfg.Int("max_duration_min", 8) * 60;
                    _fbList = list.Where(t => t.Duration <= 0 || t.Duration <= Math.Max(maxSec, 900)).ToList();
                    _fbLoaded = DateTime.UtcNow;
                }
                catch (Exception e) { errors.Add("YouTube: " + Reason(e)); }
            }
        }
        if (generation != _fbGeneration) return 0;
        if (force || ymUrl != _ymFbUrl || (ymUrl != "" && (_ymFbList.Count == 0 || DateTime.UtcNow - _ymFbLoaded >= TimeSpan.FromHours(6))))
        {
            _ymFbUrl = ymUrl;
            if (ymUrl != "" && Cfg.Bool("yandex_fallback_enabled"))
            {
                try
                {
                    var list = await _hub.Yandex.Playlist(ymUrl);
                    if (generation != _fbGeneration) return 0;
                    changed = true;
                    _ymFbList = list.Select(y => new Track
                    {
                        Vid = "ym:" + y.Id, Title = y.Title, PageUrl = y.Url, Duration = y.Duration,
                        Source = "yandex", Artist = y.Artists, Cover = y.Cover,
                    }).ToList();
                    _ymFbLoaded = DateTime.UtcNow;
                }
                catch (Exception e) { errors.Add("Яндекс Музыка: " + Reason(e)); }
            }
        }
        if (generation != _fbGeneration) return 0;
        if (changed) { _fbOrder.Clear(); _fbBad.Clear(); _fbVersion++; }
        if (errors.Count > 0) _ = RetryFallback(generation);
        var count = _fbList.Count + _ymFbList.Count;
        FallbackStatus = count > 0 ? $"{count} треков (YouTube: {_fbList.Count}, Яндекс: {_ymFbList.Count})"
            : LikedInFallback ? $"{LikedItems.Count} понравившихся" : "ссылки не указаны или плейлисты пусты";
        if (errors.Count > 0) FallbackStatus += " · " + string.Join("; ", errors);
        _hub.Log.Add(count > 0 ? "music" : "skip", "Резервные плейлисты: " + FallbackStatus);
        return count;
    }

    /// <summary>Ближайшие треки резервного плейлиста (для панели).</summary>
    public List<object> UpcomingFallback(int n)
    {
        var pool = FallbackPool();
        var liked = new HashSet<string>(LikedItems.Select(x => x.Str("vid")));
        var ids = new List<string>();
        if (_suspendedFallback != null && pool.ContainsKey(_suspendedFallback.Vid)) ids.Add(_suspendedFallback.Vid);
        ids.AddRange(Queue.Where(t => t.Fallback && pool.ContainsKey(t.Vid)).Select(t => t.Vid));
        PrepareOrder(pool);
        var pending = _fbOrder.Where(v => !ids.Contains(v)).ToList();
        var simulated = ids.Select(v=>new RecentPlay(v,RepeatKeys(pool[v]),ActionLog.Now,false)).ToList();
        while (pending.Count > 0 && ids.Count < n)
        {
            var idx = PickIndex(pool,pending,simulated);
            ids.Add(pending[idx]);
            simulated.Add(new RecentPlay(pending[idx],RepeatKeys(pool[pending[idx]]),ActionLog.Now,false));
            pending.RemoveAt(idx);
        }
        return ids.Select(v => (object)new { title = pool[v].Title, cover = CoverOf(pool[v]), duration = pool[v].Duration, liked = liked.Contains(v) && !_fbList.Any(t => t.Vid == v) }).ToList();
    }

    private Dictionary<string, Track> FallbackPool()
    {
        var pool = new Dictionary<string, Track>();
        if (YoutubeOn) foreach (var t in _fbList) pool.TryAdd(t.Vid, t);
        if (YandexOn) foreach (var t in _ymFbList) pool.TryAdd(t.Vid, t);
        if (YoutubeOn && LikedInFallback)
            foreach (var x in LikedItems)
                pool.TryAdd(x.Str("vid"), new Track
                {
                    Vid = x.Str("vid"), Title = x.Str("title"), PageUrl = x.Str("url"), Duration = x.Int("duration"),
                    Source = x.Str("source", "youtube"),
                });
        return pool;
    }

    private void PrepareOrder(Dictionary<string,Track> pool)
    {
        _fbOrder.RemoveAll(v => !pool.ContainsKey(v) || _fbBad.Contains(v));
        if (_fbOrder.Count == 0)
        {
            var ids = pool.Keys.Where(v => !_fbBad.Contains(v)).ToList();
            if (Cfg.Bool("fallback_shuffle", true)) ids = ids.OrderBy(_ => Random.Shared.Next()).ToList();
            _fbOrder.AddRange(ids);
        }
    }

    private int PickIndex(Dictionary<string,Track> pool,List<string> order,List<RecentPlay> extra=null)
    {
        var mins = Math.Clamp(Cfg.Int("repeat_minutes",30),0,1440);
        if (mins == 0) return 0;
        var cutoff = ActionLog.Now - mins * 60;
        var recent = _recent.Where(x=>x.Ts > cutoff).ToList();
        if (extra != null) recent.AddRange(extra);
        if (recent.Count == 0) return 0;
        var idx = order.FindIndex(v => {
            var keys = RepeatKeys(pool[v]);
            return !recent.Any(x => x.Vid == v || keys.Overlaps(x.Keys));
        });
        return Math.Max(0,idx);
    }

    private Track NextFallback()
    {
        var pool = FallbackPool();
        PrepareOrder(pool);
        if (_fbOrder.Count == 0) return null;
        var idx = PickIndex(pool,_fbOrder);
        var next = pool[_fbOrder[idx]].Clone();
        next.Fallback = true;
        _fbOrder.RemoveAt(idx);
        _fbVersion++;
        return next;
    }

    private async Task PlayFallback()
    {
        if (DateTime.UtcNow < _fbPauseUntil) { _ = WakeLater(_fbPauseUntil - DateTime.UtcNow); return; }
        try { await LoadFallback(); }
        catch { _fbPauseUntil = DateTime.UtcNow.AddMinutes(2); _ = WakeLater(TimeSpan.FromMinutes(2)); return; }
        if (Queue.Count > 0 || Current != null) { Wake(); return; }   // пока грузили — пришёл заказ
        if (!FallbackOn) return;
        var t = NextFallback();
        if (t == null) { _ = RetryFallback(_fbGeneration); return; }
        Queue.Insert(0, t);
        await PlayNext();
        if (Current == null && !Queue.Any())   // не скачался
        {
            _fbBad.Add(t.Vid);
            if (++_fbFails >= 3)
            {
                _fbFails = 0;
                _fbPauseUntil = DateTime.UtcNow.AddMinutes(2);
                _hub.Log.Error("Резервный плейлист: три трека подряд не загрузились — пауза 2 минуты (проверьте связь с YouTube)");
            }
        }
        else _fbFails = 0;
    }

    private async Task WakeLater(TimeSpan delay)
    {
        await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay);
        Wake();
    }

    /// <summary>Включили/выключили резервный плейлист или сменили ссылку.</summary>
    public void FallbackChanged()
    {
        var yt = Cfg.Str("fallback_url").Trim();
        var ym = Cfg.Str("yandex_fallback_url").Trim();
        var config = J.Serialize(new { yt, ym, YoutubeOn, YandexOn, liked = Cfg.Bool("fallback_liked"), shuffle = Cfg.Bool("fallback_shuffle") });
        if (_fbConfig != config)
        {
            _fbConfig = config;
            _fbGeneration++; _fbVersion++;
            _loadingFallback = null;
            _fbRetry = false;
            _fbPauseUntil = DateTime.MinValue;
            if (!YoutubeOn || yt != _fbUrl) { _fbList.Clear(); _fbLoaded = DateTime.MinValue; }
            if (!YandexOn || ym != _ymFbUrl) { _ymFbList.Clear(); _ymFbLoaded = DateTime.MinValue; }
            _fbOrder.Clear(); _fbBad.Clear();
            _prepicked = "";
            var pool = FallbackPool();
            Queue.RemoveAll(t=>t.Fallback && !pool.ContainsKey(t.Vid));
            if (_suspendedFallback != null && !pool.ContainsKey(_suspendedFallback.Vid)) _suspendedFallback = null;
            if (Current?.Fallback == true && !pool.ContainsKey(Current.Vid)) Skip("резервный плейлист выключен", SkipBy.System);
            if (!FallbackOn) FallbackStatus = "выключен";
            else if (Current != null || Queue.Count > 0) _hub.Loop.Start(async () => { await LoadFallback(); _fbVersion++; });
        }
        Wake();
    }
}
