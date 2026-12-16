using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Desktop;
using Beg1nnnerOS.Features;
using Beg1nnnerOS.Twitch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Beg1nnnerOS.Web;

/// <summary>HTTP-сервер: панель, OBS-страницы (/, /alerts, /dock), API и OAuth-callback (порт 4343).</summary>
public sealed partial class WebServer
{
    private readonly Hub _hub;
    private WebApplication _app;
    public Action ShowWindow = () => { };
    public int Port { get; private set; }

    private static readonly (string Sec, string Key)[] Secrets =
        { ("twitch", "client_secret"), ("yandex", "token"), ("donationalerts", "token"),
          ("donationalerts", "client_secret"), ("donationalerts", "refresh_token"),
          ("announce", "tg_token"), ("announce", "dc_webhook") };
    private static readonly string[] Sections =
        { "server", "twitch", "chat", "autopost", "music", "overlay", "alerts", "events", "chat_overlay", "yandex", "donationalerts", "tools", "hotkeys", "ui", "pro", "announce", "votes", "mod", "captions", "wheel" };

    public WebServer(Hub hub) { _hub = hub; }

    // ---------- ответы ----------
    private static IResult Json(object obj, int status = 200) =>
        Results.Text(J.Serialize(obj), "application/json; charset=utf-8", Encoding.UTF8, status);

    private static IResult Ok(object data = null, Dictionary<string, object> extra = null)
    {
        var o = new JsonObject { ["ok"] = true };
        if (data != null) o["data"] = J.From(data);
        if (extra != null) foreach (var kv in extra) o[kv.Key] = J.From(kv.Value);
        return Results.Text(o.ToJsonString(J.Options), "application/json; charset=utf-8", Encoding.UTF8);
    }

    private static IResult Fail(string msg, int status = 400, string field = null) =>
        field == null ? Json(new { ok = false, error = msg }, status) : Json(new { ok = false, error = msg, field }, status);

    // Названия настроек так, как они подписаны в интерфейсе
    private static readonly (string Key, string Label, long Lo, long Hi)[] MusicLimits =
    {
        ("per_user_limit", "Лимит заказов от зрителя", 1, 100),
        ("queue_limit", "Длина очереди", 1, 500),
        ("max_duration_min", "Макс. длительность трека, мин", 1, 180),
        ("skip_votes", "Голосов для !skip", 1, 100),
        ("volume", "Громкость музыки", 0, 100),
        ("min_views", "Мин. просмотров на YouTube", 0, 1_000_000_000),
    };
    private static readonly Dictionary<string, string> RewardNames = new()
    {
        ["order"] = "Заказать музыку", ["priority"] = "Трек вне очереди", ["skip"] = "Пропустить трек",
    };

