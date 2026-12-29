using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Beg1nnnerOS.Features;
using Beg1nnnerOS.Pro;
using Beg1nnnerOS.Twitch;

namespace Beg1nnnerOS.Core;

/// <summary>Центральный объект: связывает модули и запускает фоновые задачи в HubLoop.</summary>
public sealed class Hub
{
    public readonly double Started = ActionLog.Now;
    public readonly CreatorSupport Support;
    public readonly Telemetry Analytics;
    public readonly RuntimeHealth Health;
    public readonly HubLoop Loop = new();
    public readonly HttpClient Http;
    public readonly JsonStore Settings;
    public readonly JsonStore State;
    public readonly ActionLog Log;
    public readonly Stats Stats;
    public readonly TwitchClient Twitch;
    public readonly StreamState Stream;
    public readonly Commands Commands;
    public readonly Timers Timers;
    public readonly Events Events;
    public readonly Music Music;
    public readonly Alerts Alerts;
    public readonly Rewards Rewards;
    public readonly EventSub EventSub;
    public readonly YandexMusic Yandex;
    public readonly ShazamTool Shazam;
    public readonly Translator Translator;
    public readonly DonationAlerts Donations;
    public readonly YtDlp YtDlp;
    internal readonly DoctorLog Doctor = new();
    internal readonly SourceCounters SourceStats = new();
    public readonly ChatOverlay ChatOverlay;
    public readonly ProHub Pro;
    public readonly Updater Updater;
    public readonly Features.Announce Announce;
    public readonly Features.Votes Votes;
    public readonly Features.Moderation Moderation;
    public readonly Features.ModerationExtra ModExtra;
    public readonly Features.CommandImport CommandImport;
    public readonly Features.SpeechModels Models;
    public readonly Features.Captions Captions;
    public readonly Features.VoiceCommands Voice;
    public readonly Features.Wheel Wheel;
    public readonly Features.ViewerWheel ViewerWheel;

    /// <summary>Перезапуск программы (смена профиля, восстановление копии) — задаётся окном.</summary>
    public Action RestartApp = () => { };

    /// <summary>Закрытие программы (например, перед установкой обновления) — задаётся окном.</summary>
    public Action ExitApp = () => { };

    /// <summary>Найдена новая версия (номер) — окно показывает уведомление Windows и пункт в меню трея.</summary>
    public Action<string> UpdateFound = _ => { };

    /// <summary>Когда оверлей плеера в OBS последний раз запрашивал данные.</summary>
    public DateTime PlayerOverlaySeen = DateTime.MinValue;

    /// <summary>Действия рабочего стола (горячие клавиши/трей) — задаются окном.</summary>
    public Func<Dictionary<string, string>> HotkeyStatus = () => new Dictionary<string, string>();
    public string TrayStatus = "выключен";
    public Action ApplyHotkeys = () => { };

    public JsonObject S => Settings.Data;

