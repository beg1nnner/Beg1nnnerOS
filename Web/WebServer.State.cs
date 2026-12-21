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
    private JsonObject _snapshot;
    private long _snapshotAt;
    private JsonObject StateSnapshot()
    {
        var now = Environment.TickCount64;
        if (_snapshot == null || now - _snapshotAt >= 250)
        {
            _snapshot = J.From(StateObj()).AsObject();
            _snapshotAt = now;
        }
        return _snapshot;
    }

    internal static JsonObject Changes(JsonObject before,JsonObject after)
    {
        var result=new JsonObject();
        foreach (var (key,value) in after)
        {
            if (before.TryGetPropertyValue(key,out var old) && JsonNode.DeepEquals(old,value)) continue;
            if (old is JsonObject a && value is JsonObject b)
                result[key]=a.All(kv=>b.ContainsKey(kv.Key)) ? Changes(a,b) : new JsonObject { ["$replace"]=b.DeepClone() };
            else result[key]=value?.DeepClone();
        }
        return result;
    }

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
        JsonObject last = null;
        var delta = ctx.Request.Query["delta"]=="1";
        var delay = ctx.Request.Query["mode"].ToString() switch { "eco"=>1000, "standard"=>500, _=>250 };
        try
        {
            while (ws.State == WebSocketState.Open && !reader.IsCompleted && !ct.IsCancellationRequested)
            {
                var snapshot = await _hub.Loop.CallSync(StateSnapshot);
                if (!ReferenceEquals(snapshot,last))
                {
                    var payload = delta && last!=null ? Changes(last,snapshot) : snapshot;
                    if (payload.Count>0 && (delta || !JsonNode.DeepEquals(snapshot,last)))
                    {
                        var key = delta && last!=null ? "patch" : "data";
                        var json = "{\"ok\":true,\""+key+"\":"+payload.ToJsonString(J.Options)+"}";
                        await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)),WebSocketMessageType.Text,true,ct);
                    }
                    last = snapshot;
                }
                await Task.Delay(ctx.Request.Query["mode"]=="auto" ? _hub.Health.Interval : delay,ct);
            }
        }
        catch { }
    }
}