    private static string Fmt(long n) => n.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));

    /// <summary>Целое число из поля (null, если там не целое число).</summary>
    private static long? WholeNumber(JsonNode n)
    {
        if (n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            var d = J.AsNum(n);
            return d == Math.Floor(d) ? (long)d : null;
        }
        var text = J.AsStr(n).Replace(" ", "").Replace(",", ".");
        return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
               && x == Math.Floor(x) ? (long)x : null;
    }

    private static UserError RangeError(string field, string label, long lo, long hi, JsonNode value)
    {
        var shown = J.AsStr(value) == "" ? "" : $" (сейчас: {J.AsStr(value)})";
        return new UserError($"«{label}»: укажите целое число от {Fmt(lo)} до {Fmt(hi)}{shown}", field);
    }

    private static async Task<JsonNode> Body(HttpContext ctx)
    {
        try
        {
            using var r = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            var text = await r.ReadToEndAsync();
            return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text) ?? new JsonObject();
        }
        catch { return new JsonObject(); }
    }

    /// <summary>Обёртка: тело запроса читается в потоке запроса, логика выполняется в HubLoop.</summary>
    private Delegate H(Func<HttpContext, JsonNode, Task<IResult>> handler) => async (HttpContext ctx) =>
    {
        var body = ctx.Request.Method is "POST" or "PUT" or "PATCH" ? await Body(ctx) : new JsonObject();
        try
        {
            return await _hub.Loop.Call(() => handler(ctx, body));
        }
        catch (UserError e) { return Fail(e.Message, 400, e.Field); }
        catch (Exception e)
        {
            _hub.Log.Error($"API {ctx.Request.Path}: {e.GetType().Name}: {e.Message}");
            return Fail($"Не удалось выполнить действие: {e.Message}. Подробности — в журнале на вкладке «Эфир»", 500);
        }
    };

    private Delegate H(Func<HttpContext, JsonNode, IResult> handler) => H((ctx, b) => Task.FromResult(handler(ctx, b)));

    /// <summary>Явный Delegate, чтобы ASP.NET не выбрал перегрузку RequestDelegate и не потерял IResult.</summary>
    private static Delegate D(Func<HttpContext, Task<IResult>> f) => f;

    private static string Route(HttpContext ctx, string name) => ctx.Request.RouteValues[name]?.ToString() ?? "";

    // ---------- запуск ----------
    public async Task Start()
    {
        var host = _hub.S.Str("server.host", "127.0.0.1");
        Port = _hub.S.Int("server.port", 8080);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = Array.Empty<string>(),
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://{host}:{Port}", $"http://localhost:{Config.CallbackPort}");
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 60L * 1024 * 1024);
        builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 60L * 1024 * 1024);
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Config.WebDir), RequestPath = "/static",
            OnPrepareResponse = c => c.Context.Response.Headers["Cache-Control"] = "no-store",
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Config.MediaDir), RequestPath = "/media",
            ServeUnknownFileTypes = false,
        });
        Map(app);
        _app = app;
        await app.StartAsync();
        await StartRemote();
    }

    public async Task Stop()
    {
        await StopRemote();
        if (_app == null) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await _app.StopAsync(cts.Token);
    }

    private static IResult Page(string name)
    {
        var path = Path.Combine(Config.WebDir, name);
        return Results.File(path, "text/html; charset=utf-8");
    }

    private void Map(WebApplication app)
    {
        app.MapGet("/", (HttpContext c) => IsCallbackPort(c) ? Results.NotFound() : NoStore(c, Page("overlay.html")));
        app.MapGet("/alerts", (HttpContext c) => NoStore(c, Page("alerts.html")));
        app.MapGet("/dock", (HttpContext c) => NoStore(c, Page("dock.html")));
        app.MapGet("/panel", (HttpContext c) => NoStore(c, Page("panel.html")));
        app.MapGet("/chat", (HttpContext c) => NoStore(c, Page("chat.html")));
        app.MapGet("/music-obs", (HttpContext c) => NoStore(c, Page("music-obs.html")));
        app.MapGet("/votes", (HttpContext c) => NoStore(c, Page("votes.html")));
        app.MapGet("/events", (HttpContext c) => NoStore(c, Page("events.html")));
        app.MapGet("/captions", (HttpContext c) => NoStore(c, Page("captions.html")));
        app.MapGet("/wheel", (HttpContext c) => NoStore(c, Page("wheel.html")));
        app.MapGet("/ws/chat", (RequestDelegate)WsChat);
        app.MapGet("/api/chat/overlay", H((c, b) => Ok(_hub.ChatOverlay.Config())));
        app.MapGet("/callback", D(Callback));
        app.MapGet("/da", D(DaCallback));
        app.MapGet("/ws/alerts", (RequestDelegate)WsAlerts);
        MapPro(app);

        // состояние и журнал
        app.MapGet("/api/state", H((c, b) => Ok(StateObj())));
        app.MapGet("/ws/state", (RequestDelegate)WsState);

        // обновления программы (GitHub Releases)
        app.MapPost("/api/update/check", H(async (c, b) =>
        {
            try { await _hub.Updater.Check(); } catch { }
            return Ok(_hub.Updater.State());
        }));
        app.MapPost("/api/update/install", H((c, b) =>
        {
            _hub.Updater.EnsureCanInstall();
            _hub.Loop.Start(_hub.Updater.Install);   // скачивание идёт в фоне, панель показывает прогресс
            return Ok(_hub.Updater.State());
        }));
        app.MapPost("/api/update/skip", H((c, b) =>
        {
            _hub.S.Set("update.skip", b.Str("version"));
            _hub.Settings.Save();
            return Ok(_hub.Updater.State());
        }));
        app.MapPost("/api/update/auto", H((c, b) =>
        {
            _hub.S.Set("update.auto_check", b.Bool("on"));
            _hub.Settings.Save();
            return Ok(_hub.Updater.State());
        }));
        app.MapGet("/api/log", H((c, b) => Ok(_hub.Log.Tail(150, c.Request.Query["kind"].ToString()))));   // «Диагностика» — только по фильтру
        app.MapPost("/api/log/clear", H((c, b) => { _hub.Log.Clear(); return Ok(); }));
        app.MapPost("/api/app/show", H((c, b) => { ShowWindow(); return Ok(); }));

        // настройки
        app.MapGet("/api/settings", H((c, b) => GetSettings()));
        app.MapGet("/api/lang", (HttpContext c) => NoStore(c, Json(new { ok = true, data = new { lang = L.Lang } })));
        app.MapPost("/api/settings", H((c, b) => SaveSettings(b)));

        // Twitch
        app.MapPost("/api/auth/{kind}", H((c, b) =>
        {
            var kind = Route(c, "kind");
            if (kind == "da")
            {
                var daUrl = _hub.Donations.BuildAuthUrl();
                Desktop.Shell.OpenUrl(daUrl);
                return Ok(null, new() { ["url"] = daUrl, ["opened"] = true });
            }
            if (kind != "streamer" && kind != "bot") throw new UserError("Неизвестный вход");
            if (kind == "bot" && _hub.S.Str("twitch.bot_login") == "") throw new UserError("Сначала укажите и сохраните ник аккаунта бота");
            var url = _hub.Twitch.BuildAuthUrl(kind);
            Desktop.Shell.OpenUrl(url);   // вход — в системном браузере, где уже открыт Twitch
            return Ok(null, new() { ["url"] = url, ["opened"] = true });
        }));
        // вход по коду (без своих ключей)
        app.MapPost("/api/twitch/device/{kind}", H(async (c, b) =>
        {
            var kind = Route(c, "kind");
            if (kind != "streamer" && kind != "bot") throw new UserError("Неизвестный вход");
            var d = await _hub.Twitch.StartDevice(kind);
            if (b.Bool("open", true)) Desktop.Shell.OpenUrl(d.Uri);
            return Ok(_hub.Twitch.DeviceState());
        }));
        app.MapGet("/api/twitch/device", H((c, b) => Ok(_hub.Twitch.DeviceState())));
        app.MapPost("/api/twitch/device-cancel", H((c, b) => { _hub.Twitch.CancelDevice(); return Ok(_hub.Twitch.DeviceState()); }));

        app.MapPost("/api/logout/{kind}", H((c, b) =>
        {
            if (Route(c, "kind") == "da") { _hub.Donations.Logout(); return Ok(); }
            (Route(c, "kind") == "streamer" ? _hub.Twitch.Streamer : _hub.Twitch.Bot).Logout();
            _hub.EventSub.Restart();
            return Ok();
        }));
        app.MapPost("/api/chat/send", H(async (c, b) =>
        {
            if (!await _hub.Twitch.SendChat(b.Str("text")))
                throw new UserError(_hub.Twitch.LastSendError != "" ? _hub.Twitch.LastSendError : "Сообщение не отправлено (проверьте отправителя)");
            return Ok();
        }));
        app.MapPost("/api/rewards/sync", H(async (c, b) =>
        {
            await _hub.Rewards.Sync();
            return Ok(null, new() { ["status"] = _hub.Rewards.Status });
        }));

        // команды
        var cmds = _hub.Commands;
        app.MapGet("/api/commands", H((c, b) => Ok(new { custom = cmds.Custom, standard = cmds.Standard })));
        app.MapPost("/api/commands/custom", H((c, b) => Ok(cmds.SaveCustom(b))));
        app.MapDelete("/api/commands/custom/{id}", H((c, b) => { cmds.DeleteCustom(Route(c, "id")); return Ok(); }));
        app.MapPost("/api/commands/standard/{key}", H((c, b) => Ok(cmds.SaveStandard(Route(c, "key"), b))));
        app.MapDelete("/api/commands/standard/{key}", H((c, b) => { cmds.DeleteStandard(Route(c, "key")); return Ok(); }));
        app.MapPost("/api/commands/import/fetch", H(async (c, b) =>
            Ok(b.Str("source") == "text" ? _hub.CommandImport.FromText(b.Str("text")) : await _hub.CommandImport.Fetch(b.Str("source"), b.Str("channel")))));
        app.MapPost("/api/commands/import", H((c, b) => Ok(_hub.CommandImport.Import(b["items"]))));
        app.MapPost("/api/commands/reset", H((c, b) => { cmds.ResetStandard(); return Ok(); }));
        app.MapPost("/api/commands/toggle", H((c, b) => { cmds.SetEnabled(b.Str("kind"), b.Str("id"), b.Bool("enabled")); return Ok(); }));
        app.MapPost("/api/commands/preview", H((c, b) =>
            Ok(cmds.Preview(b.Str("template"), b.Str("user"), b.Str("args"), b.Int("random_max", 100)))));

        // таймеры
        app.MapGet("/api/timers", H((c, b) => Ok(new { repeating = _hub.Timers.Repeating, viewer = _hub.Timers.Viewer, next = _hub.Timers.NextInfo() })));
        app.MapPost("/api/timers", H((c, b) => Ok(_hub.Timers.SaveRepeating(b))));
        app.MapDelete("/api/timers/{id}", H((c, b) => { _hub.Timers.DeleteRepeating(Route(c, "id")); return Ok(); }));
        app.MapDelete("/api/viewer_timers/{id}", H((c, b) => { _hub.Timers.Cancel(Route(c, "id")); return Ok(); }));

        // события
        app.MapGet("/api/events/feed", H((c, b) =>
            Ok(_hub.Events.Feed(long.TryParse(c.Request.Query["after"], out var a) ? a : -1))));
        app.MapPost("/api/events/test", H((c, b) => { _hub.Events.TestScreen(b.Str("type", "follow")); return Ok(); }));
        app.MapPost("/api/events/preview", H((c, b) => Ok(_hub.Events.Preview(b.Str("type"), b.Str("text")))));
        app.MapPost("/api/events/pause", H((c, b) =>
        {
            _hub.Events.SetPaused(!_hub.Events.Paused);
            return Ok(null, new() { ["paused"] = _hub.Events.Paused });
        }));

        // статистика
        app.MapGet("/api/stats", H((c, b) =>
        {
            var period = c.Request.Query["period"].ToString();
            if (period == "") period = "stream";
            return Ok(new { chat = _hub.Stats.ChatSummary(period, _hub.Stream.Key), music = _hub.Stats.MusicSummary(period, _hub.Stream.Key) });
        }));

        // музыка
        // анонсы и итоги стрима в Telegram / Discord
        app.MapPost("/api/announce/test", H(async (c, b) =>
            Ok(new { message = await _hub.Announce.Test(b.Str("target") == "discord" ? "discord" : "telegram") })));
        app.MapGet("/api/stream-summary/{id}", H((c, b) =>
            // thanks — только для панели (блок «Поблагодарить» под итогами); в текст для чата, Telegram и Discord не входит
            Ok(new { text = _hub.Announce.Summary(Route(c, "id")) ?? throw new UserError("По этому стриму нет данных"), thanks = _hub.Stats.Thanks(Route(c, "id")) })));
        app.MapPost("/api/stream-summary/{id}/send", H(async (c, b) =>
            Ok(new { message = await _hub.Announce.SendSummary(Route(c, "id"), b.Str("target") == "discord" ? "discord" : "telegram") })));

        // субтитры речи
        app.MapGet("/api/captions", H((c, b) => Ok(_hub.Captions.State(c.Request.Query["full"] == "1"))));
        app.MapGet("/api/captions/devices", H((c, b) => Ok(new { items = Features.Captions.Devices() })));
        app.MapPost("/api/captions/toggle", H((c, b) => Ok(new { enabled = _hub.Captions.Toggle() })));
        app.MapGet("/api/voice", H((c, b) => Ok(_hub.Voice.State())));
        // колесо фортуны
        app.MapGet("/api/wheel", H((c, b) => Ok(_hub.Wheel.State())));
        app.MapGet("/api/wheel/overlay", H((c, b) => Ok(_hub.Wheel.Overlay())));
        app.MapPost("/api/wheel/spin", H((c, b) =>
        {
            var src = b.Str("source", "panel") is "dock" ? "dock" : "panel";
            var err = _hub.Wheel.Request(src, "", "", "", b.Str("wheel"), b.Bool("test"));
            if (err != "") throw new UserError(err);
            return Ok(_hub.Wheel.State());
        }));
        app.MapPost("/api/wheel/skip", H((c, b) => { _hub.Wheel.SkipCurrent(); return Ok(_hub.Wheel.State()); }));
        app.MapPost("/api/wheel/clear", H((c, b) => { _hub.Wheel.ClearQueue(); return Ok(_hub.Wheel.State()); }));
        app.MapPost("/api/wheel/remove", H((c, b) => { _hub.Wheel.Remove(b.Int("id")); return Ok(_hub.Wheel.State()); }));
        // колесо зрителей
        string Vw(JsonNode b)
        {
            var id = b.Str("wheel");
            if (id != "" && _hub.ViewerWheel.FindCfg(id) != null) return id;
            var act = _hub.S.Str("wheel.active");
            if (_hub.ViewerWheel.FindCfg(act) != null) return act;
            return _hub.ViewerWheel.Wheels.FirstOrDefault()?.Str("id") ?? throw new UserError("Колесо зрителей не создано — добавьте его во вкладке «Колесо»");
        }
        app.MapGet("/api/vwheel", H((c, b) => Ok(_hub.ViewerWheel.State(Vw(new JsonObject { ["wheel"] = c.Request.Query["wheel"].ToString() })))));
        app.MapPost("/api/vwheel/open", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.Open(id); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/close", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.Close(id); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/spin", H((c, b) =>
        {
            var id = Vw(b);
            _hub.ViewerWheel.Spin(id, b.Str("source") == "dock" ? "dock" : "panel");
            return Ok(_hub.ViewerWheel.State(id));
        }));
        app.MapPost("/api/vwheel/reroll", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.Reroll(id); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/clear", H(async (c, b) => { var id = Vw(b); var n = await _hub.ViewerWheel.Clear(id); return Ok(_hub.ViewerWheel.State(id), new() { ["refunded"] = n }); }));
        app.MapPost("/api/vwheel/approve", H(async (c, b) => { var id = Vw(b); await _hub.ViewerWheel.Approve(id, b.Str("id"), b.Bool("ok")); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/rename", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.Rename(id, b.Str("sector"), b.Str("name")); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/points", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.SetPoints(id, b.Str("sector"), (long)b.Num("points")); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/merge", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.Merge(id, b.Str("sector"), b.Str("into")); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/vwheel/delete", H(async (c, b) => { var id = Vw(b); var n = await _hub.ViewerWheel.Delete(id, b.Str("sector"), b.Bool("refund")); return Ok(_hub.ViewerWheel.State(id), new() { ["refunded"] = n }); }));
        app.MapPost("/api/vwheel/add", H((c, b) => { var id = Vw(b); _hub.ViewerWheel.AddManual(id, b.Str("name"), (long)b.Num("points")); return Ok(_hub.ViewerWheel.State(id)); }));
        app.MapPost("/api/voice/test", H((c, b) => {
            if (_hub.Models.ForVoice() == null) { _hub.Models.NeedModel(); throw new UserError("Сначала скачайте модель распознавания"); }
            _hub.Voice.StartTest(); _hub.Captions.Apply();
            _hub.Loop.Start(async () => { await Task.Delay(21000); _hub.Captions.Apply(); });   // по окончании проверки — вернуть как было
            return Ok(_hub.Voice.State());
        }));
        app.MapPost("/api/voice/try", H((c, b) =>
        {
            // проверка распознавания фразы без микрофона и без выполнения команды
            var (wake, cmd) = _hub.Voice.Detect(b.Str("text"));
            return Ok(new { wake, command = cmd?.Key ?? "", title = cmd?.Title ?? "" });
        }));
        // модели распознавания: одни на субтитры и голосовые команды; загрузка — только по кнопке в панели
        app.MapGet("/api/models", H((c, b) => Ok(_hub.Models.State())));
        app.MapPost("/api/models/download", H((c, b) =>
        {
            var ids = (b.Arr("ids") ?? new JsonArray()).Select(x => x?.ToString() ?? "").ToList();
            return Ok(new { message = _hub.Models.Download(ids), state = _hub.Models.State() });
        }));
        app.MapPost("/api/models/cancel", H((c, b) => { _hub.Models.Cancel(); return Ok(_hub.Models.State()); }));
        app.MapPost("/api/models/delete", H((c, b) => Ok(new { message = _hub.Models.Delete(b.Str("id")), state = _hub.Models.State() })));

        // фильтр спама и ссылок
        app.MapGet("/api/mod", H((c, b) => Ok(_hub.Moderation.State())));
        app.MapPost("/api/mod/test", H((c, b) => Ok(_hub.Moderation.Test(b.Str("text")))));
        app.MapPost("/api/mod/unban", H(async (c, b) => Ok(new { message = await _hub.Moderation.Unban(b.Str("user_id")) })));
        // заявки на разбан и подозрительные аккаунты
        app.MapGet("/api/mod/unban-requests", H(async (c, b) => Ok(await _hub.ModExtra.Requests(c.Request.Query["refresh"] == "1"))));
        app.MapPost("/api/mod/unban-requests/resolve", H(async (c, b) =>
            Ok(new { message = await _hub.ModExtra.Resolve(b.Str("id"), b.Bool("approve"), b.Str("text")) })));
        app.MapGet("/api/mod/suspicious", H((c, b) => Ok(new { items = _hub.ModExtra.Suspicious(),
            scope = _hub.Twitch.Streamer.Scopes.Contains(Features.ModerationExtra.ScopeSuspicious) })));
        app.MapPost("/api/mod/suspicious/act", H(async (c, b) => Ok(new { message = await _hub.ModExtra.Act(b.Str("user_id"), b.Str("action")) })));

        // опросы и прогнозы Twitch
        app.MapGet("/api/votes", H((c, b) => Ok(_hub.Votes.State())));
        app.MapPost("/api/votes/refresh", H(async (c, b) => { await _hub.Votes.Refresh(); return Ok(_hub.Votes.State()); }));
        app.MapPost("/api/votes/poll/start", H(async (c, b) => Ok(new { message = await _hub.Votes.StartPoll(b) })));
        app.MapPost("/api/votes/poll/end", H(async (c, b) => Ok(new { message = await _hub.Votes.EndPoll(b.Bool("archive")) })));
        app.MapPost("/api/votes/prediction/start", H(async (c, b) => Ok(new { message = await _hub.Votes.StartPrediction(b) })));
        app.MapPost("/api/votes/prediction/{action}", H(async (c, b) =>
            Ok(new { message = await _hub.Votes.UpdatePrediction(Route(c, "action"), b.Str("outcome_id")) })));
        app.MapPost("/api/votes/templates", H((c, b) => { _hub.Votes.SaveTemplates(b.Str("kind") == "poll" ? "poll" : "prediction", b["list"]); return Ok(); }));

        // история сыгранных треков
        app.MapGet("/api/music/history", H((c, b) =>
        {
            var q = c.Request.Query;
            var scope = (string)q["scope"] ?? "stream";
            if (scope is not ("stream" or "today" or "week" or "all")) scope = "stream";
            int.TryParse(q["offset"], out var offset);
            int.TryParse(q["limit"], out var limit);
            return Ok(_hub.Stats.History(scope, _hub.Stream.Key, (string)q["q"] ?? "", q["fallback"] != "0",
                limit <= 0 ? 50 : limit, offset));
        }));

        // OBS-плеер: страница сообщает позицию/окончание и узнаёт, что играть
        app.MapGet("/api/music/obs", H((c, b) =>
        {
            var q = c.Request.Query;
            int.TryParse(q["gen"], out var gen);
            int.TryParse(q["ended"], out var ended);
            double.TryParse(q["pos"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pos);
            var err = (string)q["err"] ?? "";
            return Ok(_hub.Music.ObsPoll(gen, pos, ended, err.Length > 200 ? err[..200] : err));
        }));
        // файл текущего трека для OBS-плеера (с поддержкой перемотки по Range)
        app.MapGet("/api/music/audio/{name}", async (HttpContext c, string name) =>
        {
            var digits = new string(name.TakeWhile(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var gen)) return Results.NotFound();
            var path = await _hub.Loop.CallSync(() => _hub.Music.ObsFile(gen));
            if (path == null || !File.Exists(path)) return Results.NotFound();
            var mime = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".m4a" or ".mp4" => "audio/mp4",
                ".mp3" => "audio/mpeg",
                ".webm" => "audio/webm",
                ".opus" or ".ogg" => "audio/ogg",
                _ => "application/octet-stream",
            };
            c.Response.Headers["Cache-Control"] = "no-store";
            return Results.File(path, mime, enableRangeProcessing: true);
        });

        app.MapGet("/api/now", H((c, b) =>
        {
            if (c.Request.Query["obs"] == "1") _hub.PlayerOverlaySeen = DateTime.UtcNow;
            var st = J.From(_hub.Music.State()).AsObject();
            st["overlay"] = _hub.S["overlay"].DeepClone();
            st["custom_themes"] = _hub.Pro.ThemesFor("player");
            return Ok(st);
        }));
        app.MapPost("/api/music/add", H(async (c, b) =>
        {
            var (good, text, t) = await _hub.Music.Request(b.Str("query"), "", "", manual: true);
            if (!good) throw new UserError(text);
            _hub.Stats.Music(_hub.Stream.Key, "manual", "ok", "", "Стример", t.Title);
            return Ok(null, new() { ["message"] = text });
        }));
        app.MapPost("/api/music/{action}", H(async (c, b) => await MusicAction(Route(c, "action"), b)));

        // МедиаАлерты
        var alerts = _hub.Alerts;
        app.MapGet("/api/alerts", H((c, b) => Ok(new { items = alerts.Items, pending = alerts.Pending, clients = alerts.Clients.Count })));
        app.MapPost("/api/alerts/upload", D(Upload));
        app.MapPost("/api/alerts", H((c, b) => Ok(alerts.Save(b))));
        app.MapDelete("/api/alerts/{id}", H((c, b) => { alerts.Delete(Route(c, "id")); return Ok(); }));
        app.MapPost("/api/alerts/stop", H(async (c, b) => { await alerts.StopAll(); return Ok(); }));
        app.MapPost("/api/alerts/volume", H((c, b) => { alerts.SetVolume(b.Str("id"), b.Int("volume")); return Ok(); }));
        app.MapGet("/api/changelog", H((c, b) =>
        {
            // «Что нового» в «Настройках → О программе»: разделы «## X.Y.Z» из CHANGELOG.md рядом с программой
            var path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
            var items = new List<object>();
            if (File.Exists(path))
            {
                string ver = null, note = ""; List<string> cur = null;
                foreach (var raw in File.ReadLines(path))
                {
                    var line = raw.Trim();
                    if (line.StartsWith("## "))
                    {
                        if (ver != null) items.Add(new { version = ver, note, items = cur });
                        if (items.Count >= 5) { ver = null; break; }
                        ver = line[3..].Trim(); cur = new List<string>(); note = "";
                    }
                    else if (ver != null && line.StartsWith("> "))
                        note = (note == "" ? "" : note + " ") + L.T(line[2..].Trim());   // слово от автора — показывается целиком
                    else if (ver != null && line.StartsWith("- "))
                    {
                        var t = L.T(line[2..].Trim());
                        var dot = t.IndexOf(". ", StringComparison.Ordinal);
                        if (t.Length > 170 && dot > 40) t = t[..(dot + 1)];
                        cur.Add(t);
                    }
                }
                if (ver != null && items.Count < 5) items.Add(new { version = ver, note, items = cur });
            }
            return Ok(new { items });
        }));
        app.MapPost("/api/alerts/test", H((c, b) => { alerts.Test(b.Str("id")); return Ok(); }));
        app.MapGet("/api/music/fallback/next", H((c, b) => Ok(new { items = _hub.Music.UpcomingFallback(6), status = _hub.Music.FallbackStatus })));
        app.MapPost("/api/alerts/toggle", H((c, b) => { alerts.SetEnabled(b.Str("id"), b.Bool("enabled")); return Ok(); }));

        // инструменты
        app.MapGet("/api/tools", H((c, b) => Ok(new
        {
            shazam = new
            {
                available = true, why = "", state = _hub.Shazam.State, last = _hub.Shazam.LastInfo(), devices = ShazamTool.Devices(),
            },
            translate = new { available = true, why = "", status = _hub.Translator.Status, url = _hub.S.Str("tools.translate.url") },
            yandex = new { available = true, has_token = _hub.Yandex.Token != "", status = _hub.Yandex.Status },
            youtube = new { status = _hub.YtDlp.Status },
            donationalerts = new { status = _hub.Donations.Status, connected = _hub.Donations.Connected },
            hotkeys = _hub.HotkeyStatus(),
            tray = _hub.TrayStatus,
        })));
        app.MapPost("/api/tools/shazam", H(async (c, b) =>
        {
            try { return Ok(await _hub.Shazam.Recognize()); }
            catch (InvalidOperationException e) { throw new UserError(e.Message); }
        }));
        app.MapPost("/api/tools/translate/test", H(async (c, b) =>
        {
            try
            {
                var (text, src) = await _hub.Translator.Translate(b.Str("text"));
                return Ok(new { text, source = src });
            }
            catch (InvalidOperationException e) { throw new UserError(e.Message); }
        }));
        app.MapPost("/api/tools/translate/languages", H(async (c, b) =>
        {
            try { return Ok(await _hub.Translator.Languages()); }
            catch (Exception e) when (e is InvalidOperationException or System.Net.Http.HttpRequestException or TaskCanceledException)
            { throw new UserError($"Сервер перевода недоступен: {e.Message}"); }
        }));
        // мастер первого запуска: отправитель сообщений и отметка «пройден»
        app.MapPost("/api/wizard", H((c, b) =>
        {
            if (b.Str("sender") is "streamer" or "bot") _hub.S.Set("twitch.sender", b.Str("sender"));
            if (b["done"] != null) _hub.S.Set("ui.wizard_done", b.Bool("done"));
            _hub.Settings.Save();
            return Ok();
        }));
        app.MapPost("/api/report", H((c, b) =>
        {
            var path = Report.Create(_hub);
            Desktop.Shell.ShowFile(path);
            return Ok(new { path, name = Path.GetFileName(path) });
        }));
        app.MapPost("/api/tools/youtube-check", H(async (c, b) => Ok(await YouTubeCheck.Run(_hub))));
        // «Проверка перед эфиром»: то, чего нет в общем состоянии (место на диске, звук, источники музыки)
        app.MapGet("/api/precheck", H((c, b) => Ok(Precheck())));
        // обложка трека с того же адреса, что и панель: только превью YouTube и обложки Яндекса (для цвета карточки)
        app.MapGet("/api/cover", (Func<HttpContext, Task<IResult>>)(c => CoverProxy(c)));   // явный тип: иначе это RequestDelegate и ответ (IResult) отбрасывается
        // пульт с телефона
        app.MapGet("/api/remote", H((c, b) => Ok(RemoteInfo())));
        app.MapPost("/api/remote", H(async (c, b) => Ok(await RemoteSet(b.Bool("enabled"), b.Bool("new_key")))));
        app.MapPost("/api/tools/layout", H((c, b) => Ok(Layout.Fix(b.Str("text")) ?? "")));
        app.MapPost("/api/tools/yandex", H(async (c, b) =>
        {
            try { return Ok($"Токен работает: {await _hub.Yandex.Check()}"); }
            catch (Exception e) { throw new UserError($"Яндекс Музыка: {e.Message}"); }
        }));
        app.MapPost("/api/secret/clear", H((c, b) =>
        {
            var name = b.Str("name");
            if (name != "yandex" && name != "donationalerts") throw new UserError("Неизвестный ключ");
            if (name == "donationalerts") { _hub.Donations.Logout(); return Ok(); }
            _hub.S.Set(name + ".token", "");
            _hub.Settings.Save();
            return Ok();
        }));

        // резервные копии
        app.MapGet("/api/backups", H((c, b) => Ok(Backup.List())));
        app.MapPost("/api/backups", H((c, b) => Ok(Backup.Create())));
        // перенос настроек одним файлом (без ключей и входов — их на новом компьютере нужно ввести заново)
        app.MapGet("/api/settings/export", H((c, b) =>
        {
            var name = Backup.Create("export");
            var bytes = File.ReadAllBytes(Path.Combine(Config.BackupDir, name));
            return Results.File(bytes, "application/zip", $"Beg1nnnerOS-settings-{DateTime.Now:yyyy-MM-dd}.zip");
        }));
        app.MapPost("/api/settings/import", D(ImportSettings));
        app.MapPost("/api/backups/restore", H((c, b) =>
        {
            if (_hub.Stream.Live) throw new UserError("Восстановление доступно вне активной трансляции");
            Backup.Restore(b.Str("name"));
            return Ok(null, new() { ["message"] = "Копия восстановлена. Перезапустите приложение." });
        }));
    }

    private static bool IsCallbackPort(HttpContext c) => c.Connection.LocalPort == Config.CallbackPort;

    private static IResult NoStore(HttpContext c, IResult r)
    {
        c.Response.Headers["Cache-Control"] = "no-store";
        return r;
    }

    // ---------- OAuth callback ----------
    private Task<IResult> Callback(HttpContext ctx) =>
        CallbackPage(ctx, q => _hub.Twitch.HandleCallback(q), "Ошибка входа: ");

    private Task<IResult> DaCallback(HttpContext ctx) =>
        CallbackPage(ctx, q => _hub.Donations.HandleCallback(q), "Ошибка входа в DonationAlerts: ");

    private async Task<IResult> CallbackPage(HttpContext ctx, Func<Dictionary<string, string>, Task<(bool, string)>> handler, string errPrefix)
    {
        var q = ctx.Request.Query.ToDictionary(p => p.Key, p => p.Value.ToString());
        bool good;
        string text;
        try
        {
            (good, text) = await _hub.Loop.Call(() => handler(q));
        }
        catch (Exception e)
        {
            good = false;
            text = errPrefix + e.Message;
            _hub.Log.Error(text);
        }
        if (good) ShowWindow();
        var color = good ? "#2ecc71" : "#e74c3c";
        var html = "<!doctype html><meta charset=utf-8><title>Beg1nnnerOS</title>" +
                   "<body style='font-family:system-ui;background:#111;color:#eee;display:grid;place-items:center;height:100vh;margin:0'>" +
                   $"<div style='text-align:center'><h2 style='color:{color}'>{(good ? "Готово" : "Не получилось")}</h2>" +
                   $"<p>{WebUtility.HtmlEncode(text)}</p><p style='opacity:.6'>Это окно можно закрыть и вернуться в Beg1nnnerOS.</p></div>";
        return Results.Content(html, "text/html; charset=utf-8");
    }

    // ---------- настройки ----------
    private IResult GetSettings()
    {
        var s = (JsonObject)_hub.S.DeepClone();
        foreach (var (sec, key) in Secrets)
        {
            var o = s.Obj(sec);
            o["has_" + key] = o.Str(key) != "";
            o[key] = "";
        }
        var tw = s.Obj("twitch");
        tw["has_secret"] = tw.Bool("has_client_secret");
        tw.Remove("has_client_secret");
        var tr = s.Obj("tools.translate");
        tr["has_api_key"] = tr.Str("api_key") != "";
        tr["api_key"] = "";
        var cloud = s.Obj("pro.cloud");
        cloud["has_password"] = cloud.Str("password") != "";
        cloud["password"] = "";
        var events = new JsonObject();
        foreach (var e in Config.EventTypes)
        {
            var vars = new JsonArray();
            foreach (var v in e.Vars) vars.Add(v);
            events[e.Key] = new JsonObject { ["title"] = e.Title, ["vars"] = vars, ["screen_default"] = Config.ScreenByDefault(e.Key) };
        }
        var actions = new JsonObject();
        foreach (var kv in Hotkeys.Actions) actions[kv.Key] = kv.Value.Title;
        return Ok(s, new()
        {
            ["devices"] = Player.Devices(), ["access"] = Commands.Access, ["hotkey_actions"] = actions, ["event_types"] = events,
        });
    }

    private IResult SaveSettings(JsonNode body)
    {
        var data = _hub.S;
        var oldPort = data.Int("server.port");
        var oldDa = _hub.Donations.Token;
        string RewardsSig() => data["music"]["rewards"].ToJsonString() + data.Str("music.rewards_enabled") + data.Str("alerts.enabled")
                               + string.Join(";", _hub.Wheel.RewardsWanted()) + _hub.ViewerWheel.RewardsSig();
        var oldRewards = RewardsSig();
        foreach (var sec in Sections)
        {
            if (body[sec] is not JsonObject incoming) continue;
            var nw = (JsonObject)J.DeepMerge(data[sec], incoming);
            foreach (var (ssec, key) in Secrets)
            {
                if (ssec != sec) continue;
                nw.Remove("has_" + key);
                nw.Remove("has_secret");
                if (incoming.Str(key).Trim() == "") nw[key] = data.Obj(sec).Str(key);   // пустое поле сохраняет прежнее
                nw[key] = nw.Str(key).Trim();
            }
            switch (sec)
            {
                case "twitch":
                    nw["client_id"] = nw.Str("client_id").Trim();
                    TwitchClient.CheckKeys(nw.Str("client_id"), nw.Str("client_secret"));
                    nw["bot_login"] = nw.Str("bot_login").Trim().TrimStart('@').ToLowerInvariant();
                    if (nw.Str("sender") != "streamer" && nw.Str("sender") != "bot") throw new UserError("Неизвестный отправитель");
                    break;
                case "music":
                    ValidateMusic(nw);
                    nw["order_sound_volume"] = Math.Max(0, Math.Min(100, nw.Int("order_sound_volume", 50)));
                    if (nw.Str("output") is not ("app" or "obs")) nw["output"] = "app";
                    nw["normalize_target"] = Math.Max(-24, Math.Min(-8, nw.Num("normalize_target", -14)));
                    if (!Chime.Styles.ContainsKey(nw.Str("order_sound_style"))) nw["order_sound_style"] = "bell";
                    if (nw.Str("search_first") != "youtube" && nw.Str("search_first") != "yandex") throw new UserError("Неизвестный источник поиска");
                    if (nw.Str("play_mode", "auto") is not ("auto" or "manual")) nw["play_mode"] = "auto";
                    nw["donation_music_min"] = Math.Max(0, Math.Min(1_000_000, nw.Int("donation_music_min", 100)));
                    nw["repeat_minutes"] = Math.Max(0, Math.Min(1440, nw.Int("repeat_minutes", 30)));
                    nw["cache_mb"] = Math.Max(0, Math.Min(100_000, nw.Int("cache_mb", 2048)));
                    break;
                case "chat_overlay":
                    nw["font_size"] = Math.Max(10, Math.Min(72, nw.Int("font_size", 20) == 0 ? 20 : nw.Int("font_size", 20)));
                    nw["max_messages"] = Math.Max(1, Math.Min(60, nw.Int("max_messages", 20) == 0 ? 20 : nw.Int("max_messages", 20)));
                    nw["fade_sec"] = Math.Max(0, Math.Min(600, nw.Int("fade_sec", 0)));
                    if (nw["hidden_users"] is JsonValue)
                    {
                        var users = new JsonArray();
                        foreach (var u in nw.Str("hidden_users").Split('\n').Select(x => x.Trim()).Where(x => x != "")) users.Add(u);
                        nw["hidden_users"] = users;
                    }
                    break;
                case "events":
                    nw["interval_sec"] = Math.Max(1, Math.Min(60, nw.Int("interval_sec", 3)));
                    nw["gift_merge_sec"] = Math.Max(0, Math.Min(30, nw.Int("gift_merge_sec", 5)));
                    if (nw.Obj("screen") is JsonObject sc)
                    {
                        sc["duration"] = Math.Max(2, Math.Min(30, sc.Int("duration", 6)));
                        sc["size"] = Math.Max(50, Math.Min(200, sc.Int("size", 100)));
                        if (sc.Str("position") is not ("top" or "center" or "bottom")) sc["position"] = "top";
                        if (!System.Text.RegularExpressions.Regex.IsMatch(sc.Str("accent"), "^#[0-9a-fA-F]{6}$")) sc["accent"] = "#8b5cf6";
                    }
                    break;
                case "server":
                    var port = WholeNumber(nw["port"]);
                    if (port == null || port < 1024 || port > 65535)
                        throw RangeError("server.port", "Порт панели", 1024, 65535, nw["port"]);
                    if (port == Config.CallbackPort)
                        throw new UserError("«Порт панели»: 4343 занят входом в Twitch — выберите другой, например 8080", "server.port");
                    nw["port"] = port.Value;
                    break;
                case "hotkeys":
                    foreach (var k in Hotkeys.Actions.Keys)
                        if (nw.Str(k) != "") nw[k] = Hotkeys.Normalize(nw.Str(k));
                    break;
                case "tools":
                    var tr = nw.Obj("translate");
                    tr.Remove("has_api_key");
                    if (incoming.Str("translate.api_key").Trim() == "") tr["api_key"] = data.Str("tools.translate.api_key");
                    tr["source"] = tr.Str("source", "auto").Trim().ToLowerInvariant() is var src && src != "" ? src : "auto";
                    tr["target"] = tr.Str("target", "ru").Trim().ToLowerInvariant() is var dst && dst != "" ? dst : "ru";
                    nw.Obj("shazam")["interval"] = Math.Max(0, Math.Min(60, nw.Int("shazam.interval", 5)));
                    break;
                case "ui":
                    if (nw.Str("close_action") is not ("ask" or "tray" or "exit")) nw["close_action"] = "ask";
                    if (nw.Str("language") is not ("ru" or "en")) nw["language"] = "ru";
                    break;
                case "pro":
                    ValidatePro(nw, incoming, data.Obj("pro"));
                    break;
                case "wheel":
                    ValidateWheel(nw);
                    break;
            }
            data[sec] = nw;
        }
        if (body["music"] is JsonObject)
        {
            var seen = new Dictionary<string, string>();
            foreach (var kv in data.Obj("music.rewards"))
            {
                var low = kv.Value.Str("title").Trim().ToLowerInvariant();
                if (seen.TryGetValue(low, out var other))
                    throw new UserError($"Награды «{RewardNames[other]}» и «{RewardNames.GetValueOrDefault(kv.Key, kv.Key)}» называются одинаково — " +
                                        "в Twitch у каждой награды должно быть своё название", $"music.rewards.{kv.Key}.title");
                seen[low] = kv.Key;
                var alert = _hub.Alerts.Items.FirstOrDefault(a => a.Str("reward_title").ToLowerInvariant() == low);
                if (alert != null)
                    throw new UserError($"Название «{kv.Value.Str("title")}» уже занято наградой МедиаАлерта «{alert.Str("name")}» — придумайте другое",
                                        $"music.rewards.{kv.Key}.title");
            }
        }
        _hub.Settings.Save();
        _hub.ApplyLanguage();
        _hub.Music.ApplySettings();
        if (body["captions"] != null) _hub.Captions.Apply();
        if (_hub.Donations.Token != oldDa) _hub.Donations.Restart();
        if (body["twitch"] is JsonObject && _hub.Twitch.Streamer.Ready) _hub.EventSub.Restart();
        if (body["hotkeys"] is JsonObject) _hub.ApplyHotkeys();
        if (RewardsSig() != oldRewards) _hub.Rewards.ScheduleSync();
        return Ok(null, new() { ["restart_required"] = data.Int("server.port") != oldPort });
    }

    /// <summary>Настройки колеса зрителей: награды (до трёх), шаблоны, таймер сбора, вращение, защита.</summary>
    private void ValidateViewer(JsonObject wh, string name, HashSet<string> titles)
    {
        if (wh["viewer"] is not JsonObject v) wh["viewer"] = v = new JsonObject();
        var mode = v.Str("mode") == "options" ? "options" : "participants";
        var st = _hub.ViewerWheel.StateOf(wh.Str("id"));
        var old = _hub.ViewerWheel.FindCfg(wh.Str("id"));
        if (old != null && old.Str("viewer.mode", "participants") != mode && (st.Sectors.Count > 0 || st.Pending.Count > 0))
            throw new UserError($"Колесо «{name}»: режим нельзя сменить, пока на колесе есть секторы — сначала очистите его", "wheel.viewer.mode");
        v["mode"] = mode;
        var rewards = v.Arr("rewards") ?? new JsonArray();
        if (rewards.Count > Features.ViewerWheel.MaxRewards) throw new UserError($"Колесо «{name}»: не больше {Features.ViewerWheel.MaxRewards} наград", "wheel.viewer.rewards");
        var clean = new JsonArray();
        foreach (var r in rewards)
        {
            var t = r.Str("title").Trim();
            if (t == "") continue;
            if (t.Length > 45) throw new UserError($"Колесо «{name}»: название награды — до 45 символов", "wheel.viewer.rewards");
            if (!titles.Add(t)) throw new UserError($"Награды называются одинаково («{t}») — в Twitch названия должны отличаться", "wheel.viewer.rewards");
            var cost = r.Int("cost", 500);
            if (cost < 1 || cost > 10_000_000) throw new UserError($"Награда «{t}»: цена — от 1 до 10 000 000 баллов", "wheel.viewer.rewards");
            var color = r.Str("color");
            var prompt = r.Str("prompt").Trim();
            if (prompt.Length > 200) prompt = prompt[..200];
            clean.Add(new JsonObject
            {
                ["title"] = t, ["cost"] = cost, ["prompt"] = prompt,
                ["per_user"] = Math.Clamp(r.Int("per_user", 0), 0, 1000), ["total"] = Math.Clamp(r.Int("total", 0), 0, 100000),
                ["cooldown"] = Math.Clamp(r.Int("cooldown", 0), 0, 604800),
                ["color"] = System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$") ? color : "",
            });
        }
        v["rewards"] = clean;
        foreach (var k in new[] { "add_template", "result_template" })
            if (v.Str(k).Length > 300) throw new UserError("Шаблон сообщения — до 300 символов", "wheel.viewer." + k);
        v["timer_min"] = Math.Clamp(v.Int("timer_min", 0), 0, 240);
        v["extend_sec"] = Math.Clamp(v.Int("extend_sec", 0), 0, 600);
        v["extend_max"] = Math.Clamp(v.Int("extend_max", 120), 0, 3600);
        v["spin_sec"] = Math.Clamp(v.Num("spin_sec", 10), 5, 30);
        v["next_sec"] = Math.Clamp(v.Int("next_sec", 5), 2, 120);
        v["follower_days"] = Math.Clamp(v.Int("follower_days", 0), 0, 3650);
        if (v.Str("show") is not ("collect" or "spin")) v["show"] = "collect";
        if (v.Str("spin_mode") is not ("normal" or "elimination")) v["spin_mode"] = "normal";
        if (v.Str("after_spin") is not ("keep" or "remove")) v["after_spin"] = "keep";
        if (v.Str("after_finish") is not ("hide" or "delete")) v["after_finish"] = "hide";
        if (v["donation"] is not JsonObject d) v["donation"] = d = new JsonObject();
        d["rate"] = Math.Clamp(d.Num("rate", 10), 0.01, 100000);
    }

    private void ValidateWheel(JsonObject w)
    {
        var list = w.Arr("wheels") ?? new JsonArray();
        if (list.Count == 0) throw new UserError("Нужно хотя бы одно колесо");
        var ids = new HashSet<string>();
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in list)
        {
            if (node is not JsonObject wh) throw new UserError("Неверные данные колеса");
            var id = wh.Str("id");
            if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9_-]{1,20}$") || !ids.Add(id)) wh["id"] = id = Guid.NewGuid().ToString("N")[..8];
            var name = wh.Str("name").Trim();
            if (name == "" || name.Length > 40) throw new UserError("Название колеса: от 1 до 40 символов", "wheel.name");
            wh["name"] = name;
            if (Features.ViewerWheel.IsViewer(wh)) { ValidateViewer(wh, name, titles); continue; }
            var sectors = wh.Arr("sectors") ?? new JsonArray();
            var count = sectors.Count(s => s.Str("name").Trim() != "");
            if (count < Features.Wheel.MinSectors || count > Features.Wheel.MaxSectors)
                throw new UserError($"Колесо «{name}»: нужно от {Features.Wheel.MinSectors} до {Features.Wheel.MaxSectors} секторов (сейчас {count})", "wheel.sectors");
            foreach (var s in sectors)
                if (s.Str("name").Trim().Length > Features.Wheel.NameMax)
                    throw new UserError($"Колесо «{name}»: название сектора длиннее {Features.Wheel.NameMax} символов — «{s.Str("name").Trim()}»", "wheel.sectors");
            if (wh.Obj("reward") is JsonObject r && r.Bool("enabled"))
            {
                var t = r.Str("title").Trim();
                if (t == "" || t.Length > 45) throw new UserError($"Колесо «{name}»: название награды — от 1 до 45 символов", "wheel.reward");
                if (!titles.Add(t)) throw new UserError($"Награды колёс называются одинаково («{t}») — в Twitch названия должны отличаться", "wheel.reward");
                r["title"] = t;
                r["cost"] = Math.Max(1, r.Int("cost", 500));
            }
        }
        w["spin_sec"] = Math.Clamp(w.Num("spin_sec", 6), 5, 8);
        w["hold_sec"] = Math.Clamp(w.Int("hold_sec", 5), 2, 20);
        w["volume"] = Math.Clamp(w.Int("volume", 60), 0, 100);
        w["cooldown"] = Math.Clamp(w.Int("cooldown", 10), 0, 3600);
        w["per_user_limit"] = Math.Clamp(w.Int("per_user_limit", 0), 0, 100);
        w["queue_max"] = Math.Clamp(w.Int("queue_max", 20), 1, 100);
        if (w.Str("chat_template").Length > 300) w["chat_template"] = w.Str("chat_template")[..300];
        if (!ids.Contains(w.Str("active"))) w["active"] = list[0].Str("id");
    }

    private static void ValidateMusic(JsonObject m)
    {
        foreach (var kv in m.Obj("rewards"))
        {
            var r = (JsonObject)kv.Value;
            var name = RewardNames.GetValueOrDefault(kv.Key, kv.Key);
            r["title"] = r.Str("title").Trim();
            var title = r.Str("title");
            if (title == "")
                throw new UserError($"Награда «{name}»: введите название, которое увидят зрители", $"music.rewards.{kv.Key}.title");
            if (title.Length > 45)
                throw new UserError($"Награда «{name}»: название длиннее 45 символов (сейчас {title.Length}) — Twitch такое не примет",
                                    $"music.rewards.{kv.Key}.title");
            var cost = WholeNumber(r["cost"]);
            if (cost == null || cost < 1)
                throw new UserError($"Награда «{name}»: цена должна быть не меньше 1 балла", $"music.rewards.{kv.Key}.cost");
            r["cost"] = cost.Value;
        }
        foreach (var (k, label, lo, hi) in MusicLimits)
        {
            var v = WholeNumber(m[k]);
            if (v == null || v < lo || v > hi) throw RangeError($"music.{k}", label, lo, hi, m[k]);
            m[k] = v.Value;
        }
        foreach (var k in new[] { "banned_words", "blocked_users", "blocked_tracks", "blocked_artists", "blocked_channels" })
            if (m[k] is JsonValue)
            {
                var arr = new JsonArray();
                foreach (var line in m.Str(k).Split('\n').Select(x => x.Trim()).Where(x => x != "")) arr.Add(line);
                m[k] = arr;
            }
    }

    // ---------- музыка ----------
    private async Task<IResult> MusicAction(string action, JsonNode b)
    {
        var m = _hub.Music;
        switch (action)
        {
            case "pause":
                return Ok(null, new() { ["paused"] = m.TogglePause() });
            case "play":
                m.StartQueued();
                break;
            case "skip":
                m.Skip("вручную");
                break;
            case "volume":
                m.SetVolume(b.Int("volume"));
                break;
            case "remove":   // баллы за неподтверждённый заказ возвращаются (Music.Remove)
                m.Remove(b.Str("id"));
                break;
            case "move":
                m.Move(b.Str("id"), b.Int("delta"));
                break;
            case "clear":
                return Ok(null, new() { ["refunded"] = m.ClearQueue() });
            case "cache":   // занято / лимит кэша музыки
            {
                var (used, limit) = m.CacheInfo();
                return Ok(new { used, limit });
            }
            case "cache_clear":
                return Ok(new { freed = m.ClearCache() });
            case "bench":   // проверка скорости заказа: набор заказов прежним и новым способом
                m.StartBench(((b["items"] as JsonArray) ?? new JsonArray()).Select(x => J.AsStr(x)).ToList());
                break;
            case "chime":   // проверка звука заказа из настроек (без сохранения)
            {
                var style = b.Str("style") != "" ? b.Str("style") : _hub.S.Str("music.order_sound_style", "bell");
                var vol = b["volume"] != null ? b.Int("volume") : _hub.S.Int("music.order_sound_volume", 50);
                try { m.Chime.Play(style, vol, _hub.S.Str("music.audio_device"), true); }
                catch (Exception e) { throw new UserError("Не удалось воспроизвести звук: " + e.Message); }
                break;
            }
            case "toast":
                m.ShowToast(b.Str("text") != "" ? b.Str("text") : "Тестовое уведомление Beg1nnnerOS");
                break;
            case "block":   // what: track (по умолчанию) | artist | channel
                if (m.Current == null) break;
                return Ok(new { message = m.BlockCurrent(b.Str("what") is "artist" or "channel" ? b.Str("what") : "track") });
            default:
                return Fail("Неизвестное действие", 404);
        }
        return Ok();
    }

    private async Task<IResult> Upload(HttpContext ctx)
    {
        try
        {
            var form = await ctx.Request.ReadFormAsync();
            var file = form.Files.GetFile("file");
            if (file == null) return Fail("Файл не передан");
            if (file.Length > 51L * 1024 * 1024) return Fail("Файл слишком большой");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            var bytes = ms.ToArray();
            var name = string.IsNullOrEmpty(file.FileName) ? "file" : file.FileName;
            var result = await _hub.Loop.CallSync(() => _hub.Alerts.SaveUpload(name, bytes));
            return Ok(result);
        }
        catch (UserError e) { return Fail(e.Message); }
        catch (Exception e) { return Fail($"Не удалось загрузить файл: {e.Message}", 500); }
    }

    private readonly Dictionary<string, (byte[] Data, string Type)> _covers = new();
    private readonly Queue<string> _coverOrder = new();

    private async Task<IResult> CoverProxy(HttpContext c)
    {
        var u = c.Request.Query["u"].ToString();
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !(uri.Host == "i.ytimg.com" || uri.Host.EndsWith(".yandex.net") || uri.Host == "avatars.yandex.net"))
            return Results.BadRequest();
        (byte[] Data, string Type) hit;
        lock (_covers) _covers.TryGetValue(u, out hit);
        if (hit.Data == null)
        {
            try
            {
                using var resp = await _hub.Http.GetAsync(uri, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, c.RequestAborted);
                if (!resp.IsSuccessStatusCode) return Results.NotFound();
                var type = resp.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
                if (!type.StartsWith("image/")) return Results.NotFound();
                if ((resp.Content.Headers.ContentLength ?? 0) > 2_000_000) return Results.NotFound();
                var data = await resp.Content.ReadAsByteArrayAsync(c.RequestAborted);
                if (data.Length > 2_000_000) return Results.NotFound();
                hit = (data, type);
                lock (_covers)
                {
                    if (!_covers.ContainsKey(u)) { _covers[u] = hit; _coverOrder.Enqueue(u); }
                    while (_coverOrder.Count > 60) _covers.Remove(_coverOrder.Dequeue());
                }
            }
            catch { return Results.NotFound(); }
        }
        c.Response.Headers["Cache-Control"] = "private, max-age=86400";
        return Results.Bytes(hit.Data, hit.Type);
    }

    private object Precheck()
    {
        double freeGb = -1;
        try { freeGb = Math.Round(new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Config.Profile) ?? "C:\\").AvailableFreeSpace / 1073741824.0, 1); } catch { }
        var dev = _hub.S.Str("music.audio_device");
        var devFound = true;
        if (dev != "")
        {
            try { devFound = J.From(Player.Devices()).AsArray().Any(d => d.Str("id") == dev); } catch { }
        }
        var src = _hub.S.Obj("music.sources") ?? new JsonObject();
        return new
        {
            disk_free_gb = freeGb,
            audio = new { custom = dev != "", found = devFound, output = _hub.S.Str("music.output", "app") },
            yandex = new { enabled = src.Bool("yandex"), token = _hub.S.Str("yandex.token") != "" },
            timers_on = _hub.Timers.Repeating.OfType<JsonObject>().Count(t => t.Bool("enabled", true)),
            mod_on = _hub.S.Bool("mod.enabled"),
            alerts_on = _hub.S.Bool("alerts.enabled", true),
            captions_on = _hub.S.Bool("captions.enabled"),
            music_points = _hub.S.Bool("music.rewards_enabled", true),
        };
    }

    private object StateObj() => new
    {
        version = Config.Version, ready = _hub.Readiness(), music = _hub.Music.State(),
        next_timer = _hub.Timers.NextInfo(), paused_events = _hub.Events.Paused, stream_safe = _hub.S.Bool("ui.stream_safe"), voice = _hub.Voice.Last(), models = _hub.Models.Brief(), support_url = Config.SupportUrl,
        alerts = new { pending = _hub.Alerts.Pending.Count, current = _hub.Alerts.Current, volume = _hub.S.Int("alerts.volume", 80) },
        port = Port, ui_theme = _hub.S.Str("ui.theme", "studio"),
        update = _hub.Updater.State(),
    };

    /// <summary>
    /// Мгновенные обновления панели и док-панели: состояние отправляется сразу, как только что-то изменилось
    /// (проверка каждые 250 мс), вместо опроса /api/state раз в полторы секунды.
    /// </summary>
    private async Task WsState(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 400;
            return;
        }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var ct = ctx.RequestAborted;
        var reader = Task.Run(async () =>
        {
            var buf = new byte[256];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                }
            }
            catch { }
        });
        var last = "";
        try
        {
            while (ws.State == WebSocketState.Open && !reader.IsCompleted && !ct.IsCancellationRequested)
            {
                var json = await _hub.Loop.CallSync(() => new JsonObject { ["ok"] = true, ["data"] = J.From(StateObj()) }.ToJsonString(J.Options));
                if (json != last)
                {
                    last = json;
                    await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, ct);
                }
                await Task.Delay(250, ct);
            }
        }
        catch { }
    }

    private async Task<IResult> ImportSettings(HttpContext ctx)
    {
        try
        {
            var form = await ctx.Request.ReadFormAsync();
            var file = form.Files.GetFile("file");
            if (file == null) return Fail("Файл не передан");
            if (file.Length > 200L * 1024 * 1024) return Fail("Файл слишком большой");
            var name = $"backup-{DateTime.Now:yyyyMMdd-HHmmss}-import.zip";
            var path = Path.Combine(Config.BackupDir, name);
            await using (var fs = File.Create(path)) await file.CopyToAsync(fs);
            try
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                if (zip.GetEntry("settings.json") == null) throw new InvalidDataException();
            }
            catch
            {
                File.Delete(path);
                return Fail("Это не файл настроек Beg1nnnerOS — выберите файл, сохранённый кнопкой «Экспорт»");
            }
            await _hub.Loop.CallSync(() =>
            {
                if (_hub.Stream.Live) throw new UserError("Перенос настроек доступен вне активной трансляции");
                Backup.Restore(name);
                return true;
            });
            _ = Task.Delay(800).ContinueWith(_ => _hub.RestartApp());
            return Ok(null, new() { ["message"] = "Настройки перенесены. Программа перезапускается…" });
        }
        catch (UserError e) { return Fail(e.Message); }
        catch (Exception e) { return Fail($"Не удалось перенести настройки: {e.Message}", 500); }
    }

    // ---------- чат в OBS ----------
    private async Task WsChat(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 400;
            return;
        }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var client = new AlertClient(ws) { Obs = ctx.Request.Query["obs"] == "1" };
        // история и подписка — в одном шаге цикла, чтобы не потерять сообщение между ними
        var history = await _hub.Loop.CallSync(() =>
        {
            _hub.ChatOverlay.Clients.Add(client);
            return _hub.ChatOverlay.HistoryJson();
        });
        await client.Send(history);
        var buf = new byte[1024];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ctx.RequestAborted);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch { }
        finally
        {
            await _hub.Loop.CallSync(() => _hub.ChatOverlay.Clients.Remove(client));
        }
    }

    // ---------- источник /alerts ----------
    private async Task WsAlerts(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 400;
            return;
        }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var client = new AlertClient(ws) { Obs = ctx.Request.Query["obs"] == "1" };
        await _hub.Loop.CallSync(() =>
        {
            _hub.Alerts.Clients.Add(client);
            _hub.Log.Add("alert", "Источник /alerts подключён");
            return true;
        });
        await client.Send(J.Serialize(new { type = "hello", master = _hub.S.Int("alerts.volume", 80) }));
        var buf = new byte[1024];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ctx.RequestAborted);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch { }
        finally
        {
            await _hub.Loop.CallSync(() => _hub.Alerts.Clients.Remove(client));
        }
    }
}