    public Hub()
    {
        Support = new CreatorSupport(this);
        Analytics = new Telemetry(this);
        Health = new RuntimeHealth(this);
        Http = new HttpClient(new HttpClientHandler { MaxConnectionsPerServer = 8 }) { Timeout = TimeSpan.FromSeconds(30) };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Beg1nnnerOS/{Config.Version}");
        Settings = new JsonStore(Path.Combine(Config.Profile, "settings.json"), Config.DefaultSettings());
        ApplyLanguage();
        // озвучка удалена в 2.5.0 — убираем её старые настройки (и ключ Yandex) из профиля
        if (S.Obj("pro") is JsonObject pro && (pro.Remove("tts") | pro.Remove("games"))) Settings.Save();
        // 2.7: новое оформление «Студия» становится основным; прежняя тема по умолчанию «twitch» остаётся в списке тем
        if (S.Obj("ui") is JsonObject ui && !ui.Bool("studio_migrated"))
        {
            if (ui.Str("theme", "twitch") == "twitch") ui["theme"] = "studio";
            ui["studio_migrated"] = true;
            Settings.Save();
        }
        // Старые параметры денежных механик не используются и не показываются в настройках.
        var changed = false;
        if (S.Obj("pro")?.Obj("giveaway") is JsonObject gv)
        {
            foreach (var key in new[] { "sub_luck", "subs_only", "reward_title", "luck_migrated" })
                changed |= gv.Remove(key);
            if (string.IsNullOrWhiteSpace(gv.Str("keyword")))
            {
                gv["keyword"] = "!участвую";
                changed = true;
            }
        }
        if (S.Obj("wheel") is JsonObject wheel)
        {
            changed |= wheel.Remove("donation");
            foreach (var item in wheel.Arr("wheels") ?? new JsonArray())
                if (item?.Obj("viewer") is JsonObject viewer)
                {
                    changed |= viewer.Remove("donation");
                    changed |= viewer.Remove("giveaway");
                }
        }
        if (changed) Settings.Save();
        State = new JsonStore(Path.Combine(Config.Profile, "state.json"),
            new JsonObject { ["announced_stream"] = "", ["autopost_stream"] = "", ["reward_ids"] = new JsonObject() });
        Log = new ActionLog(Config.Profile);
        Loop.OnError = e => Log.Error($"Фоновая задача: {e.GetType().Name}: {e.Message}");
        Stats = new Stats(Path.Combine(Config.Profile, "stats.sqlite"));
        Twitch = new TwitchClient(this);
        Stream = new StreamState(this);
        Commands = new Commands(this);
        Timers = new Timers(this);
        Events = new Events(this);
        Music = new Music(this);
        Alerts = new Alerts(this);
        Rewards = new Rewards(this);
        EventSub = new EventSub(this);
        Yandex = new YandexMusic(this);
        Shazam = new ShazamTool(this);
        Translator = new Translator(this);
        Donations = new DonationAlerts(this);
        YtDlp = new YtDlp(this);
        ChatOverlay = new ChatOverlay(this);
        Pro = new ProHub(this);
        Updater = new Updater(this);
        Announce = new Features.Announce(this);
        Votes = new Features.Votes(this);
        Moderation = new Features.Moderation(this);
        ModExtra = new Features.ModerationExtra(this);
        CommandImport = new Features.CommandImport(this);
        Voice = new Features.VoiceCommands(this);
        Wheel = new Features.Wheel(this);
        ViewerWheel = new Features.ViewerWheel(this);
        Models = new Features.SpeechModels(this);
        Captions = new Features.Captions(this);
    }

    /// <summary>Язык программы из настроек («ui.language»: ru / en).</summary>
    public void ApplyLanguage() => L.SetLanguage(S.Str("ui.language", "ru"), Path.Combine(Config.WebDir, "i18n", "en.json"));

    private object _card;
    private string _avatar="";
    private sealed record ViewerProfile(string Avatar, long? Created, long? Followed, double Expires);
    private readonly Dictionary<string,ViewerProfile> _profiles=new();
    internal static string AvatarUrl(JsonNode user,string login)
    {
        if(user==null || !string.Equals(user.Str("login"),login,StringComparison.OrdinalIgnoreCase)) return "";
        if(!Uri.TryCreate(user.Str("profile_image_url"),UriKind.Absolute,out var url) ||
           url.Scheme!="https" || !url.IsDefaultPort || url.UserInfo!="" ||
           !url.Host.EndsWith(".jtvnw.net",StringComparison.OrdinalIgnoreCase)) return "";
        return url.AbsoluteUri;
    }

    private static long? TwitchTimestamp(string raw) =>
        DateTimeOffset.TryParse(raw,out var date) ? date.ToUnixTimeSeconds() : null;

