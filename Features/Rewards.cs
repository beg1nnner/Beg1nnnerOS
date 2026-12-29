using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Twitch;

namespace Beg1nnnerOS.Features;

/// <summary>Синхронизация управляемых наград Twitch и обработка выкупов (музыка и МедиаАлерты).</summary>
public sealed class Rewards
{
    private const string MusicPrompt = "Ссылка YouTube / Яндекс / Spotify или «исполнитель — название»";
    private readonly Hub _hub;
    public string Status = "не синхронизировано";
    /// <summary>Twitch ответил 403 на список наград: у канала нет баллов (нужен статус компаньона или партнёра).</summary>
    public bool NoPoints;
    private bool _running, _pending;

    public Rewards(Hub hub) { _hub = hub; }

    private JsonObject Ids
    {
        get
        {
            if (_hub.State.Data["reward_ids"] is not JsonObject o)
            {
                o = new JsonObject();
                _hub.State.Data["reward_ids"] = o;
            }
            return o;
        }
    }

    /// <summary>
    /// Награды, созданные другим ключом приложения Twitch (например, раньше вход был со своими ключами, а теперь — по коду,
    /// или наоборот). Twitch не даёт их менять и возвращать за них баллы, но выкупы программа видит и выполняет.
    /// </summary>
    private HashSet<string> Foreign
    {
        get => new((_hub.State.Data["reward_foreign"] as JsonArray ?? new JsonArray()).Select(x => J.AsStr(x)));
        set => _hub.State.Data["reward_foreign"] = new JsonArray(value.Select(x => (JsonNode)x).ToArray());
    }
    public bool IsForeign(string rewardId) => Foreign.Contains(rewardId);
    public int ForeignCount => Foreign.Count;

    public string KeyFor(string rewardId) =>
        Ids.FirstOrDefault(p => J.AsStr(p.Value) == rewardId).Key;

    /// <summary>Идентификатор награды Twitch по ключу программы («vwheel:main:0» и т. п.); пусто — награды нет.</summary>
    public string IdFor(string key) => Ids.Str(key);

    /// <summary>Награда, которую должна держать на канале программа. Enabled/Paused/Cooldown/Color — для колеса зрителей.</summary>
    private sealed record Desired(string Title, int Cost, bool Input, string Prompt, bool Enabled = true, bool Paused = false,
                                  int Cooldown = 0, string Color = "", bool Full = false);

    private Dictionary<string, Desired> GetDesired()
    {
        var outp = new Dictionary<string, Desired>();
        var m = _hub.S.Obj("music");
        if (m.Bool("rewards_enabled"))
            foreach (var kv in m.Obj("rewards"))
                if (kv.Value.Bool("enabled"))
                    outp["music:" + kv.Key] = new Desired(L.TE(kv.Value.Str("title")), kv.Value.Int("cost"),
                        kv.Key is "order" or "priority", kv.Key == "skip" ? L.TE("Пропускает текущий трек") : L.TE(MusicPrompt));
        if (_hub.S.Bool("alerts.enabled"))
            foreach (var a in _hub.Alerts.Items)
                if (a.Bool("enabled"))
                {
                    var prompt = a.Str("text");
                    outp["alert:" + a.Str("id")] = new Desired(a.Str("reward_title"), a.Int("cost"), false,
                        prompt.Length > 200 ? prompt[..200] : prompt);
                }
        foreach (var (key, title, cost) in _hub.Wheel.RewardsWanted())
            outp[key] = new Desired(title, cost, false, L.TE("Крутит колесо фортуны на стриме"));
        foreach (var r in _hub.ViewerWheel.RewardsWanted())
            outp[r.Key] = new Desired(r.Title, r.Cost, r.Input, L.TE(r.Prompt), r.Enabled, r.Paused, r.Cooldown, r.Color, true);
        return outp;
    }

    public void ScheduleSync() => _hub.Loop.Start(Sync);

    public async Task Sync()
    {
        if (!_hub.Twitch.Streamer.Ready) { Status = "нет входа стримера"; return; }
        if (_running) { _pending = true; return; }
        _running = true;
        try
        {
            do
            {
                _pending = false;
                await SyncOnce();
            } while (_pending);
        }
        finally { _running = false; }
    }

