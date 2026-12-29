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

public sealed class Track
{
    public string Id = Guid.NewGuid().ToString("N")[..8];
    public string Vid = "";
    public string Title = "";
    public string PageUrl = "";
    public int Duration;
    public string Requester = "";
    public string Login = "";
    public int Priority;
    public string Source = "youtube";
    public string Artist = "";        // исполнитель(и), если источник его знает (YouTube Music, Яндекс)
    public string Channel = "";       // канал YouTube
    public string ChannelId = "";     // UC… и @псевдоним канала — для чёрного списка
    public string Cover = "";         // обложка (Яндекс); у YouTube берётся превью видео по ID
    public long Views = -1;   // просмотры на YouTube (-1 — неизвестно)
    public (string RewardId, string RedemptionId, int Cost)? Redemption;
    /// <summary>Покупка за баллы: "" — не оплачен баллами, pending — ждёт (баллы ещё можно вернуть), done — подтверждена, refunded — возвращена.</summary>
    public string Pay = "";
    public bool Fallback;   // трек из резервного плейлиста (играет, когда заказов нет)
    public double ResumeAt;   // с какой секунды начать (восстановление после вылета)
    public OrderTiming Timing;   // замер шагов заказа (не сохраняется)
    public YtJob Job;            // идущая загрузка yt-dlp (не сохраняется)

    public object Public() => new
    {
        id = Id, vid = Vid, title = Title, page_url = PageUrl, duration = Duration, requester = Requester,
        login = Login, priority = Priority, source = Source, paid = Redemption != null, pay = Pay, views = Views, fallback = Fallback,
        artist = string.Join(", ", Music.ArtistsOf(this)), channel = Channel, cover = Music.CoverOf(this),
    };

    public Track Clone() => new()
    {
        Vid = Vid, Title = Title, PageUrl = PageUrl, Duration = Duration, Source = Source, Artist = Artist, Channel = Channel,
        ChannelId = ChannelId, Cover = Cover, Views = Views,
    };
}

/// <summary>Время шагов одного заказа (с.): от выкупа награды до звука. -1 — шага не было.</summary>
public sealed class OrderTiming
{
    public readonly Stopwatch Sw = Stopwatch.StartNew();
    public double Priority = -1, Search = -1, Info = -1, Launch = -1, Download = -1, Loudness = -1, Player = -1, Total = -1;
    public string Cache = "";        // что взято из кэша: запрос, сведения, файл
    public bool Immediate;           // очередь заказов была пуста — время «заказ → звук» без ожидания других треков
    public bool Logged;
}

/// <summary>Кто пропустил трек — от этого зависит, вернутся ли баллы.</summary>
public enum SkipBy { Staff, Vote, Requester, Reward, Block, System }

public sealed class ResolveException : Exception
{
    public ResolveException(string message) : base(message) { }
}

/// <summary>Музыка: поиск (YouTube / Яндекс / Spotify), очередь с приоритетами, локальный плеер.</summary>
public sealed partial class Music
{
    private static readonly Regex YtRe = new(@"^https?://(www\.|m\.|music\.)?(youtube\.com|youtu\.be)/", RegexOptions.IgnoreCase);
    private static readonly Regex SpotifyRe = new(@"^https?://open\.spotify\.com/(intl-[\w-]+/)?track/", RegexOptions.IgnoreCase);
    private static readonly Regex UrlRe = new(@"^https?://", RegexOptions.IgnoreCase);

    private readonly Hub _hub;
    public readonly List<Track> Queue = new();
    public Track Current;
    public readonly HashSet<string> Votes = new();
    public readonly Player Player = new();
    public readonly Chime Chime = new();
    private TaskCompletionSource<bool> _wake = new();
    public int ToastId;
    public bool Loading;
    // Загрузки по ID трека: очередь скачивается заранее, чтобы следующий трек начинался сразу
    private readonly Dictionary<string, Task<string>> _downloads = new();
    public string ToastText = "";

    /// <summary>Замена поиска в тестах.</summary>
    public Func<string, Task<Track>> ResolveOverride;

    // ---------- кэш поиска и сведений ----------
    private readonly Dictionary<string, string> _qCache = new();            // нормализованный запрос → ID ролика
    private readonly LinkedList<string> _qOrder = new();
    private readonly Dictionary<string, (Track T, double Ts)> _infoCache = new();   // ID ролика → сведения (6 ч)
    private readonly SemaphoreSlim _speculative = new(2, 2);   // не больше двух опережающих загрузок на всю программу

    // ---------- выравнивание громкости ----------
    // Измерения по ID трека: громкость (LUFS) и пик. Хранятся в кэше, чтобы не мерить трек дважды.
    private readonly ConcurrentDictionary<string, double[]> _loud = new();
    private readonly ConcurrentDictionary<string, double[]> _loudPartial = new();   // по первым 25 секундам — пока нет полного
    private readonly Dictionary<string, Task> _measuring = new();
    private double _obsRampUntil;
    private static string LoudFile => Path.Combine(Config.CacheDir, "loudness.json");
    private bool _loudDirty;

    // ---------- воспроизведение в OBS ----------
    // OBS-страница /music-obs опрашивает программу дважды в секунду и сама играет текущий файл.
    private DateTime _obsSeen = DateTime.MinValue;
    private bool _obsActive;          // текущий трек звучит в OBS, а не в программе
    private int _obsGen;
    private string _obsPath = "";
    private double _obsPos, _obsStart;
    private bool _obsPaused;
    private bool _obsWarned;
    private readonly HashSet<string> _obsFailed = new();   // треки, которые OBS не смог открыть

    public bool ObsMode => Cfg.Str("output", "app") == "obs";
    public bool ObsConnected => (DateTime.UtcNow - _obsSeen).TotalSeconds < 4;
    /// <summary>Путь к файлу, который сейчас играет в OBS (для отдачи по /api/music/audio).</summary>
    public string ObsFile(int gen) => _obsActive && gen == _obsGen ? _obsPath : null;

    private double Position => _obsActive ? _obsPos : Player.Position;
    private bool IsPaused => _obsActive ? _obsPaused : Player.Paused;

    public Music(Hub hub)
    {
        _hub = hub;
        Liked = new JsonStore(Path.Combine(Config.Profile, "liked.json"), new JsonObject { ["items"] = new JsonArray() });
    }

    // ---------- «лайки»: понравившиеся треки попадают в резервный плейлист ----------
    public readonly JsonStore Liked;
    public JsonArray LikedItems => (JsonArray)Liked.Data["items"];
    public bool IsLiked(string vid) => vid != "" && LikedItems.Any(x => x.Str("vid") == vid);
    private bool LikedInFallback => Cfg.Bool("fallback_liked", true) && LikedItems.Count > 0;

    /// <summary>Лайк/снятие лайка текущего трека (горячая клавиша, панель, док-панель).</summary>
    public (bool Liked, string Message) ToggleLikeCurrent()
    {
        var t = Current;
        if (t == null) throw new UserError("Сейчас ничего не играет");
        return ToggleLike(t.Vid, t.Title, t.PageUrl, t.Source, t.Duration, t.Requester);
    }