    private async Task<ViewerProfile> GetViewerProfile(string login)
    {
        if (SafeMode || !Twitch.Streamer.Ready) return null;
        var channel=Twitch.BroadcasterId;
        var cacheKey=channel+":"+login;
        if (_profiles.TryGetValue(cacheKey,out var cached) && cached.Expires>ActionLog.Now)
            return cached;
        try
        {
            var result=await Twitch.Api(HttpMethod.Get,"/users",new(){["login"]=login});
            if (result?["data"] is not JsonArray users || users.Count==0) return null;
            var user=users[0];
            if (!string.Equals(user.Str("login"),login,StringComparison.OrdinalIgnoreCase) ||
                Twitch.BroadcasterId!=channel) return null;
            long? followed=null;
            var userId=user.Str("id");
            if (userId!="" && userId!=channel && Twitch.Streamer.Scopes.Contains("moderator:read:followers"))
            {
                try { followed=TwitchTimestamp(await Twitch.GetFollowedAt(userId)); }
                catch (Exception e) { Log.Add("skip","Дата фоллоу недоступна · "+e.GetType().Name); }
            }
            if (channel!=Twitch.BroadcasterId) return null;
            var profile=new ViewerProfile(AvatarUrl(user,login),TwitchTimestamp(user.Str("created_at")),
                followed,ActionLog.Now+120);
            if (_profiles.Count>=256) _profiles.Remove(_profiles.MinBy(x=>x.Value.Expires).Key);
            _profiles[cacheKey]=profile;
            return profile;
        }
        catch(Exception e)
        {
            Log.Add("skip","Профиль Twitch недоступен · "+e.GetType().Name);
            return null;
        }
    }

    public async Task<Stats.ViewerCard> ViewerPassport(string login)
    {
        var card=Stats.Passport(login);
        if (card==null) return null;
        var profile=await GetViewerProfile(card.login);
        return card with {created=profile?.Created,followed=profile?.Followed};
    }

    private double _cardUntil;
    public void ShowCard(Stats.ViewerCard p)
    {
        Analytics.Count(Metric.Passport);
        _card=new {p.login,p.messages,p.streams,p.orders,p.points,p.badges,p.artist,p.first,p.tier,p.rarity};
        _cardUntil=ActionLog.Now+12;
        _avatar="";
        _displayProfile=null;
        var owner=_card;
        Loop.Start(async ()=>{
            var profile=await GetViewerProfile(p.login);
            if (ReferenceEquals(_card,owner) && CardActive) {
                _avatar=profile?.Avatar??"";
                _displayProfile=profile;
            }
        });
    }
    private ViewerProfile _displayProfile;
    public void HideCard() => _card=null;
    public bool CardActive => _card!=null && ActionLog.Now<_cardUntil;
    public object CardState() => new {card=CardActive?_card:null,avatar=CardActive?_avatar:"",accountCreated=CardActive?_displayProfile?.Created:null,followed=CardActive?_displayProfile?.Followed:null,until=_cardUntil,
        remaining=Math.Max(0,_cardUntil-ActionLog.Now)};

    public void FinishStream(string id)
    {
        HideCard();
        Stats.StreamEnded(id);
        if (!S.Bool("ui.recap_auto",true)) return;
        Loop.Start(async () => {
            try {
                var summary=Stats.SummaryData(id);
                if(summary==null) return;
                await Task.Run(()=>Recap.Save(summary));
                Log.Add("system","Stream Recap сохранён в папке recaps профиля");
            } catch(Exception e) { Log.Error("Stream Recap: "+e.Message); }
        });
    }

    public bool SafeMode;
    public void Start()
    {
        Log.Add("system", $"Beg1nnnerOS {Config.Version} запущен. Профиль: {(Config.ProfileName == "" ? Profiles.MainTitle : Config.ProfileName)} ({Config.Profile})");
        Health.Start();
        if (SafeMode) { Log.Add("system","Безопасный запуск. Автозапуск сервисов отключён до перезапуска."); return; }
        Loop.Start(Analytics.Run);
        Health.Supervise("Twitch",EventSub.Run);
        Health.Supervise("Stream",Stream.Run);
        Health.Supervise("Timers",Timers.Run);
        Health.Supervise("Events",Events.Run);
        Loop.Start(Music.Run);
        Health.Supervise("Alerts",Alerts.Run);
        Loop.Start(Votes.Run);
        Loop.Start(Wheel.Run);
        Loop.Start(ViewerWheel.Run);
        Loop.Post(() => Captions.Apply());
        Models.CheckOnStartup();   // только проверка скачанных моделей; загрузка — исключительно по кнопке
        Health.Supervise("Donations",Donations.Run);
        Loop.Start(YtDlp.UpdateIfNeeded);
        Health.Supervise("Updater",Updater.Run);
        Pro.Start();
        Loop.Start(async () =>
        {
            if (!Twitch.Streamer.Ready) return;
            await ChatOverlay.LoadBadges();
            await Rewards.Sync();
        });
    }

