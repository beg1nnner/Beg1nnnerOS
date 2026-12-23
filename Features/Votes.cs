using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Twitch;

namespace Beg1nnnerOS.Features;

/// <summary>
/// Опросы и прогнозы Twitch прямо из программы: запуск, живые результаты, завершение,
/// выбор победителя, итоги в чат и источник для OBS (/votes). Настройки — раздел «votes».
/// </summary>
public sealed class Votes
{
    public const string PollScope = "channel:manage:polls";

    private readonly Hub _hub;
    private JsonObject _poll;            // последние данные от Twitch (сырые)
    private string _pollError = "";
    private double _fetchedAt, _viewedAt;
    private string _lastPollId = "";
    private string _pollStatus = "";

    public Votes(Hub hub) => _hub = hub;
    private JsonObject Cfg => _hub.S.Obj("votes") ?? new JsonObject();
    private TwitchClient Tw => _hub.Twitch;

    public bool HasPollScope => Tw.Streamer.Scopes.Contains(PollScope);

    // ---------- фоновое обновление ----------
    /// <summary>Пока идёт опрос/прогноз или открыта панель/оверлей — опрашиваем Twitch раз в 3 с, иначе раз в минуту.</summary>
    public async Task Run()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));
        while (true)
        {
            var now = ActionLog.Now;
            var busy = IsActive(_poll) || now - _viewedAt < 30;
            if (Tw.Streamer.Ready && (busy || now - _fetchedAt > 60))
            {
                try { await Refresh(); } catch (Exception e) { _hub.Log.Add("error", "Опросы/прогнозы: " + e.Message); }
            }
            await Task.Delay(TimeSpan.FromSeconds(busy ? 3 : 10));
        }
    }

    private static bool IsActive(JsonObject o) => o != null && o.Str("status") is "ACTIVE" or "LOCKED";

    public async Task Refresh()
    {
        if (!Tw.Streamer.Ready) return;
        _fetchedAt = ActionLog.Now;
        if (HasPollScope)
        {
            try
            {
                var p = TwitchClient.First(await Tw.Api(HttpMethod.Get, "/polls",
                    new() { ["broadcaster_id"] = Tw.BroadcasterId, ["first"] = "1" })) as JsonObject;
                _pollError = "";
                OnPoll(p);
            }
            catch (TwitchException e) { _pollError = Explain(e, "Опросы"); }
        }
    }

    private void OnPoll(JsonObject p)
    {
        var id = p?.Str("id") ?? "";
        var status = p?.Str("status") ?? "";
        // итог в чат — только если мы видели этот опрос активным (не публикуем старые опросы после перезапуска)
        if (id != "" && id == _lastPollId && _pollStatus == "ACTIVE" && status is "COMPLETED" or "TERMINATED")
            ChatResult(PollResultText(p), "poll");
        _poll = p; _lastPollId = id; _pollStatus = status;
    }

    private void ChatResult(string text, string kind)
    {
        if (!Cfg.Bool("chat_results", true) || string.IsNullOrEmpty(text)) return;
        // о завершении опроса уже пишет уведомление «Опрос» из раздела «События» — не дублируем
        if (kind == "poll" && _hub.S.Bool("events.templates.poll.enabled")) return;
        _hub.Log.Add("system", text);
        _hub.Loop.Start(async () => { try { await Tw.SendChat(text); } catch (Exception e) { _hub.Log.Add("error", "Итог в чат: " + e.Message); } });
    }

    public string PollResultText(JsonObject p)
    {
        var ch = Choices(p);
        var total = ch.Sum(c => c.Votes);
        if (total == 0) return $"📊 Опрос «{p.Str("title")}» завершён — никто не проголосовал";
        var parts = ch.OrderByDescending(c => c.Votes).Select(c => $"{c.Title} — {Pct(c.Votes, total)}%");
        var max = ch.Max(c => c.Votes);
        var winners = ch.Where(c => c.Votes == max).ToList();
        var head = winners.Count > 1 ? "ничья!" : $"победил «{winners[0].Title}»";
        return $"📊 Опрос «{p.Str("title")}» завершён: {head} ({total} {Plural(total, "голос", "голоса", "голосов")}). " + string.Join(" · ", parts);
    }

    // ---------- состояние для панели, док-панели и оверлея ----------
    public object State(bool view = true)
    {
        if (view) _viewedAt = ActionLog.Now;
        var c = Cfg;
        return new
        {
            ready = Tw.Streamer.Ready,
            scopes = new { polls = HasPollScope },
            poll = PollView(_poll),
            poll_error = _pollError,
            templates = new { polls = Tpl(c.Arr("poll_templates"), "choices") },
            overlay = new { hide_sec = c.Int("overlay_hide_sec", 20), show_points = c.Bool("overlay_points", true) },
            now = ActionLog.Now,
        };
    }

    /// <summary>Шаблоны для панели; готовые русские шаблоны при английском языке показываются по-английски.</summary>
    private static JsonArray Tpl(JsonArray src, string optsKey)
    {
        var arr = (JsonArray)(src?.DeepClone() ?? new JsonArray());
        if (!L.En) return arr;
        foreach (var t in arr.OfType<JsonObject>())
        {
            t["title"] = L.TE(t.Str("title"));
            if (t[optsKey] is JsonArray o) t[optsKey] = new JsonArray(o.Select(x => (JsonNode)L.TE(J.AsStr(x))).ToArray());
        }
        return arr;
    }

    private record Choice(string Id, string Title, int Votes, int Points);

    private static List<Choice> Choices(JsonObject p) =>
        (p?["choices"] as JsonArray ?? new JsonArray()).Select(c => new Choice(c.Str("id"), c.Str("title"), c.Int("votes"), c.Int("channel_points_votes"))).ToList();
    private static double Ts(string iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.ToUnixTimeMilliseconds() / 1000.0 : 0;

    private static object PollView(JsonObject p)
    {
        if (p == null || p.Str("status") is "ARCHIVED" or "INVALID" or "MODERATED") return null;
        var ch = Choices(p);
        var total = ch.Sum(c => c.Votes);
        var started = Ts(p.Str("started_at"));
        var ends = started + p.Int("duration");
        var ended = Ts(p.Str("ended_at"));
        return new
        {
            id = p.Str("id"), title = p.Str("title"), status = p.Str("status"),
            active = p.Str("status") == "ACTIVE",
            started, ends, ended = ended > 0 ? ended : (p.Str("status") == "ACTIVE" ? 0 : ends),
            duration = p.Int("duration"), total,
            points = p.Bool("channel_points_voting_enabled"), points_per_vote = p.Int("channel_points_per_vote"),
            choices = ch.Select(c => new { id = c.Id, title = c.Title, votes = c.Votes, points_votes = c.Points, pct = Pct(c.Votes, total) }),
        };
    }

    // ---------- действия ----------
    public async Task<string> StartPoll(JsonNode b)
    {
        NeedScope(PollScope, "опросы");
        var title = (b.Str("title")).Trim();
        if (title == "") throw new UserError("Напишите вопрос опроса");
        if (title.Length > 60) throw new UserError($"Вопрос длиннее 60 символов ({title.Length}) — сократите");
        var choices = Clean(b.StrList("choices"));
        if (choices.Count < 2) throw new UserError("Нужно минимум 2 варианта ответа");
        if (choices.Count > 5) throw new UserError("В опросе Twitch не больше 5 вариантов");
        var longC = choices.FirstOrDefault(c => c.Length > 25);
        if (longC != null) throw new UserError($"Вариант «{longC}» длиннее 25 символов — сократите");
        var dur = Math.Clamp(b.Int("duration", 120), 15, 1800);
        var body = new Dictionary<string, object>
        {
            ["broadcaster_id"] = Tw.BroadcasterId, ["title"] = title,
            ["choices"] = choices.Select(c => new { title = c }).ToArray(), ["duration"] = dur,
        };
        var pts = b.Int("points_per_vote");
        if (b.Bool("points") && pts > 0)
        {
            body["channel_points_voting_enabled"] = true;
            body["channel_points_per_vote"] = Math.Clamp(pts, 1, 1000000);
        }
        var p = await Call(() => Tw.Api(HttpMethod.Post, "/polls", null, body), "Опрос");
        OnPoll(TwitchClient.First(p) as JsonObject);
        _viewedAt = ActionLog.Now;
        _hub.Log.Add("system", $"Запущен опрос «{title}» на {FmtDur(dur)}: {string.Join(" / ", choices)}");
        if (Cfg.Bool("chat_start"))
            _hub.Loop.Start(async () => { try { await Tw.SendChat($"📊 Опрос: {title} — голосуйте! Варианты: {string.Join(" / ", choices)}"); } catch { } });
        return "Опрос запущен";
    }

    public async Task<string> EndPoll(bool archive)
    {
        NeedScope(PollScope, "опросы");
        var id = _poll?.Str("id") ?? "";
        if (id == "") throw new UserError("Нет опроса");
        var status = archive ? "ARCHIVED" : "TERMINATED";
        if (!archive && _poll.Str("status") != "ACTIVE") throw new UserError("Опрос уже завершён");
        var p = await Call(() => Tw.Api(HttpMethod.Patch, "/polls", null,
            new { broadcaster_id = Tw.BroadcasterId, id, status }), "Опрос");
        if (archive) { _poll = null; return "Опрос скрыт"; }
        OnPoll(TwitchClient.First(p) as JsonObject);
        return "Опрос завершён";
    }

    // ---------- шаблоны ----------
    public void SaveTemplates(string kind, JsonNode list)
    {
        if (list is not JsonArray arr) throw new UserError("Неверный список шаблонов");
        var clean = new JsonArray();
        foreach (var t in arr.Take(30))
        {
            var title = t.Str("title").Trim();
            if (title == "") continue;
            var opts = Clean(t.StrList(kind == "poll" ? "choices" : "outcomes"));
            var o = new JsonObject { ["title"] = title };
            if (kind == "poll")
            {
                o["choices"] = new JsonArray(opts.Take(5).Select(x => (JsonNode)x).ToArray());
                o["duration"] = Math.Clamp(t.Int("duration", 120), 15, 1800);
            }
            else
            {
                o["outcomes"] = new JsonArray(opts.Take(10).Select(x => (JsonNode)x).ToArray());
                o["window"] = Math.Clamp(t.Int("window", 120), 30, 1800);
            }
            clean.Add(o);
        }
        _hub.S.Set(kind == "poll" ? "votes.poll_templates" : "votes.pred_templates", clean);
        _hub.Settings.Save();
    }

    // ---------- вспомогательное ----------
    private void NeedScope(string scope, string what)
    {
        if (!Tw.Streamer.Ready) throw new UserError("Сначала войдите в Twitch (раздел «Подключения»)");
        if (!Tw.Streamer.Scopes.Contains(scope))
            throw new UserError($"Нет разрешения на {what}: нажмите «Войти через Twitch» ещё раз и подтвердите новые права");
    }

    private async Task<JsonNode> Call(Func<Task<JsonNode>> f, string what)
    {
        try { return await f(); }
        catch (TwitchException e) { throw new UserError(Explain(e, what)); }
    }

    public static string Explain(TwitchException e, string what)
    {
        var r = (e.Reason ?? "").ToLowerInvariant();
        if (e.Status == 403 || r.Contains("partner") || r.Contains("affiliate"))
            return $"{what}: доступно только компаньонам (affiliate) и партнёрам Twitch";
        if (e.Status == 401) return $"{what}: нет разрешения — войдите в Twitch заново";
        if (r.Contains("already") || r.Contains("active"))
            return $"{what}: на канале уже идёт {(what == "Опрос" || what == "Опросы" ? "опрос" : "прогноз")} — сначала завершите его";
        if (r.Contains("not found")) return $"{what}: не найден на Twitch (возможно, уже завершён)";
        if (e.Status == 400) return $"{what}: Twitch отклонил запрос — {e.Reason}";
        return $"{what}: ошибка Twitch {e.Status} — {e.Reason}";
    }

    private static List<string> Clean(IEnumerable<string> xs) =>
        xs.Select(x => (x ?? "").Trim()).Where(x => x != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    private static int Pct(double part, double total) => total <= 0 ? 0 : (int)Math.Round(part * 100 / total);
    private static string Fmt(double n) => ((long)n).ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));
    private static string FmtDur(int s) => s % 60 == 0 ? $"{s / 60} мин" : s > 60 ? $"{s / 60} мин {s % 60} с" : $"{s} с";
    private static string Plural(int n, string one, string few, string many)
    {
        var a = Math.Abs(n) % 100; var b = a % 10;
        if (a is > 10 and < 20) return many;
        return b == 1 ? one : b is >= 2 and <= 4 ? few : many;
    }
}
