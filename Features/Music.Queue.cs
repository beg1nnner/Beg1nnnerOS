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
    // ---------- сохранение очереди (на случай вылета или перезапуска) ----------
    private static string QueueFile => Path.Combine(Config.Profile, "queue.json");
    private string _savedSig = "";
    private double _savedPos = -1;

    private static JsonObject TrackJson(Track t, double pos = 0) => new()
    {
        ["vid"] = t.Vid, ["title"] = t.Title, ["url"] = t.PageUrl, ["duration"] = t.Duration, ["requester"] = t.Requester,
        ["login"] = t.Login, ["priority"] = t.Priority, ["source"] = t.Source, ["views"] = t.Views,
        ["reward_id"] = t.Redemption?.RewardId ?? "", ["redemption_id"] = t.Redemption?.RedemptionId ?? "",
        ["cost"] = t.Redemption?.Cost ?? 0, ["pay"] = t.Pay, ["position"] = Math.Round(pos, 1), ["cover"] = t.Cover,
        ["artist"] = t.Artist, ["channel"] = t.Channel,
    };

    private static Track TrackFrom(JsonNode n) => new()
    {
        Vid = n.Str("vid"), Title = n.Str("title"), PageUrl = n.Str("url"), Duration = n.Int("duration"),
        Requester = n.Str("requester"), Login = n.Str("login"), Priority = n.Int("priority"), Source = n.Str("source", "youtube"),
        Views = (long)n.Num("views", -1), ResumeAt = n.Num("position"), Cover = n.Str("cover"),
        Redemption = n.Str("redemption_id") != "" ? (n.Str("reward_id"), n.Str("redemption_id"), n.Int("cost")) : null,
        // до 2.7.1 покупка подтверждалась сразу при заказе — сохранённые без состояния считаем подтверждёнными
        Pay = n.Str("redemption_id") == "" ? "" : n.Str("pay", "done"),
        Artist = n.Str("artist"), Channel = n.Str("channel"),
    };

    /// <summary>Записывает очередь и текущий трек. Заказы резервного плейлиста не сохраняются — они и так вернутся.</summary>
    public void SaveQueue(bool force = false)
    {
        try
        {
            var cur = Current != null && !Current.Fallback ? Current : null;
            var queue = Queue.Where(t => !t.Fallback).ToList();
            var sig = (cur?.Id ?? "") + ":" + cur?.Pay + "|" + string.Join(",", queue.Select(t => t.Id + ":" + t.Priority + ":" + t.Pay)) + "|" + _recent.Count;
            var pos = cur == null ? 0 : Loading ? cur.ResumeAt : Position;   // пока трек грузится, плеер ещё не на нём
            // очередь не менялась — позицию текущего трека обновляем раз в 10 секунд
            if (!force && sig == _savedSig && (cur == null || Math.Abs(pos - _savedPos) < 10)) return;
            var js = new JsonObject
            {
                ["saved"] = ActionLog.Now,
                ["current"] = cur != null ? TrackJson(cur, pos) : null,
                ["queue"] = new JsonArray(queue.Select(t => (JsonNode)TrackJson(t)).ToArray()),
                ["recent"] = new JsonArray(_recent.Select(r => (JsonNode)new JsonObject
                {
                    ["vid"] = r.Vid, ["keys"] = string.Join("\n", r.Keys), ["ts"] = r.Ts, ["order"] = r.Order,
                }).ToArray()),
            };
            var tmp = QueueFile + ".tmp";
            File.WriteAllText(tmp, js.ToJsonString());
            if (File.Exists(QueueFile)) File.Replace(tmp, QueueFile, QueueFile+".prev");
            else File.Move(tmp, QueueFile);
            _savedSig = sig; _savedPos = pos;
        }
        catch (Exception e) { _hub.Log.Add("skip", "Сохранение очереди: " + e.Message); }
    }

    private async Task PersistLoop()
    {
        while (!_hub.Health.Token.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (!_hub.Health.Token.IsCancellationRequested) SaveQueue();
        }
    }

    /// <summary>При запуске: возвращает очередь и недоигранный трек (если сохранены не больше N часов назад).</summary>
    private void RestoreQueue()
    {
        try
        {
            JsonObject Read(string path) {
                var state=JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
                if (state?["queue"] is not JsonArray || state.Num("saved")<=0)
                    throw new InvalidDataException("Снимок очереди повреждён");
                return state;
            }
            if (!File.Exists(QueueFile) && !File.Exists(QueueFile+".prev")) return;
            JsonObject js;
            try { js=Read(QueueFile); }
            catch(Exception) when (File.Exists(QueueFile+".prev")) {
                js=Read(QueueFile+".prev");
                _hub.Log.Add("music","Использована предыдущая копия очереди");
            }
            // недавно сыгранные заказы — для защиты от повторов (переживают перезапуск независимо от восстановления очереди)
            foreach (var r in js["recent"] as JsonArray ?? new JsonArray())
                if (ActionLog.Now - r.Num("ts") < 24 * 3600)
                    _recent.Add(new RecentPlay(r.Str("vid"), r.Str("keys").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(), r.Num("ts"), r.Bool("order")));
            var age = ActionLog.Now - js.Num("saved");
            var maxH = Math.Clamp(Cfg.Int("restore_hours", 12), 1, 168);
            var skipRestore = !Cfg.Bool("restore_queue", true) || age > maxH * 3600;
            if (skipRestore)
            {
                // очередь не возвращаем — баллы за неподтверждённые заказы возвращаем зрителям
                var saved = new List<Track>();
                if (js["current"] is JsonObject c0 && c0.Str("vid") != "") saved.Add(TrackFrom(c0));
                foreach (var n in js["queue"] as JsonArray ?? new JsonArray()) if (n.Str("vid") != "") saved.Add(TrackFrom(n));
                var pending = saved.Where(t => t.Pay == "pending").ToList();
                if (saved.Count > 0 && Cfg.Bool("restore_queue", true))
                    _hub.Log.Add("music", $"Старая очередь (сохранена {(int)(age / 3600)} ч назад) не восстановлена — больше {maxH} ч");
                if (pending.Count > 0)
                {
                    RefundMany(pending, "очередь не восстановлена после перезапуска программы");
                    SaveQueue(true);
                }
                return;
            }
            var restored = new List<Track>();
            if (js["current"] is JsonObject c && c.Str("vid") != "") restored.Add(TrackFrom(c));
            foreach (var n in js["queue"] as JsonArray ?? new JsonArray())
                if (n.Str("vid") != "") { var t = TrackFrom(n); t.ResumeAt = 0; restored.Add(t); }
            if (restored.Count == 0) return;
            Queue.InsertRange(0, restored);
            var first = restored[0];
            var resume = first.ResumeAt > 3 ? $", «{first.Title}» продолжится с {(int)first.ResumeAt / 60}:{(int)first.ResumeAt % 60:00}" : "";
            _hub.Log.Add("music", $"Очередь восстановлена после перезапуска: {restored.Count} {(restored.Count == 1 ? "трек" : restored.Count < 5 ? "трека" : "треков")}{resume}");
            RestoredInfo = $"Очередь восстановлена: {restored.Count} тр.";
            RestoredAt = ActionLog.Now;
            Wake();
        }
        catch (Exception e) { _hub.Log.Add("skip", "Восстановление очереди: " + e.Message); }
    }

    public string RestoredInfo = "";
    public double RestoredAt;

    // ---------- баллы: списываются только за сыгранный трек ----------
    // Покупка остаётся на Twitch «ожидающей», пока трек не отыграл 30 секунд (или не закончился раньше).
    // Пока она не подтверждена, баллы можно вернуть: трек не загрузился, его убрали, отменили или заблокировали.
    public const double PaySeconds = 30;
    internal static bool ShouldConfirm(Track track,bool loading,double position) =>
        track?.Pay == "pending" && !loading && position >= PaySeconds;

    /// <summary>Подтверждает покупку (баллы списаны окончательно). Повторный вызов ничего не делает.</summary>
    public void ConfirmPay(Track t) => _hub.Rewards.Schedule(t,true,false);

    public bool RefundPay(Track t,string reason,bool tell=true)
    {
        if (t?.Pay != "pending") return false;
        _hub.Rewards.Schedule(t,false,tell);
        return t.Pay == "settling";
    }

    public int RefundMany(IEnumerable<Track> tracks,string reason) =>
        tracks.Count(t=>RefundPay(t,reason,false));

    private async Task SayChat(string text)
    {
        try { await _hub.Twitch.SendChat(text); }
        catch (Exception e) { _hub.Log.Add("skip", $"Не удалось написать в чат: {e.Message}"); }
    }

    /// <summary>Трек перестал играть: что делать с покупкой зависит от того, кто и когда его остановил.</summary>
    private void SettleOnStop(Track t, SkipBy by)
    {
        if (t?.Pay != "pending") return;
        var pos = Loading && Current == t ? 0 : Position;
        if (by == SkipBy.Block) RefundPay(t, "трек заблокирован");
        else if (by == SkipBy.Staff && pos < PaySeconds && Cfg.Bool("refund_early_skip", true)) RefundPay(t, "стример пропустил трек");
        else ConfirmPay(t);   // голосование, «Пропуск» другого зрителя, сам заказчик, больше 30 секунд
    }
}