    public void Stop()
    {
        // открытый сбор колеса зрителей: награды на паузу, чтобы на канале не осталось активных наград без обработки
        try { if (!SafeMode) Loop.Run(ViewerWheel.PauseOnExit).Wait(5000); } catch { }
        try
        {
            var exit = Loop.Run(async () => {
                Health.Cancel();
                EventSub.Restart();
                Donations.Restart();
                Http.CancelPendingRequests();
                Stats.Flush();
                if (!SafeMode) Music.SaveQueue(true);
                Captions.Stop();
                Music.Player.Stop();
                if (!SafeMode) await Pro.Cloud.SaveOnExit();
            });
            if (exit.Wait(8000)) Health.Completed();
        }
        catch (Exception ex) { Log.Error(ex.Message); }
        Log.Finish();
    }

    public void OnAccountChanged(string kind)
    {
        if (kind != "streamer") return;
        EventSub.Restart();
        Stream.Checked = false;
        Loop.Start(() => Stream.Refresh(true));
        Rewards.ScheduleSync();
        Loop.Start(ChatOverlay.LoadBadges);
    }

    // ---------- события EventSub ----------
    public async Task OnEventSub(string stype, JsonNode ev)
    {
        if (stype == "channel.chat.message") await OnChat(ev);
        else if (stype is "channel.chat.message_delete" or "channel.chat.clear_user_messages" or "channel.chat.clear")
            await ChatOverlay.Handle(stype, ev);
        else if (stype.StartsWith("stream.") || stype == "channel.update") await Stream.Handle(stype, ev);
        else if (stype == "channel.channel_points_custom_reward_redemption.add") await Rewards.OnRedemption(ev);
        else if (stype.StartsWith("channel.suspicious_user.") || stype.StartsWith("channel.unban_request.")) ModExtra.OnEvent(stype, ev);
        else await Events.Handle(stype, ev);
    }