    public (bool Liked, string Message) ToggleLike(string vid, string title, string url, string source, int duration, string requester)
    {
        if (string.IsNullOrEmpty(vid)) throw new UserError("У этого трека нет ссылки — его не получится сохранить");
        var arr = LikedItems;
        for (var i = arr.Count - 1; i >= 0; i--)
            if (arr[i].Str("vid") == vid)
            {
                arr.RemoveAt(i);
                Liked.Save(); _fbVersion++; _fbOrder.Clear();
                _fbOrder.Remove(vid);
                _hub.Log.Add("music", $"♡ Убран из понравившихся: {title}");
                return (false, $"«{title}» убран из резервного плейлиста");
            }
        if (arr.Count >= 2000) throw new UserError("В понравившихся уже 2000 треков — удалите лишние");
        arr.Add(new JsonObject
        {
            ["vid"] = vid, ["title"] = title, ["url"] = url ?? "", ["source"] = source ?? "youtube",
            ["duration"] = duration, ["requester"] = requester ?? "", ["ts"] = ActionLog.Now,
        });
        Liked.Save(); _fbVersion++; _fbOrder.Clear();
        _fbBad.Remove(vid);
        _hub.Log.Add("music", $"♥ Понравился: {title} — добавлен в резервный плейлист");
        if (Current == null && Queue.Count == 0) Wake();   // тишина — резервный плейлист может начать играть
        var msg = $"«{title}» добавлен в резервный плейлист";
        if (!Cfg.Bool("fallback_enabled")) msg += " (сам плейлист сейчас выключен — включите его в «Музыка → Плеер»)";
        else if (!Cfg.Bool("fallback_liked", true)) msg += " (понравившиеся сейчас не играют — включите это в настройках резервного плейлиста)";
        return (true, msg);
    }

    public void Unlike(string vid)
    {
        var arr = LikedItems;
        for (var i = arr.Count - 1; i >= 0; i--) if (arr[i].Str("vid") == vid) arr.RemoveAt(i);
        Liked.Save(); _fbVersion++; _fbOrder.Clear();
        _fbOrder.Remove(vid);
    }

    private JsonObject Cfg => _hub.S.Obj("music");

    public void ApplySettings()
    {
        var v = Math.Max(0, Math.Min(100, Cfg.Int("volume", 60))) / 100.0;
        Player.Volume = (float)(v * v);
        Player.DeviceId = Cfg.Str("audio_device");
        if (Current != null) Player.GainDb = GainDb(Current.Vid);
        // режим переключили на «программа», а трек играет в OBS — продолжаем в программе с того же места
        if (_obsActive && !ObsMode) MoveToApp("режим «музыка в программе»");
        FallbackChanged();
        DropBlocked();
    }

    /// <summary>В панели заблокировали трек, исполнителя или канал — такие заказы уходят из очереди, баллы возвращаются.</summary>
    private void DropBlocked()
    {
        var drop = Queue.Where(q => !q.Fallback && q.Login != "" && (TrackBlocked(q) || BlockedBy(q) != null)).ToList();
        if (drop.Count == 0) return;
        foreach (var q in drop) { Queue.Remove(q); ForgetDownload(q); }
        _hub.Log.Add("music", $"Из очереди убрано заблокированных заказов: {drop.Count}");
        RefundMany(drop, "трек заблокирован стримером");
    }

    /// <summary>Поправка громкости трека в дБ: до целевого уровня, не больше +12 / −12 дБ.</summary>
    public double GainDb(string vid)
    {
        if (!Cfg.Bool("normalize", true)) return 0;
        // полное измерение; пока его нет — предварительное по началу трека
        if (!_loud.TryGetValue(vid, out var m) && !_loudPartial.TryGetValue(vid, out m)) return 0;
        if (m.Length < 2 || !double.IsFinite(m[0]) || !double.IsFinite(m[1])) return 0;
        var target = Cfg.Num("normalize_target", -14);
        var g = Math.Clamp(target - m[0], -12, 12);
        // Оставляем запас 1 дБ по измеренному пику до лимитера.
        if (m[1] > 0) g = Math.Min(g, -20 * Math.Log10(m[1]) - 1);
        return Math.Round(g, 1);
    }

