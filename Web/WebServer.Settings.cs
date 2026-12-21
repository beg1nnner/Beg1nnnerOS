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

public sealed partial class WebServer
{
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
            ["historyProfile"] = Config.ProfileName, ["devices"] = Player.Devices(), ["access"] = Commands.Access, ["hotkey_actions"] = actions, ["event_types"] = events,
        });
    }

    private IResult SaveSettings(JsonNode body)
    {
        var original = _hub.S;
        var data = (JsonObject)original.DeepClone();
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
                    if (nw.Str("performance") is not ("eco" or "standard" or "max" or "auto")) nw["performance"]="standard";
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
        _hub.Settings.Commit(data);
        TrimCovers();
        _hub.ApplyLanguage();
        _hub.Music.ApplySettings();
        if (body["captions"] != null) _hub.Captions.Apply();
        if (_hub.Donations.Token != oldDa) _hub.Donations.Restart();
        if (_hub.Twitch.Streamer.Ready && new[] { "twitch.client_id", "twitch.client_secret" }.Any(k => original.Str(k) != data.Str(k))) _hub.EventSub.Restart();
        if (body["hotkeys"] is JsonObject) _hub.ApplyHotkeys();
        if (RewardsSig() != oldRewards) _hub.Rewards.ScheduleSync();
        return Ok(null, new() { ["restart_required"] = data.Int("server.port") != oldPort });
    }
}