    public async Task OnChat(JsonNode ev)
    {
        var mid = ev.Str("message_id");
        var uid = ev.Str("chatter_user_id");
        // В OBS показываем все сообщения чата, включая ответы программы (их можно скрыть в настройках)
        var own = Twitch.SentIds.Contains(mid) || (S.Str("twitch.sender") == "bot" && Twitch.Bot.Ready && uid == Twitch.Bot.UserId);
        // Фильтр спама: удалённое сообщение не попадает ни в OBS, ни в команды
        Features.Moderation.Verdict verdict = null;
        if (!own && uid != Twitch.Streamer.UserId)
        {
            var bset = new HashSet<string>((ev["badges"] as JsonArray ?? new JsonArray()).Select(b => b.Str("set_id")));
            try { verdict = Moderation.Check(ev, uid, ev.Str("chatter_user_login"), ev.Str("chatter_user_name"), ev.Str("message.text"), bset); }
            catch (Exception e) { Log.Add("error", "Фильтр спама: " + e.Message); }
            if (verdict != null)
            {
                var v = verdict;
                Loop.Start(() => Moderation.Apply(v));
                if (v.Hides) return;
            }
        }
        ChatOverlay.OnMessage(ev, own);
        if (!own && uid != Twitch.Streamer.UserId) ModExtra.OnChat(uid, ev.Str("chatter_user_login"), ev.Str("chatter_user_name"), ev.Str("message.text"));
        // Ответы приложения не запускают команды повторно; в режиме бота его сообщения игнорируются
        if (Twitch.SentIds.Contains(mid)) return;
        if (S.Str("twitch.sender") == "bot" && Twitch.Bot.Ready && uid == Twitch.Bot.UserId) return;
        var text = ev.Str("message.text");
        var reply = ev["reply"] as JsonObject;
        if (reply != null)
        {
            // Ответ в Twitch начинается с «@ник » — убираем, чтобы команда в ответе работала
            var prefix = "@" + reply.Str("parent_user_login");
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) text = text[prefix.Length..].TrimStart();
        }
        var badges = new HashSet<string>((ev["badges"] as JsonArray ?? new JsonArray()).Select(b => b.Str("set_id")));
        var msg = new ChatMsg
        {
            UserId = uid, Login = ev.Str("chatter_user_login"), Name = ev.Str("chatter_user_name"), Text = text,
            MessageId = mid, Badges = badges, ReplyBody = reply.Str("parent_message_body"), ReplyUser = reply.Str("parent_user_name"),
        };
        Analytics.Count(Metric.Message);
        Stats.Chat(msg.Login, msg.Name, Stream.Key, msg.Text);
        ViewerWheel.Seen(msg.Login);   // «был в чате N минут назад» для победителя колеса зрителей
        Timers.OnChatMessage();
        if (await Moderation.OnCommand(msg)) return;   // !разрешить ник
        if (await Support.Handle(ev,msg.Text)) return;
        if (await Pro.OnChat(msg)) return;   // розыгрыш
        if (msg.Text.StartsWith("!"))
        {
            await Commands.Handle(msg);
            return;
        }
        await ChatTools(msg);
    }

    /// <summary>Автоисправление раскладки и автоперевод обычных сообщений.</summary>
    public async Task ChatTools(ChatMsg msg)
    {
        if (S.Bool("tools.layout.enabled"))
        {
            var fixedText = Layout.Fix(msg.Text);
            if (fixedText != null)
            {
                Log.Add("command", $"Раскладка: {msg.Login}: {msg.Text} → {fixedText}");
                await Twitch.SendChat($"{msg.Name}: {fixedText}");
                return;
            }
        }
        if (Translator.WantsAuto(msg.Text))
        {
            try
            {
                var (outText, src) = await Translator.Translate(msg.Text);
                if (outText.Trim() != "" && !string.Equals(outText.Trim(), msg.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                    await Twitch.SendChat($"{msg.Name} [{src}]: {outText}");
            }
            catch (Exception e) { Log.Add("skip", $"Автоперевод: {e.Message}"); }
        }
    }

    // ---------- сводка для «Эфира» ----------
    public object Readiness()
    {
        var tw = Twitch;
        var sender = tw.Sender;
        return new
        {
            keys = Twitch.OwnKeys || Twitch.QuickLoginAvailable || Twitch.Streamer.IsPublic,
            quick_login = Twitch.QuickLoginAvailable,
            streamer = new
            {
                ok = tw.Streamer.Ready, login = tw.Streamer.Login, problem = tw.Streamer.Problem,
                missing_scopes = tw.Streamer.Ready ? tw.Streamer.MissingScopes() : new List<string>(),
            },
            bot = new { ok = tw.Bot.Ready, login = tw.Bot.Login },
            sender = new
            {
                mode = S.Str("twitch.sender"), ok = tw.SenderReady(), login = sender.Login,
                error = tw.LastSendError, allow = S.Bool("twitch.allow_send"),
            },
            eventsub = new { ok = EventSub.Connected, failed = EventSub.Failed },
            alerts_source = Alerts.Clients.Count,
            obs = new
            {
                player = (DateTime.UtcNow - PlayerOverlaySeen).TotalSeconds < 6,
                chat = ChatOverlay.Clients.Count(c => c.Obs),
                alerts = Alerts.Clients.Count(c => c.Obs),
                music = Music.ObsConnected,
            },
            wizard_done = S.Bool("ui.wizard_done"),
            donationalerts = new { ok = Donations.Connected, status = Donations.Status, configured = Donations.Token != "" },
            rewards = Rewards.Status,
            stream = new { live = Stream.Live, title = Stream.Title, category = Stream.Category, uptime = Stream.UptimeText() },
        };
    }
}