    private void LoadLoudness()
    {
        try
        {
            if (!File.Exists(LoudFile)) return;
            var d = JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(LoudFile));
            if (d != null) foreach (var (k, v) in d) if (v?.Length == 2) _loud[k] = v;
        }
        catch { }
    }

    private void SaveLoudness()
    {
        if (!_loudDirty) return;
        _loudDirty = false;
        try
        {
            // храним только последние ~2000 треков
            var d = _loud.Take(2000).ToDictionary(p => p.Key, p => p.Value);
            File.WriteAllText(LoudFile, JsonSerializer.Serialize(d));
        }
        catch { }
    }

    /// <summary>
    /// Измеряет громкость скачанного файла в фоне: сначала первые 25 секунд (предварительная поправка, доли секунды),
    /// затем весь файл (~1 с; это значение и попадает в кэш). Старт трека ждёт только предварительную оценку
    /// (WaitQuickGain, не дольше 3 с); уточнение по всему файлу подтягивается плавно за 1,5 секунды.
    /// </summary>
    private Task StartMeasure(string vid, string path)
    {
        if (!Cfg.Bool("normalize", true) || _loud.ContainsKey(vid)) return Task.CompletedTask;
        if (_measuring.TryGetValue(vid, out var running)) return running;
        var task = MeasureBg(vid, path);
        _measuring[vid] = task;
        return task;
    }

    /// <summary>
    /// Перед стартом ждём быструю оценку громкости по началу трека (обычно доли секунды, на слабом ПК — до 2–3 с).
    /// Иначе новый трек первые секунды звучит без поправки (громкие треки — громко), а потом резко «проседает».
    /// Не успели за 3 с — трек начинается с плавного нарастания, за которое поправка успевает подтянуться.
    /// </summary>
    private async Task WaitQuickGain(Track t, string path)
    {
        if (!Cfg.Bool("normalize", true) || _loud.ContainsKey(t.Vid) || _loudPartial.ContainsKey(t.Vid)) return;
        _ = StartMeasure(t.Vid, path);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 3000 && _measuring.ContainsKey(t.Vid)
               && !_loud.ContainsKey(t.Vid) && !_loudPartial.ContainsKey(t.Vid))
            await Task.Delay(40);
        if (t.Timing != null) t.Timing.Loudness = sw.Elapsed.TotalSeconds;
        if (!_loud.ContainsKey(t.Vid) && !_loudPartial.ContainsKey(t.Vid))
        {
            _nextFade = Math.Max(_nextFade, 2.5);
            _hub.Log.Add("skip", $"Громкость «{Short(t.Title, 60)}» ещё измеряется — трек начнётся с плавного нарастания");
        }
    }

    private async Task MeasureBg(string vid, string path)
    {
        try
        {
            var part = await Task.Run(() => Loudness.Measure(path, maxSeconds: 25));
            if (part != null && !_loud.ContainsKey(vid)) { _loudPartial[vid] = new[] { part.Value.Lufs, part.Value.Peak }; GainChanged(vid); }
            var m = await Task.Run(() => Loudness.Measure(path));
            if (m == null) return;
            _loud[vid] = new[] { m.Value.Lufs, m.Value.Peak };
            _loudPartial.TryRemove(vid, out _);
            _loudDirty = true;
            SaveLoudness();
            GainChanged(vid);
        }
        catch (Exception e) { _hub.Log.Add("skip", $"Не удалось измерить громкость: {e.Message}"); }
        finally { _measuring.Remove(vid); }
    }

    /// <summary>Громкость трека измерена, пока он уже играет: плавно подводим поправку (без щелчка).</summary>
    private void GainChanged(string vid)
    {
        if (Current == null || Current.Vid != vid || Loading) return;
        var g = GainDb(vid);
        if (_obsActive) _obsRampUntil = ActionLog.Now + 2;   // OBS-страница сама плавно меняет громкость
        else if (Math.Abs(Player.GainDb - g) >= 0.1) Player.RampGain(g, 1.5);
    }

    public void Wake() => _wake.TrySetResult(true);

    public void ShowToast(string text)
    {
        ToastId++;
        ToastText = text;
    }

    public async Task Run()
    {
        ApplySettings();
        Directory.CreateDirectory(Config.CacheDir);
        YtDlp.CleanPartial(Config.CacheDir);   // недокачанное при прошлом запуске
        TrimCache();
        LoadLoudness();
        RestoreQueue();
        Prefetch();
        _hub.Rewards.ResumePayments();
        _ = ObsWatch();
        _ = PersistLoop();
        _ = CrossfadeWatch();
        while (!_hub.Health.Token.IsCancellationRequested)
        {
            await _wake.Task.WaitAsync(_hub.Health.Token);
            _wake = new TaskCompletionSource<bool>();
            if (Current == null && Queue.Count > 0 &&
                (Cfg.Str("play_mode", "auto") != "manual" || _manualStartRequested))
            {
                _manualStartRequested = false;
                await PlayNext();
            }
            else if (Current == null && Queue.Count == 0 && _suspendedFallback != null)
            {
                // Заказанная очередь закончилась — возвращаем тот же резервный трек с сохранённой позиции.
                var resume = _suspendedFallback;
                _suspendedFallback = null;
                _fbVersion++;
                if (FallbackOn)
                {
                    Queue.Insert(0, resume);
                    await PlayNext();
                }
            }
            else if (Current == null && Queue.Count == 0 && FallbackOn) await PlayFallback();
        }
    }

    // ---------- команды зрителей ----------
    private int SecondsUntil(int queueIndex)
    {
        var s = 0;
        if (Current != null && !Current.Fallback) s += Math.Max(0, Current.Duration - (int)Position);
        for (var i = 0; i < queueIndex && i < Queue.Count; i++) s += Math.Max(0, Queue[i].Duration);
        return s;
    }

    private static string Mins(int sec) => sec < 60 ? "меньше минуты" : $"~{(sec + 30) / 60} мин";

    public string TrackText()
    {
        var cur = Current;
        if (cur == null) return "Сейчас ничего не играет";
        var who = cur.Fallback ? " (резервный плейлист)" : cur.Requester != "" ? $" (заказ: {cur.Requester})" : "";
        var link = cur.PageUrl != "" && !cur.Vid.StartsWith("ym:") ? " " + cur.PageUrl : "";
        return $"Сейчас играет: {cur.Title}{who}{link}";
    }

    public string QueueText()
    {
        var q = Queue.Where(t => !t.Fallback).ToList();
        if (q.Count == 0) return "Очередь пуста — закажите трек за баллы канала";
        var parts = q.Take(5).Select((t, i) => $"{i + 1}. {Short(t.Title, 40)}" + (t.Requester != "" ? $" ({t.Requester})" : ""));
        var more = q.Count > 5 ? $" и ещё {q.Count - 5}" : "";
        return $"В очереди {q.Count}: " + string.Join(" · ", parts) + more + $". Вся очередь ≈ {Mins(SecondsUntil(Queue.Count))}";
    }

    public string MyTrack(string login, string name)
    {
        var idx = Queue.FindIndex(t => t.Login == login);
        if (Current != null && Current.Login == login && idx < 0) return $"{name}, ваш трек «{Short(Current.Title, 50)}» играет сейчас";
        if (idx < 0) return $"{name}, ваших треков в очереди нет";
        var t = Queue[idx];
        var n = Queue.Count(x => x.Login == login);
        var extra = n > 1 ? $" (всего ваших: {n})" : "";
        return $"{name}, «{Short(t.Title, 50)}» — №{idx + 1} в очереди, заиграет через {Mins(SecondsUntil(idx))}{extra}";
    }

    public string CancelOwn(string login, string name)
    {
        var idx = Queue.FindLastIndex(t => t.Login == login && !t.Fallback);
        if (idx < 0)
            return Current != null && Current.Login == login && Current.Pay != ""
                ? $"{name}, играющий трек отменить нельзя. Баллы за заказ не возвращаются"
                : $"{name}, в очереди нет ваших треков (играющий трек отменить нельзя)";
        var t = Queue[idx];
        Queue.RemoveAt(idx);
        ForgetDownload(t);
        Prefetch();
        _hub.Log.Add("music", $"{login} отменил свой заказ «{t.Title}»");
        var paid = RefundPay(t, "заказ отменён", false) ? " Возврат ожидает подтверждения Twitch." : "";
        return $"{name}, «{Short(t.Title, 50)}» убран из очереди.{paid}";
    }

    /// <summary>Скачивает трек (если его ещё нет в кэше) и запускает измерение громкости в фоне.</summary>
    private async Task<string> DownloadAudio(Track t)
    {
        var sw = Stopwatch.StartNew();
        var p = await DownloadRaw(t);
        AfterDownload(t, p, t.Job != null && t.Job.DownloadSec > 0 ? t.Job.DownloadSec : sw.Elapsed.TotalSeconds);
        return p;
    }

    /// <summary>Загрузка, начатая ещё при заказе (сведения и звук одним запуском yt-dlp).</summary>
    private async Task<string> FromJob(Track t, YtJob job)
    {
        var sw = Stopwatch.StartNew();
        var p = await job.File;
        EnsureComplete(t, p);
        AfterDownload(t, p, job.DownloadSec > 0 ? job.DownloadSec : sw.Elapsed.TotalSeconds);
        return p;
    }

    // ---------- проверка, что файл скачан целиком ----------
    /// <summary>Длина звукового файла, с; −1 — не удалось прочитать (это решит плеер при запуске).</summary>
    private static double FileSeconds(string path)
    {
        try
        {
            using var r = new NAudio.Wave.MediaFoundationReader(path);
            return r.TotalTime.TotalSeconds;
        }
        catch { return -1; }
    }

    /// <summary>
    /// Файл заметно короче трека: обрыв загрузки (вылет программы, выключение ПК, сбой сети)
    /// или 30-секундный отрывок вместо песни. Короткие треки и треки без известной длины не проверяем.
    /// </summary>
    private static bool IsTruncated(Track t, double fileSec) =>
        t.Duration >= 40 && fileSec > 0 && fileSec < t.Duration * 0.85 && t.Duration - fileSec > 8;

    /// <summary>Проверяет свежескачанный файл. Обрезанный удаляется, а загрузка считается неудачной.</summary>
    private void EnsureComplete(Track t, string path)
    {
        var sec = FileSeconds(path);
        if (!IsTruncated(t, sec)) return;
        try { File.Delete(path); } catch { }
        _hub.Log.Add("skip", $"Файл «{Short(t.Title, 60)}» короче трека ({(int)sec} с из {t.Duration} с) — удалён");
        throw new ResolveException(t.Vid.StartsWith("ym:") && sec <= 35
            ? "в Яндекс Музыке доступен только отрывок (нужна подписка Плюс)"
            : "файл скачался не полностью");
    }

    // ---------- уведомления в панели ----------
    private int _noticeId;
    private string _noticeText = "";

    /// <summary>Сообщение стримеру в панели (всплывающее, с пометкой ошибки) — чтобы трек не пропадал молча.</summary>
    private void Notice(string text)
    {
        _noticeId++;
        _noticeText = text;
    }

    private void AfterDownload(Track t, string path, double sec)
    {
        if (sec>0.2 && double.IsFinite(sec))
            _downloadSeconds=0.65*_downloadSeconds+0.35*Math.Min(sec,120);
        Touch(path);
        if (t.Timing != null && t.Timing.Download < 0) t.Timing.Download = sec;
        _ = StartMeasure(t.Vid, path);
        TrimCache();
    }

    private async Task<string> DownloadRaw(Track t)
    {
        Directory.CreateDirectory(Config.CacheDir);
        var cached = CachedFile(t.Vid);
        if (cached != null && IsTruncated(t, FileSeconds(cached)))
        {
            // обрезанный файл от прошлых версий или после сбоя — иначе трек обрывался бы при каждом заказе
            _hub.Log.Add("skip", $"В кэше обрезанный файл «{Short(t.Title, 60)}» — скачиваю заново");
            try { File.Delete(cached); } catch { }
            cached = null;
        }
        if (cached != null)
        {
            if (t.Timing != null) { t.Timing.Download = 0; t.Timing.Cache += (t.Timing.Cache == "" ? "" : ", ") + "файл"; }
            return cached;
        }
        if (t.Vid.StartsWith("ym:"))
        {
            var path = Path.Combine(Config.CacheDir, "ym_" + t.Vid[3..] + ".mp3");
            var url = await _hub.Yandex.DirectLink(t.Vid[3..]);
            // пишем потоком во временный файл; в кэш попадает только полностью скачанный
            var tmp = Path.Combine(Config.CacheDir, "ym_" + t.Vid[3..] + ".part.mp3");   // .mp3 в конце — чтобы файл открылся для проверки длины
            try
            {
                using (var resp = await _hub.Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    var expected = resp.Content.Headers.ContentLength;
                    await using (var src = await resp.Content.ReadAsStreamAsync())
                    await using (var dst = File.Create(tmp))
                        await src.CopyToAsync(dst);
                    if (expected is > 0 && new FileInfo(tmp).Length != expected)
                        throw new ResolveException("файл скачался не полностью");
                }
                EnsureComplete(t, tmp);
                File.Move(tmp, path, true);
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            return path;
        }
        // сведения и звук — одним запуском yt-dlp (раньше сведения запрашивались ещё раз перед скачиванием)
        var job = _hub.YtDlp.Fetch(t.PageUrl != "" ? t.PageUrl : "https://www.youtube.com/watch?v=" + t.Vid, t.Source, Config.CacheDir);
        t.Job = job;
        var file = await job.File;
        EnsureComplete(t, file);
        return file;
    }

    private async Task PlayNext()
    {
        var t = Queue[0];
        Queue.RemoveAt(0);
        Current = t;
        Votes.Clear();
        var path = await LoadForPlay(t);
        if (path == null || Current != t) return;
        await WaitQuickGain(t, path);
        if (Current != t) return;
        var resumed = StartPosition(t)>0;
        var ok = TryStart(t, path, out var err);
        if (!ok)
        {
            // повреждённый файл в кэше не должен ломать заказ: удаляем и скачиваем заново (один раз)
            _hub.Log.Add("skip", $"Файл «{t.Title}» не открылся ({err}) — скачиваю заново");
            try { File.Delete(path); } catch { }
            _downloads.Remove(t.Vid);
            t.Job = null;
            path = await LoadForPlay(t);
            if (path == null || Current != t) return;
            ok = TryStart(t, path, out err);
        }
        if (!ok)
        {
            _hub.Doctor.Failed(_hub,"Плеер",err??"");
            _hub.Log.Error($"Плеер не смог открыть «{t.Title}»: файл повреждён или формат не поддерживается ({err})");
            Current = null;
            Wake();
            RefundPay(t, "не удалось открыть звук этого трека", false);
            Notice($"Трек «{Short(t.Title, 60)}» пропущен — файл не открылся ({err})" + (t.Pay == "refunded" ? ". Баллы зрителю возвращены" : ""));
            await TellViewer(t, "не удалось открыть звук этого трека");
            return;
        }
        try
        {
            var url = t.PageUrl != "" ? t.PageUrl : t.Vid.StartsWith("ym:") ? "" : $"https://www.youtube.com/watch?v={t.Vid}";
            _hub.Stats.Played(_hub.Stream.Key, t.Vid, t.Title, url, t.Source, t.Requester, t.Login, t.Duration, t.Fallback);
        }
        catch (Exception e) { _hub.Log.Add("skip", "История треков: " + e.Message); }
        if (!resumed) _hub.Analytics.TrackStarted();
        RememberPlayed(t);
        _hub.Log.Add("music", $"Играет: {t.Title}" + (t.Requester != "" ? $" (заказ {t.Requester})" : ""));
        ShowToast($"♪ {t.Title}");
        LogTiming(t);
        Prefetch();
    }

    /// <summary>Загрузка трека перед стартом. null — не получилось (с баллами и сообщением зрителю уже разобрались) или трек пропущен.</summary>
    private async Task<string> LoadForPlay(Track t)
    {
        Loading = true;
        try
        {
            if (!t.Vid.StartsWith("ym:") && _hub.YtDlp.Installing)
                _hub.Log.Add("music", "Готовлю плеер к первому запуску (загрузка yt-dlp)…");
            return await GetAudio(t);
        }
        catch (Exception e)
        {
            _downloads.Remove(t.Vid);
            if (Current != t) return null;   // пропущен во время загрузки — загрузка отменена, баллы уже обработаны
            var reason = Reason(e);
            _hub.Doctor.Failed(_hub,t.Vid.StartsWith("ym:")?"Яндекс":reason.Contains("не полностью")?"Целостность":reason.Contains("звук")?"Формат":"Загрузка",reason);
            // YouTube не отдал трек — пробуем найти этот же трек в Яндекс Музыке
            var (path, ymWhy) = await YandexInstead(t, reason);
            if (path != null) return path;
            Loading = false;
            // причина целиком: и почему не YouTube, и почему не помогла Яндекс Музыка
            var full = ymWhy != null ? $"YouTube: {reason}; Яндекс Музыка: {ymWhy}" : reason;
            _hub.Log.Error($"Не удалось загрузить «{t.Title}»: {full}");
            if (Current == t) Current = null;
            Wake();
            RefundPay(t, full, false);
            Notice($"Трек «{Short(t.Title, 60)}» пропущен — {full}" + (t.Pay == "refunded" ? ". Баллы зрителю возвращены" : ""));
            await TellViewer(t, full);
            return null;
        }
        finally { Loading = false; }
    }

    internal static double StartPosition(Track t) => t.Fallback ? t.ResumeAt :
        t.ResumeAt > 3 && (t.Duration <= 0 || t.ResumeAt < t.Duration - 5) ? t.ResumeAt - 2 : 0;

    private bool TryStart(Track t, string path, out string error)
    {
        error = "";
        try
        {
            var startAt = StartPosition(t);
            var sw = Stopwatch.StartNew();
            StartPlayback(t, path, startAt);
            t.ResumeAt = 0;
            if (t.Timing != null && t.Timing.Player < 0) t.Timing.Player = sw.Elapsed.TotalSeconds;
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    // ---------- замеры времени заказа ----------
    private readonly List<(string Stream, double Sec)> _startTimes = new();
    private static readonly System.Globalization.CultureInfo Ru = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
    private static string Sec(double x) => x.ToString("0.0", Ru) + " с";

    /// <summary>Строка в журнал (тип «Диагностика»): сколько занял каждый шаг заказа до звука.</summary>
    private void LogTiming(Track t)
    {
        var tm = t.Timing;
        if (tm == null || tm.Logged) return;
        tm.Logged = true;
        tm.Total = tm.Sw.Elapsed.TotalSeconds;
        if (tm.Loudness < 0) tm.Loudness = 0;   // старт ждёт только быструю оценку громкости (WaitQuickGain)
        var parts = new List<string>();
        if (tm.Priority >= 0) parts.Add("приоритет " + Sec(tm.Priority));
        if (tm.Search >= 0) parts.Add("поиск " + Sec(tm.Search));
        if (tm.Info >= 0) parts.Add("сведения " + Sec(tm.Info));
        if (tm.Download >= 0) parts.Add("загрузка " + Sec(tm.Download));
        parts.Add("громкость " + Sec(tm.Loudness) + (_loud.ContainsKey(t.Vid) ? "" : " (в фоне)"));
        if (tm.Player >= 0) parts.Add("плеер " + Sec(tm.Player));
        parts.Add("всего " + Sec(tm.Total));
        var cache = tm.Cache != "" ? $" (из кэша: {tm.Cache})" : "";
        var wait = tm.Immediate ? "" : " (ждал своей очереди)";
        _hub.Log.Add("debug", $"Заказ «{Short(t.Title, 60)}»: {string.Join(" · ", parts)}{cache}{wait}");
        if (tm.Immediate)
        {
            _startTimes.Add((_hub.Stream.Key, tm.Total));
            if (_startTimes.Count > 500) _startTimes.RemoveAt(0);
        }
    }

    /// <summary>Среднее время «заказ → звук» за текущий стрим (только заказы в пустую очередь).</summary>
    public (double Avg, int Count) AvgStart()
    {
        var key = _hub.Stream.Key;
        var list = _startTimes.Where(x => x.Stream == key).Select(x => x.Sec).ToList();
        return list.Count == 0 ? (0, 0) : (Math.Round(list.Average(), 1), list.Count);
    }

    // ---------- запасной источник: Яндекс Музыка ----------
    private static readonly Regex TitleJunk = new(
        @"\s*[\(\[](?:official|officiall?y|video|audio|lyrics?|lyric video|music video|mv|hd|hq|4k|премьера|клип|official music video|visuali[sz]er|текст|караоке|remaster(?:ed)?[^\)\]]*|\d{4})[^\)\]]*[\)\]]|\s*\|.*$|\s*(?:official\s+(?:music\s+)?video|lyrics?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Чистое «исполнитель — название» для поиска: без «(Official Video)», «[HD]», «| Премьера» и т. п.</summary>
    public static string CleanTitle(string title)
    {
        var s = TitleJunk.Replace(title ?? "", "");
        s = Regex.Replace(s, @"\s+(?:ft\.?|feat\.?)\s+.*$", "", RegexOptions.IgnoreCase);
        return Regex.Replace(s, @"\s{2,}", " ").Trim(' ', '-', '–', '—');
    }

    /// <summary>
    /// Скачивает тот же трек из Яндекс Музыки. Path = null — не получилось; Why — почему (null, если Яндекс не пробовали:
    /// запасной источник выключен или Яндекс не подключён).
    /// </summary>
    private async Task<(string Path, string Why)> YandexInstead(Track t, string reason)
    {
        if (t.Vid.StartsWith("ym:") || !Cfg.Bool("yandex_fallback", true) || _hub.Yandex.Token == "") return (null, null);
        var query = CleanTitle(t.Title);
        if (query.Length < 2) return (null, null);
        var orig = (t.Vid, t.Title, t.PageUrl, t.Source, t.Duration);
        try
        {
            var choices=await _hub.Yandex.Candidates(query);
            var y=SourcePolicy.Match(choices,query,t.Artist,t.Duration);
            if(y==null)
            {
                _hub.SourceStats.NoMatch++;
                _hub.Log.Add("skip",$"Яндекс Музыка · проверено {choices.Count}, нет уверенного совпадения для «{Short(t.Title,80)}» ({t.Duration} с)");
                return (null,"нет точного совпадения по названию, исполнителю и длительности");
            }
            if (Current != t) return (null, null);
            var oldTitle = t.Title;
            t.Vid = "ym:" + y.Id; t.Title = y.Title; t.PageUrl = y.Url; t.Source = "yandex";
            if (y.Duration > 0) t.Duration = y.Duration;
            Loading = true;
            var path = await GetAudio(t);
            _hub.SourceStats.Fallback++;
            _hub.Log.Add("music", $"YouTube не отдал «{oldTitle}» ({reason}) — играет из Яндекс Музыки: {y.Title}");
            Notice($"YouTube не отдал «{Short(oldTitle, 50)}» ({reason}) — играет из Яндекс Музыки");
            return (path, null);
        }
        catch (Exception e)
        {
            _hub.Log.Add("skip", $"Яндекс Музыка как запасной источник: {e.Message}");
            // подмена не удалась — возвращаем трек как был, чтобы в журнале и в чате было исходное название
            _downloads.Remove(t.Vid);
            (t.Vid, t.Title, t.PageUrl, t.Source, t.Duration) = orig;
            return (null, e is ResolveException or YandexException ? e.Message : "ошибка ответа Яндекс Музыки");
        }
    }

    /// <summary>Понятная причина ошибки на русском.</summary>
    public static string Reason(Exception e) => e is ResolveException ? e.Message : YtDlp.Explain(e.Message);

    /// <summary>Сообщает зрителю в чат, что его трек не удалось включить.</summary>
    private async Task TellViewer(Track t, string reason)
    {
        if (t.Login == "" || !Cfg.Bool("chat_errors", true)) return;
        var title = t.Title.Length > 80 ? t.Title[..80] + "…" : t.Title;
        var refund = t.Pay == "refunded" ? ". Баллы возвращены" : "";
        try { await _hub.Twitch.SendChat($"@{t.Requester}, не удалось включить «{title}»: {reason}. Трек пропущен{refund}"); }
        catch (Exception e) { _hub.Log.Add("skip", $"Не удалось написать в чат: {e.Message}"); }
    }

    /// <summary>Мягкий сигнал о новом заказе (настройки «Музыка → Звук при заказе»).</summary>
    public void PlayChime(bool force = false)
    {
        if (!force && !Cfg.Bool("order_sound", true)) return;
        try { Chime.Play(Cfg.Str("order_sound_style", "bell"), Cfg.Int("order_sound_volume", 50), Cfg.Str("audio_device"), force); }
        catch (Exception e) { _hub.Log.Add("skip", $"Звук заказа: {e.Message}"); }
    }

    private Task<string> GetAudio(Track t)
    {
        if (_downloads.TryGetValue(t.Vid, out var task) && !task.IsFaulted && !task.IsCanceled) return task;
        task = DownloadAudio(t);
        _downloads[t.Vid] = task;
        return task;
    }

    public readonly Dictionary<string,string> Checks = new();
    public void RetryChecks()
    {
        foreach (var t in Queue.Take(Ahead))
            if (Checks.GetValueOrDefault(t.Vid)?.StartsWith("Ошибка") == true)
                _downloads.Remove(t.Vid);
        Prefetch();
    }
    private async Task CheckNext(Track t,Task<string> download)
    {
        Checks[t.Vid]="Проверка";
        bool CurrentCheck() => _downloads.GetValueOrDefault(t.Vid)==download && Queue.Contains(t);
        try
        {
            var path=await download;
            await Task.Run(() => {
                using var reader=new NAudio.Wave.MediaFoundationReader(path);
                int size=reader.WaveFormat.AverageBytesPerSecond/2;
                var buf=System.Buffers.ArrayPool<byte>.Shared.Rent(size);
                try { if(reader.Read(buf,0,size)==0) throw new IOException("Нет звука в файле"); }
                finally { System.Buffers.ArrayPool<byte>.Shared.Return(buf); }
            });
            if (CurrentCheck()) Checks[t.Vid]="Готов";
        }
        catch(Exception ex)
        {
            if (!CurrentCheck()) return;
            Checks[t.Vid]="Ошибка чтения или загрузки";
            Notice($"Проверьте следующий трек «{t.Title}». При старте будет повторная попытка.");
            _hub.Log.Add("skip",$"Проверка «{t.Title}»: {ex.Message}");
            if (download.IsFaulted || download.IsCanceled) _downloads.Remove(t.Vid);
        }
    }

    private double _downloadSeconds=6;
    private double _nextWindowCheck;
    public int Ahead {get; private set;}=2;

    private int TargetWindow()
    {
        if (!Cfg.Bool("adaptive_prefetch",true)) return 2;
        return PlaybackPolicy.Window(_downloadSeconds,Queue.FirstOrDefault()?.Duration??0,
            (Current?.Duration??0)-Position,_hub.Health.Interval>=1000 || _hub.S.Str("ui.performance")=="eco");
    }

    private double Transition(Track cur, Track next,double total)
    {
        if(!Cfg.Bool("smart_crossfade",true)) return CrossfadeSec;
        double? Level(string id) =>
            (_loud.TryGetValue(id,out var m) || _loudPartial.TryGetValue(id,out m)) &&
            m.Length>=2 && double.IsFinite(m[0]) ? m[0]+GainDb(id) : null;
        return PlaybackPolicy.Fade(CrossfadeSec,total,next.Duration,(Level(cur.Vid)-Level(next.Vid))??0);
    }

    private void Prefetch()
    {
        Ahead=TargetWindow();
        foreach (var key in Checks.Keys.Where(k=>!Queue.Take(Ahead).Any(t=>t.Vid==k)).ToArray()) Checks.Remove(key);
        foreach (var t in Queue.Take(Ahead).ToList())
        {
            if (_downloads.ContainsKey(t.Vid) && Checks.ContainsKey(t.Vid)) continue;
            var task = GetAudio(t);
            _ = CheckNext(t,task);
        }
        // не держим в памяти задачи давно сыгранных треков
        if (_downloads.Count > 30)
        {
            var keep = new HashSet<string>(Queue.Select(q => q.Vid));
            if (Current != null) keep.Add(Current.Vid);
            foreach (var k in _downloads.Keys.Where(k => !keep.Contains(k)).ToList()) _downloads.Remove(k);
        }
    }

    /// <summary>Запуск трека: в OBS (если выбран этот режим и OBS-страница на связи) или в программе.</summary>
    private void StartPlayback(Track t, string path, double startAt)
    {
        _curPath = path;
        _devRetries = 0;
        var fadeIn = _nextFade;
        _nextFade = 0;
        var gain = GainDb(t.Vid);
        if (gain != 0) _hub.Log.Add("skip", $"Громкость «{t.Title}» выровнена на {gain:+0.0;-0.0} дБ");
        if (ObsMode && ObsConnected && !_obsFailed.Contains(t.Vid))
        {
            Player.Stop();
            _obsGen = Player.Gen;
            _obsActive = true;
            _obsPath = path;
            _obsPos = _obsStart = startAt;
            _obsPaused = false;
            _obsFade = fadeIn;
            return;
        }
        if (ObsMode && !ObsConnected && !_obsWarned)
        {
            _obsWarned = true;
            _hub.Log.Error("Музыка: выбран режим «в OBS», но источник с плеером в OBS не открыт — играю из программы. Добавьте в OBS источник «Браузер» с адресом из раздела «Музыка».");
        }
        _obsActive = false;
        Player.Play(path, OnEnd, gain, startAt, fadeIn);
    }

    /// <summary>Переносит текущий трек из OBS в программу с того же места.</summary>
    private void MoveToApp(string why)
    {
        if (!_obsActive || Current == null) { _obsActive = false; return; }
        var t = Current;
        var paused = _obsPaused;
        _obsActive = false;
        _hub.Log.Add("music", $"Продолжаю «{t.Title}» в программе ({why})");
        try
        {
            _curPath = _obsPath;
            _devRetries = 0;
            Player.Play(_obsPath, OnEnd, GainDb(t.Vid), _obsPos);
            if (paused) Player.SetPaused(true);
        }
        catch (Exception e)
        {
            _hub.Log.Error($"Плеер не смог открыть «{t.Title}»: {e.Message}");
            if (_obsPos < PaySeconds) RefundPay(t, "не удалось продолжить трек"); else ConfirmPay(t);
            Current = null;
            Wake();
        }
    }

    /// <summary>Если OBS закрыли посреди трека — через 4 с музыка продолжится в программе.</summary>
    private readonly PlaybackWatch watch=new();
    private void CheckProgress()
    {
        var t=Current;
        var pos=Position;
        if(!watch.Stalled(t,Player.Gen,_obsActive,Loading || IsPaused,pos,Environment.TickCount64)) return;
        _hub.Log.Error("Позиция трека не менялась 15 секунд. Восстанавливаю воспроизведение.");
        _hub.Doctor.Failed(_hub,"Плеер","зависание");
        if(_obsActive){MoveToApp("позиция в OBS не меняется");return;}
        if(ResumeAfterDeviceError("позиция не меняется",pos,false))return;
        Player.Stop();
        if(t.Pay=="pending"){
            if(pos<PaySeconds)RefundPay(t,"плеер завис");else ConfirmPay(t);
        }
        Current=null;
        Notice("Не удалось восстановить звук. Перехожу к следующему треку.");
        Wake();
    }

    private long nextTrim;
    private void TrimCaches()
    {
        if(Environment.TickCount64<nextTrim)return;
        nextTrim=Environment.TickCount64+60000;
        foreach(var k in _infoCache.Where(x=>ActionLog.Now-x.Value.Ts>=21600).Select(x=>x.Key).ToArray())
            _infoCache.Remove(k);
        if(_obsFailed.Count>256)_obsFailed.Clear();
        var keep=Queue.Select(x=>x.Vid).ToHashSet();
        if(Current!=null)keep.Add(Current.Vid);
        foreach(var k in _downloads.Where(x=>x.Value.IsCompleted && !keep.Contains(x.Key)).Select(x=>x.Key).ToArray())
            _downloads.Remove(k);
        foreach(var cache in new[]{_loud,_loudPartial}){
            int excess=cache.Count-(cache==_loud?2000:128);
            if(excess>0)foreach(var k in cache.Keys.Where(k=>!keep.Contains(k)).Take(excess))
                cache.TryRemove(k,out _);
        }
    }

    private async Task ObsWatch()
    {
        while (!_hub.Health.Token.IsCancellationRequested)
        {
            await Task.Delay(1000);
            if(_hub.Health.Token.IsCancellationRequested)return;
            try {
                if (_obsActive && !ObsConnected) MoveToApp("OBS-плеер не отвечает");
                CheckProgress();
                TrimCaches();
                SaveLoudness();
            } catch(Exception e){_hub.Log.Error("Контроль плеера · "+e.Message);}
        }
    }

    // ---------- плавный переход между треками (кроссфейд) ----------
    private double _nextFade, _obsFade;
    private int _xfadeGen = -1;
    private string _prepicked = "";
    public int CrossfadeSec => Math.Clamp(Cfg.Int("crossfade", 4), 0, 12);

    /// <summary>
    /// За N секунд до конца трека запускает следующий поверх затухающего. Следующий трек должен быть уже скачан,
    /// иначе переход обычный. Резервный трек выбирается заранее (уступит место, если придёт заказ).
    /// </summary>
    private async Task CrossfadeWatch()
    {
        while (!_hub.Health.Token.IsCancellationRequested)
        {
            await Task.Delay(250);
            try
            {
                if (ActionLog.Now>=_nextWindowCheck)
                {
                    _nextWindowCheck=ActionLog.Now+5;
                    if (Queue.Count>0 && TargetWindow()!=Ahead) Prefetch();
                }
                var cf = CrossfadeSec;
                var cur = Current;
                // баллы за заказ списываются, когда трек отыграл первые 30 секунд
                if (ShouldConfirm(cur,Loading,Position)) ConfirmPay(cur);
                if (Cfg.Str("play_mode", "auto") == "manual" && !_manualStartRequested) continue;
                if (cf <= 0 || cur == null || Loading || IsPaused) continue;
                var gen = _obsActive ? _obsGen : Player.Gen;
                if (gen == _xfadeGen) continue;
                var total = _obsActive ? cur.Duration : Player.Total;
                if (total < (Cfg.Bool("smart_crossfade",true)?6:cf*3)) continue;   // очень короткий трек — без перехода
                var left = total - Position;
                // резервный трек выбираем заранее, чтобы успел скачаться
                if (Queue.Count == 0 && _suspendedFallback == null && FallbackOn && left <= cf + (Cfg.Bool("adaptive_prefetch",true)?Math.Clamp(_downloadSeconds*2+5,15,100):15) && _prepicked != cur.Id)
                {
                    _prepicked = cur.Id;
                    try { await LoadFallback(); } catch { }
                    var fb = Queue.Count == 0 && Current == cur && FallbackOn && _suspendedFallback == null ? NextFallback() : null;
                    if (fb != null) { Queue.Add(fb); Prefetch(); }
                }
                if (Current != cur || IsPaused || gen != (_obsActive ? _obsGen : Player.Gen)) continue;
                if (left > cf || left <= 0.3 || Queue.Count == 0) continue;
                var next = Queue[0];
                if (!_downloads.TryGetValue(next.Vid, out var task) || !task.IsCompletedSuccessfully) continue;
                if (!File.Exists(task.Result)) continue;
                if (Cfg.Bool("smart_crossfade",true) && Checks.GetValueOrDefault(next.Vid)!="Готов") continue;
                var fade=Transition(cur,next,total);
                left=total-Position;
                if(left>fade || left<=0.3) continue;
                _xfadeGen = gen;
                ConfirmPay(cur);   // трек доигран (короткий трек — до 30 секунд)
                HandOff(Math.Min(fade,left));
            }
            catch (Exception e) { _hub.Log.Add("skip", "Плавный переход: " + e.Message); }
        }
    }

    /// <summary>Текущий трек плавно уступает место следующему (он уже скачан): кроссфейд за fade секунд.</summary>
    private void HandOff(double fade)
    {
        _nextFade = fade;
        if (_obsActive) { _obsActive = false; OnEnd(_obsGen, ""); }
        else
        {
            Player.FadeOut(fade);
            Current = null;
            Wake();
        }
    }

    /// <summary>
    /// Пришёл заказ во время резервного трека: сохраняем его позицию и останавливаем вывод.
    /// После всей заказанной очереди этот же трек будет продолжен с сохранённого места.
    /// </summary>
    private void SuspendFallbackForOrders()
    {
        var fb = Current;
        if (fb?.Fallback != true) return;

        fb.ResumeAt = Math.Max(0, Position);
        _suspendedFallback = fb;
        _fbVersion++;
        if (_obsActive)
        {
            // OBS увидит active=false при следующем опросе; текущая позиция уже сохранена.
            _obsActive = false;
            _obsPaused = false;
        }
        else
        {
            // Stop не вызывает OnEnd, поэтому заказанная очередь не будет затронута.
            Player.Stop();
        }
        Current = null;
        _hub.Log.Add("music", $"Резервный трек поставлен на паузу на {fb.ResumeAt:0} с: {fb.Title}");
    }

    /// <summary>Опрос от OBS-страницы: она сообщает позицию/окончание/ошибку и получает, что играть.</summary>
    public object ObsPoll(int gen, double pos, int ended, string err)
    {
        var wasConnected = ObsConnected;
        _obsSeen = DateTime.UtcNow;
        if (!wasConnected) { _obsWarned = false; _hub.Log.Add("music", "OBS-плеер подключён"); }
        if (_obsActive && gen == _obsGen)
        {
            if (pos > 0) _obsPos = pos;
            if (!string.IsNullOrEmpty(err))
            {
                _hub.Log.Add("skip", $"OBS-плеер: {err}");
                if (Current != null) _obsFailed.Add(Current.Vid);
                MoveToApp("OBS не смог открыть этот файл");
            }
            else if (ended == gen)
            {
                _obsActive = false;
                OnEnd(gen, "");
            }
        }
        var active = _obsActive;
        var gainLin = Player.Volume * Player.Duck * Math.Pow(10, (Current != null ? GainDb(Current.Vid) : 0) / 20);
        return new
        {
            gen = active ? _obsGen : 0,
            src = active ? $"/api/music/audio/{_obsGen}{Path.GetExtension(_obsPath)}" : "",
            start = _obsStart,
            paused = active && _obsPaused,
            gain = Math.Round(gainLin, 4),
            fade = Math.Round(_obsFade, 2),
            ramp = ActionLog.Now < _obsRampUntil ? 1.5 : 0,   // громкость трека измерена после старта — менять плавно
        };
    }

    // ---------- устройство звука пропало посреди трека ----------
    private string _curPath = "";
    private int _devRetries;

    /// <summary>
    /// Воспроизведение оборвалось с ошибкой (выдернули наушники, отключили колонки, сменили устройство):
    /// продолжаем тот же трек с того же места — сначала на выбранном устройстве, затем на системном по умолчанию.
    /// true — трек продолжается.
    /// </summary>
    private bool ResumeAfterDeviceError(string error, double? saved = null, bool? wasPaused = null)
    {
        var t = Current;
        if (t == null || _obsActive || _devRetries >= 3 || string.IsNullOrEmpty(_curPath) || !File.Exists(_curPath)) return false;
        var pos = saved ?? Player.Position;
        var paused = wasPaused ?? Player.Paused;
        var before = Player.DeviceName;
        _devRetries++;
        try
        {
            // первая попытка — снова «как в настройках» (если выбранного устройства больше нет, плеер сам возьмёт системное),
            // дальше — принудительно системное по умолчанию
            Player.Play(_curPath, OnEnd, GainDb(t.Vid), Math.Max(0, pos - 0.5), 0.3, useDefault: _devRetries > 1);
            if (paused) Player.SetPaused(true);
            var where = Player.DeviceName != before && before != "" ? $"«{before}» → «{Player.DeviceName}»" : $"«{Player.DeviceName}»";
            _hub.Log.Error($"Звук: устройство перестало отвечать ({error}). «{t.Title}» продолжается с {(int)pos} с: {where}");
            if (Player.DeviceName != before) Notice($"Устройство звука отключилось — музыка продолжается на «{Player.DeviceName}»");
            return true;
        }
        catch (Exception e)
        {
            _hub.Log.Add("skip", $"Звук: не удалось продолжить на другом устройстве ({e.Message})");
            return _devRetries < 3 && ResumeAfterDeviceError(error,pos,paused);
        }
    }

    private void OnEnd(int gen, string error)
    {
        if (gen != Player.Gen) return;
        if (error != "" && ResumeAfterDeviceError(error)) return;
        if (error != "")
        {
            _hub.Log.Error($"Плеер: воспроизведение прервалось ({error})");
            if (Current != null) Notice($"Трек «{Short(Current.Title, 60)}» прервался: нет рабочего устройства звука ({error})");
        }
        if (error == "") ConfirmPay(Current);   // доиграл до конца (короткий трек — раньше 30 секунд)
        else if (Current?.Pay == "pending") { if (Position < PaySeconds) RefundPay(Current, "воспроизведение прервалось"); else ConfirmPay(Current); }
        Current = null;
        Wake();
    }

    // ---------- управление ----------
    /// <summary>Пропуск текущего трека. by — кто пропустил: от этого зависит, вернутся ли баллы за заказ.</summary>
    public bool Skip(string reason = "", SkipBy by = SkipBy.Staff)
    {
        if (Current == null) return false;
        var title = Current.Title;
        var t = Current;
        SettleOnStop(t, by);
        if (CrossfadeSec > 0 && !_obsActive) Player.FadeOut(0.6); else Player.Stop();   // пропуск — короткое затухание без щелчка
        _nextFade = CrossfadeSec > 0 ? 0.6 : 0;
        _obsActive = false;
        Current = null;
        if (Loading) ForgetDownload(t);   // пропущен, пока скачивался — останавливаем загрузку
        _hub.Log.Add("music", $"Пропущен: {title}" + (reason != "" ? $" ({reason})" : ""));
        Wake();
        return true;
    }

    /// <summary>Поставить на паузу или снять с неё. Возвращает новое состояние паузы.</summary>
    /// <summary>Ручной запуск очереди в режиме «по кнопке».</summary>
    public void StartQueued()
    {
        if (Queue.Count == 0) return;
        _manualStartRequested = true;
        if (Current?.Fallback == true) SuspendFallbackForOrders();
        Wake();
    }

    public bool SetPaused(bool paused)
    {
        if (IsPaused != paused) TogglePause();
        return IsPaused;
    }

    public bool TogglePause()
    {
        if (_obsActive) { _obsPaused = !_obsPaused; return _obsPaused; }
        Player.SetPaused(!Player.Paused);
        return Player.Paused;
    }

    public void SetVolume(int v)
    {
        Cfg["volume"] = Math.Max(0, Math.Min(100, v));
        _hub.Settings.Save();
        ApplySettings();
    }

    /// <summary>Стример или модератор убрал трек из очереди: загрузка останавливается, баллы возвращаются.</summary>
    public Track Remove(string id)
    {
        var t = Queue.FirstOrDefault(x => x.Id == id);
        if (t == null) return null;
        Queue.Remove(t);
        ForgetDownload(t);
        Prefetch();
        RefundPay(t, "трек убран из очереди");
        return t;
    }

    /// <summary>Очистить очередь заказов: баллы за все неподтверждённые заказы возвращаются одним сообщением.</summary>
    public int ClearQueue()
    {
        var removed = Queue.ToList();
        Queue.Clear();
        foreach (var t in removed) ForgetDownload(t);
        return RefundMany(removed, "очередь очищена");
    }

    public void Move(string id, int delta)
    {
        var i = Queue.FindIndex(x => x.Id == id);
        if (i < 0) return;
        var t = Queue[i];
        Queue.RemoveAt(i);
        Queue.Insert(Math.Max(0, Math.Min(Queue.Count, i + delta)), t);
        Prefetch();
    }

    public string VoteSkip(ChatMsg msg)
    {
        var cur = Current;
        if (cur == null) return "Сейчас ничего не играет";
        if (!Cfg.Bool("skip_vote_enabled", true) && !msg.IsMod) return "Голосование за пропуск выключено";
        if (msg.IsMod || (cur.Login != "" && msg.Login == cur.Login))
        {
            // модератор — как стример (ранний пропуск возвращает баллы); заказчик пропускает свой трек — баллы списываются
            Skip($"!skip от {msg.Login}", cur.Login != "" && msg.Login == cur.Login ? SkipBy.Requester : SkipBy.Staff);
            _hub.Stats.Music(_hub.Stream.Key, "vote_skip", "ok", msg.Login, msg.Name, cur.Title);
            return $"Трек «{cur.Title}» пропущен";
        }
        var need = Math.Max(1, Cfg.Int("skip_votes", 3));
        if (Votes.Contains(msg.Login)) return $"{msg.Name}, вы уже голосовали ({Votes.Count}/{need})";
        Votes.Add(msg.Login);
        if (Votes.Count >= need)
        {
            Skip("голосование", SkipBy.Vote);
            _hub.Stats.Music(_hub.Stream.Key, "vote_skip", "ok", msg.Login, msg.Name, cur.Title);
            return $"Голосование: трек «{cur.Title}» пропущен";
        }
        return $"Голос за пропуск принят ({Votes.Count}/{need})";
    }

    // ---------- чёрный список исполнителей и каналов ----------
    private static readonly Regex ArtistSplit = new(@"\s*(?:,|&|/|;|\bfeat\.?|\bft\.?|\bx\b|\bи\b)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TitleArtist = new(@"^(.+?)\s+[-–—]\s+.+$", RegexOptions.Compiled);

    /// <summary>Исполнители трека: из сведений источника и из названия вида «Исполнитель — Песня».</summary>
    public static List<string> ArtistsOf(Track t)
    {
        var raw = new List<string>();
        if (!string.IsNullOrWhiteSpace(t.Artist)) raw.Add(t.Artist);
        var m = TitleArtist.Match(t.Title ?? "");
        if (m.Success) raw.Add(m.Groups[1].Value);
        return raw.SelectMany(r => ArtistSplit.Split(r)).Select(a => a.Trim().Trim('"', '«', '»')).Where(a => a.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly Regex YtId = new(@"^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);

    /// <summary>Обложка трека: сохранённая (Яндекс) или превью видео YouTube (16:9, без чёрных полос).</summary>
    public static string CoverOf(Track t)
    {
        if (!string.IsNullOrEmpty(t.Cover)) return t.Cover;
        return YtId.IsMatch(t.Vid ?? "") ? $"https://i.ytimg.com/vi/{t.Vid}/mqdefault.jpg" : "";
    }

    private JsonArray CfgList(string k)
    {
        if (Cfg[k] is not JsonArray a) Cfg[k] = a = new JsonArray();
        return a;
    }

    private static string Norm(string s) => (s ?? "").Trim().TrimStart('@').ToLowerInvariant();

    /// <summary>Причина отказа, если исполнитель или канал трека в чёрном списке; иначе null.</summary>
    public string BlockedBy(Track t)
    {
        var artists = Cfg.StrList("blocked_artists").Select(Norm).Where(a => a != "").ToList();
        if (artists.Count > 0)
        {
            var have = ArtistsOf(t).Select(Norm).ToList();
            var title = " " + Regex.Replace(Norm(t.Title), @"[^\p{L}\p{N}]+", " ") + " ";
            foreach (var a in artists)
            {
                var words = " " + Regex.Replace(a, @"[^\p{L}\p{N}]+", " ").Trim() + " ";
                if (have.Contains(a) || (words.Trim().Length >= 3 && title.Contains(words)))
                    return "исполнитель в чёрном списке";
            }
        }
        var channels = Cfg.StrList("blocked_channels").Select(Norm).Where(c => c != "").ToList();
        if (channels.Count > 0 && (t.Channel != "" || t.ChannelId != ""))
        {
            var keys = new[] { Norm(t.Channel) }.Concat(t.ChannelId.Split(' ').Select(Norm)).Where(k => k != "").ToList();
            foreach (var c in channels)
            {
                // в списке может быть название, @псевдоним, ID канала или ссылка на него
                var key = c.Contains("youtube.com/") ? Norm(c.Split('/').Last(x => x != "")) : c;
                if (keys.Contains(key)) return "канал YouTube в чёрном списке";
            }
        }
        return null;
    }

    /// <summary>Добавляет исполнителя или канал текущего трека в чёрный список и пропускает трек.</summary>
    public string BlockCurrent(string what)
    {
        var cur = Current ?? throw new UserError("Сейчас ничего не играет");
        string item;
        if (what == "artist")
        {
            item = ArtistsOf(cur).FirstOrDefault() ?? throw new UserError("Не удалось определить исполнителя этого трека");
            CfgList("blocked_artists").Add(item);
        }
        else if (what == "channel")
        {
            if (cur.Channel == "") throw new UserError("У этого трека нет канала YouTube");
            item = cur.Channel;
            CfgList("blocked_channels").Add(item);
        }
        else
        {
            item = cur.Title;
            CfgList("blocked_tracks").Add(cur.Vid != "" ? cur.Vid : cur.Title);
        }
        _hub.Settings.Save();
        // заказы того же исполнителя или канала, уже стоящие в очереди, тоже убираем (баллы за них возвращаются)
        var removed = what == "track" ? new List<Track>() : Queue.Where(q => !q.Fallback && BlockedBy(q) != null).ToList();
        foreach (var q in removed) { Queue.Remove(q); ForgetDownload(q); }
        RefundMany(removed, "трек заблокирован стримером");
        Skip("заблокирован", SkipBy.Block);
        return $"«{item}» в чёрном списке" + (removed.Count > 0 ? $", из очереди убрано: {removed.Count}" : "");
    }

    public object State()
    {
        var cur = Current;
        object curObj = null;
        if (cur != null)
            curObj = new
            {
                id = cur.Id, vid = cur.Vid, title = cur.Title, page_url = cur.PageUrl, duration = cur.Duration,
                requester = cur.Requester, login = cur.Login, priority = cur.Priority, source = cur.Source,
                paid = cur.Redemption != null, position = Math.Round(Position, 1), paused = IsPaused,
                gain_db = GainDb(cur.Vid), in_obs = _obsActive,
                loading = Loading, views = cur.Views, liked = IsLiked(cur.Vid),
                artist = string.Join(", ", ArtistsOf(cur)), channel = cur.Channel, cover = CoverOf(cur),
            };
        return new
        {
            current = curObj,
            queue = Queue.Select(t => t.Public()).ToList(),
            volume = Cfg.Int("volume", 60),
            votes = Votes.Count,
            votes_needed = Cfg.Int("skip_votes", 3),
            toast = new { id = ToastId, text = ToastText },
            notice = new { id = _noticeId, text = _noticeText },
            output = Cfg.Str("output", "app"),
            fallback_status = FallbackStatus, fallback_version = _fbVersion,
            liked_count = LikedItems.Count,
            restored = ActionLog.Now - RestoredAt < 60 ? RestoredInfo : "",
            obs_connected = ObsConnected,
            auto_confirm = Cfg.Bool("auto_confirm",true),
            pay = cur?.Pay ?? "",
            avg_start = AvgStart() is var a && a.Count > 0 ? new { sec = a.Avg, count = a.Count } : null,
            bench = BenchState(),
        };
    }
}