    private async Task SyncOnce()
    {
        var tw = _hub.Twitch;
        var log = _hub.Log;
        Dictionary<string, JsonNode> existing;
        try
        {
            existing = (await tw.ListRewards()).ToDictionary(r => r.Str("id"), r => r);
        }
        catch (TwitchException e)
        {
            NoPoints = e.Status == 403;
            Status = e.Status == 403 ? "канал не имеет доступа к баллам (нужен статус компаньона/партнёра)" : $"ошибка: {e.Reason}";
            log.Error($"Награды: {Status}");
            return;
        }
        NoPoints = false;
        var desired = GetDesired();
        var newIds = new JsonObject();
        var errors = 0;
        var foreign = new HashSet<string>();
        List<JsonNode> all = null;   // все награды канала — загружаются, только если понадобятся
        async Task<JsonNode> FindForeign(string title)
        {
            if (all == null)
            {
                try { all = await tw.ListRewards(false); }
                catch (TwitchException) { all = new List<JsonNode>(); }
            }
            return all.FirstOrDefault(r => !existing.ContainsKey(r.Str("id")) &&
                string.Equals(r.Str("title").Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        foreach (var (key, d) in desired)
        {
            var title = d.Title.Length > 45 ? d.Title[..45] : d.Title;
            var body = new Dictionary<string, object>
            {
                ["title"] = title, ["cost"] = Math.Max(1, d.Cost), ["is_enabled"] = d.Enabled,
                ["is_user_input_required"] = d.Input, ["prompt"] = d.Prompt,
            };
            if (d.Full)
            {
                body["is_global_cooldown_enabled"] = d.Cooldown > 0;
                if (d.Cooldown > 0) body["global_cooldown_seconds"] = d.Cooldown;
                if (d.Color != "") body["background_color"] = d.Color;
            }
            var rid = Ids.Str(key);
            try
            {
                if (rid != "" && existing.TryGetValue(rid, out var r))
                {
                    var differs = r.Str("title") != title || r.Int("cost") != Math.Max(1, d.Cost) || r.Bool("is_enabled") != d.Enabled ||
                                  r.Bool("is_user_input_required") != d.Input || r.Str("prompt") != d.Prompt;
                    if (d.Full)
                        differs = differs || r.Bool("is_paused") != d.Paused ||
                                  r.Bool("global_cooldown_setting.is_enabled") != d.Cooldown > 0 ||
                                  d.Cooldown > 0 && r.Int("global_cooldown_setting.global_cooldown_seconds") != d.Cooldown ||
                                  d.Color != "" && !string.Equals(r.Str("background_color"), d.Color, StringComparison.OrdinalIgnoreCase);
                    if (differs)
                    {
                        if (d.Full) body["is_paused"] = d.Paused;
                        await tw.UpdateReward(rid, body);
                    }
                    newIds[key] = rid;
                }
                else if (await FindForeign(title) is { } f)
                {
                    // награда с таким названием уже есть, но создана другим ключом приложения — используем её как есть
                    newIds[key] = f.Str("id");
                    foreign.Add(f.Str("id"));
                }
                else
                {
                    var created = await tw.CreateReward(body);
                    newIds[key] = created.Str("id");
                    log.Add("system", $"Создана награда «{title}»");
                    // при создании Twitch не принимает «на паузе» — ставим отдельным запросом
                    if (d.Full && d.Paused) await tw.UpdateReward(created.Str("id"), new { is_paused = true });
                }
            }
            catch (TwitchException e)
            {
                errors++;
                log.Error($"Награда «{title}»: {e.Reason}");
            }
        }
        var used = new HashSet<string>(newIds.Select(p => J.AsStr(p.Value)));
        foreach (var (rid, r) in existing)
        {
            if (used.Contains(rid)) continue;
            var oldKey = Ids.FirstOrDefault(p => J.AsStr(p.Value) == rid).Key ?? "";
            try
            {
                if (oldKey.StartsWith("alert:") || oldKey.StartsWith("wheel:") || oldKey.StartsWith("vwheel:"))
                    await tw.DeleteReward(rid);
                else
                {
                    if (r.Bool("is_enabled")) await tw.UpdateReward(rid, new { is_enabled = false });
                    newIds[oldKey != "" ? oldKey : "orphan:" + rid] = rid;
                }
            }
            catch (TwitchException e) { log.Error($"Награда «{r.Str("title")}»: {e.Reason}"); }
        }
        var wasForeign = Foreign;
        _hub.State.Data["reward_ids"] = newIds;
        Foreign = foreign;
        _hub.State.Save();
        if (foreign.Count > 0 && !foreign.SetEquals(wasForeign))
            log.Add("skip", $"Награды {string.Join(", ", foreign.Select(id => "«" + all.First(r => r.Str("id") == id).Str("title") + "»"))} созданы другим способом входа в Twitch " +
                "(другим ключом приложения). Программа принимает их выкупы, но не может менять цену и возвращать баллы. " +
                "Чтобы всё работало полностью, удалите эти награды в панели Twitch («Баллы канала» → «Управление наградами») — программа сама создаст их заново.");
        Status = errors == 0 ? "синхронизировано" : $"синхронизировано с ошибками ({errors})";
        if (foreign.Count > 0) Status += $" · {foreign.Count} созданы другим входом — их баллы не возвращаются";
    }

    public async Task Complete(string rewardId, string redemptionId, bool ok)
    {
        if (string.IsNullOrEmpty(rewardId) || string.IsNullOrEmpty(redemptionId)) return;   // тестовый показ
        if (IsForeign(rewardId))
        {
            // Twitch не даёт отмечать выкупы чужих наград — запрос останется в «Очереди запросов» на Twitch
            if (!ok) _hub.Log.Add("skip", "Баллы не возвращены автоматически: награда создана другим способом входа. Верните их вручную на Twitch («Очередь запросов наград») или пересоздайте награду.");
            return;
        }
        try { await _hub.Twitch.SetRedemption(rewardId, redemptionId, ok ? "FULFILLED" : "CANCELED"); }
        catch (Exception e) { _hub.Log.Error($"Не удалось {(ok ? "подтвердить" : "вернуть баллы за")} выкуп: {e.Message}"); }
    }

    private readonly JsonStore _ledger = new(System.IO.Path.Combine(Config.Profile,"music-settlements.json"));
    private readonly HashSet<string> _processing = new(), _incoming = new();

    public void ResumePayments()
    {
        foreach (var kv in _ledger.Data.ToList())
        {
            var t = _hub.Music.Queue.FirstOrDefault(x => x.Redemption?.RedemptionId == kv.Key);
            if (t != null) t.Pay = kv.Value.Str("state");
            if (kv.Value.Str("state") is "settling" or "manual")
                _hub.Loop.Start(() => Deliver(kv.Key,t));
        }
    }

    private bool AutoConfirm => _hub.S.Bool("music.auto_confirm", true);

    public void Schedule(Track t, bool confirm, bool tell)
    {
        if (t?.Redemption == null || t.Pay != "pending") return;
        var (rid,id,cost) = t.Redemption.Value;
        if (string.IsNullOrEmpty(id)) return;
        if (_ledger.Data[id] != null) { t.Pay = _ledger.Data[id].Str("state"); return; }
        var initialState = confirm && !AutoConfirm ? "awaiting_staff" : "settling";
        _ledger.Data[id] = new JsonObject {
            ["rid"]=rid, ["confirm"]=confirm, ["cost"]=cost, ["state"]=initialState,
            ["name"]=t.Requester, ["login"]=t.Login, ["title"]=t.Title,
            ["stream"]=_hub.Stream.Key, ["channel"]=_hub.Twitch.BroadcasterId, ["tell"]=tell
        };
        try { _ledger.Save(); }
        catch (Exception e)
        {
            _ledger.Data.Remove(id);
            _hub.Log.Error("Проверьте награду вручную на Twitch. Ошибка записи операции " + e.Message);
            return;
        }
        t.Pay = initialState;
        _hub.Music.SaveQueue(true);
        if (initialState == "awaiting_staff")
        {
            _hub.Log.Add("music", $"Подтвердите в очереди Twitch · {t.Requester} · {t.Title}");
            return;
        }
        _hub.Loop.Start(() => Deliver(id,t));
    }

    internal static async Task<bool> Reconcile(string target, Func<Task<string>> read,
        Func<Task> apply, Func<int,Task> wait, Action<Exception> log, Func<bool> allowed = null)
    {
        foreach (var delay in new[] {0,3000,8000})
        {
            if (delay > 0) await wait(delay);
            try
            {
                if (allowed != null && !allowed()) return false;
                var state = await read();
                if (state == target) return true;
                if (state != "UNFULFILLED") return false;
                if (allowed != null && !allowed()) return false;
                await apply();
                return true;
            }
            catch (Exception e) { log(e); }
        }
        return false;
    }

    private async Task Deliver(string id,Track track)
    {
        var item = _ledger.Data[id];
        if (item == null || item.Str("state") is "done" or "refunded" or "awaiting_staff" || !_processing.Add(id)) return;
        try
        {
            var rid = item.Str("rid");
            var confirm = item.Bool("confirm");
            var target = confirm ? "FULFILLED" : "CANCELED";
            var tw = _hub.Twitch;
            for (var i=0; i<60 && !tw.Streamer.Ready; i++) await Task.Delay(1000);
            bool Available() => tw.Streamer.Ready && !IsForeign(rid) &&
                (item.Str("channel") == "" || item.Str("channel") == tw.BroadcasterId);
            bool Allowed() => !confirm || AutoConfirm;
            var success = await Reconcile(target, async () =>
            {
                if (!Available()) return "";
                var reply = await tw.Api(System.Net.Http.HttpMethod.Get,"/channel_points/custom_rewards/redemptions",
                    new() { ["broadcaster_id"]=tw.BroadcasterId, ["reward_id"]=rid, ["id"]=id });
                var row = reply.Arr("data")?.FirstOrDefault(x=>x.Str("id")==id);
                return row.Str("status").ToUpperInvariant();
            }, () => Available() ? tw.SetRedemption(rid,id,target) : Task.FromException(new InvalidOperationException()),
            ms=>Task.Delay(ms),e=>_hub.Log.Add("skip","Проверка операции Twitch: " + e.Message), Allowed);
            var result = success ? (confirm ? "done" : "refunded") : (Allowed() ? "manual" : "awaiting_staff");
            item["state"] = result;
            _ledger.Save();
            if (track != null) { track.Pay = result; _hub.Music.SaveQueue(true); }
            var name = item.Str("name");
            var title = item.Str("title");
            if (result == "awaiting_staff")
            {
                _hub.Log.Add("music", $"Подтвердите в очереди Twitch · {name} · {title}");
                return;
            }
            if (!success)
            {
                _hub.Log.Error($"Проверьте вручную на Twitch: {name}, {title}, {id}");
                return;
            }
            _hub.Stats.Music(item.Str("stream"),confirm?"paid":"refund",confirm?"ok":"refunded",item.Str("login"),name,title,item.Int("cost"));
            _hub.Log.Add("music", (confirm ? "Заказ подтверждён: " : "Баллы возвращены: ") + name + " · " + title);
            if (!confirm && item.Bool("tell") && name != "" && _hub.S.Bool("music.chat_errors",true))
                await tw.SendChat($"@{name}, баллы за «{title}» возвращены");
        }
        finally { _processing.Remove(id); }
    }

    // ---------- выкупы ----------
    public async Task OnRedemption(JsonNode ev)
    {
        var rid = ev.Str("reward.id");
        var redId = ev.Str("id");
        var key = KeyFor(rid);
        var name = ev.Str("user_name");
        var login = ev.Str("user_login");
        _hub.Events.Notify("reward", new() { ["user"] = name, ["reward"] = ev.Str("reward.title"), ["cost"] = ev.Str("reward.cost") });
        var status = ev.Str("status");
        if (key == null)
        {
            // Награда с названием как у алерта/заказа музыки, но не связанная с программой —
            // скорее всего, её создали вручную на Twitch или связь потерялась.
            var title = ev.Str("reward.title");
            if (GetDesired().Values.Any(d => string.Equals(d.Title, title, StringComparison.OrdinalIgnoreCase)))
                _hub.Log.Error($"Награда «{title}» выкуплена, но она не связана с программой (создана вручную на Twitch?). " +
                               "Удалите её на Twitch и нажмите «Синхронизировать с Twitch» в разделе «Награды».");
            return;
        }
        if (status != "" && status != "unfulfilled") return;
        var cost = ev.Int("reward.cost");
        if (key.StartsWith("music:"))
        {
            if (_ledger.Data[redId] != null || _hub.Music.Current?.Redemption?.RedemptionId == redId ||
                _hub.Music.Queue.Any(t=>t.Redemption?.RedemptionId == redId) || !_incoming.Add(redId)) return;
            try { await MusicRedemption(key[6..], ev, rid, redId, cost, name, login); }
            finally { _incoming.Remove(redId); }
        }
        else if (key.StartsWith("alert:"))
            await _hub.Alerts.OnRedemption(key[6..], rid, redId, name, login);
        else if (key.StartsWith("wheel:"))
            await _hub.Wheel.OnRedemption(key[6..], rid, redId, name, login, ev.Str("user_id"));
        else if (key.StartsWith("vwheel:"))
        {
            // vwheel:{колесо}:{номер награды}
            var parts = key.Split(':');
            await _hub.ViewerWheel.OnRedemption(parts.Length > 1 ? parts[1] : "", parts.Length > 2 && int.TryParse(parts[2], out var n) ? n : 0, ev);
        }
        else
            await Complete(rid, redId, false);
    }

    // приоритет зрителя (VIP, подписка) — на 10 минут, чтобы не спрашивать Twitch при каждом заказе
    private readonly Dictionary<string, (int P, double Ts)> _prioCache = new();

    /// <summary>VIP и подписка проверяются одновременно и параллельно с поиском трека. Ошибка — приоритет 0.</summary>
    private async Task<int> PriorityFor(JsonNode ev, OrderTiming tm)
    {
        var m = _hub.S.Obj("music");
        var uid = ev.Str("user_id");
        bool vipOn = m.Bool("vip_priority"), subOn = m.Bool("sub_priority");
        if (!vipOn && !subOn || uid == "") return 0;
        var key = uid + (vipOn ? "v" : "") + (subOn ? "s" : "");
        if (_prioCache.TryGetValue(key, out var c) && ActionLog.Now - c.Ts < 600) { tm.Priority = 0; return c.P; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var vip = vipOn ? _hub.Twitch.IsVip(uid) : Task.FromResult(false);
            var sub = subOn ? _hub.Twitch.IsSubscriber(uid) : Task.FromResult(false);
            await Task.WhenAll(vip, sub);
            var p = vip.Result ? 2 : sub.Result ? 1 : 0;
            _prioCache[key] = (p, ActionLog.Now);
            if (_prioCache.Count > 2000) _prioCache.Clear();
            return p;
        }
        catch (Exception e)
        {
            _hub.Log.Add("skip", $"Не удалось проверить VIP/подписку: {(e is TwitchException te ? te.Reason : e.Message)}");
            return 0;
        }
        finally { tm.Priority = sw.Elapsed.TotalSeconds; }
    }

    private async Task MusicRedemption(string kind, JsonNode ev, string rid, string redId, int cost, string name, string login)
    {
        var music = _hub.Music;
        var stats = _hub.Stats;
        var sk = _hub.Stream.Key;
        if (kind == "skip")
        {
            var cur = music.Current;
            if (cur != null && music.Skip($"награда от {login}", login == cur.Login ? SkipBy.Requester : SkipBy.Reward))
            {
                if (AutoConfirm)
                {
                    await Complete(rid, redId, true);
                    stats.Music(sk, "skip", "ok", login, name, cur.Title, cost);
                }
                else
                {
                    Schedule(new Track { Redemption=(rid,redId,cost), Pay="pending", Login=login,
                        Requester=name, Title="Пропуск · "+cur.Title },true,false);
                    stats.Music(sk, "skip", "ok", login, name, cur.Title, 0);
                }
            }
            else
            {
                Schedule(new Track { Redemption=(rid,redId,cost), Pay="pending", Login=login, Requester=name, Title="Пропуск" },false,true);
                stats.Music(sk, "skip", "rejected", login, name, "", 0);
                await _hub.Twitch.SendChat($"@{name}, сейчас ничего не играет — проверьте статус возврата в Twitch");
            }
            return;
        }
        var tm = new OrderTiming();
        // приоритет проверяется одновременно с поиском трека, а не перед ним
        var priority = kind == "priority" ? Task.FromResult(3) : PriorityFor(ev, tm);
        if (!_hub.YtDlp.Ready || _hub.YtDlp.Installing)
            await _hub.Twitch.SendChat($"@{name}, готовлю плеер к первому запуску — заказ будет обработан примерно через минуту");
        var (ok, text, track) = await music.Request(ev.Str("user_input"), name, login, 0, false, (rid, redId, cost), priority, tm);
        if(!ok && (text.Contains("YouTube") || text.Contains("yt-dlp"))) _hub.Doctor.Failed(_hub,"Поиск",text);
        // Принятый заказ НЕ подтверждается сразу: покупка остаётся «ожидающей» и подтверждается, когда трек
        // отыграет 30 секунд (Music.ConfirmPay). Отклонённый — возвращается сразу, как раньше.
        if (!ok) Schedule(new Track { Redemption=(rid,redId,cost), Pay="pending", Login=login, Requester=name, Title=ev.Str("user_input") },false,true);
        // потраченные баллы учитываются в статистике при подтверждении (тип paid), а не при заказе
        stats.Music(sk, ok ? kind : Music.IsRepeatText(text) ? "repeat" : kind, ok ? "ok" : "rejected", login, name, track?.Title ?? ev.Str("user_input"), 0);
        _hub.Log.Add("music", $"Заказ от {login}: {text}");
        if (!ok) await _hub.Twitch.SendChat($"@{name}, заказ отклонён: {text}. Проверьте статус возврата в Twitch");
        else if (_hub.S.Bool("music.announce")) await _hub.Twitch.SendChat($"@{name}, {text}");
    }
}
