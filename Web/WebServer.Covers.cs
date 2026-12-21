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
    private readonly Dictionary<string, (byte[] Data, string Type)> _covers = new();
    private readonly Queue<string> _coverOrder = new();
    private long _coverBytes;
    private int _coverLimit = 64;
    private readonly SemaphoreSlim _coverSlots = new(4,4);
    private void TrimCovers()
    {
        lock (_covers)
        {
            _coverLimit = _hub.S.Str("ui.performance") switch { "auto"=>_hub.Health.Interval==1000?32:64, "eco"=>32, "max"=>128, _=>64 };
            EvictCovers();
        }
    }
    private void EvictCovers()
    {
        while (_coverOrder.Count>512 || _coverBytes>_coverLimit*1048576L)
            if (_covers.Remove(_coverOrder.Dequeue(),out var entry)) _coverBytes-=entry.Data.Length;
    }

    private async Task<IResult> CoverProxy(HttpContext c)
    {
        var u = c.Request.Query["u"].ToString();
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !(uri.Host == "i.ytimg.com" || uri.Host.EndsWith(".yandex.net") || uri.Host == "avatars.yandex.net"))
            return Results.BadRequest();
        (byte[] Data, string Type) hit;
        Task<(byte[] Data,string Type)> load = null;
        lock (_covers)
        {
            if (!_covers.TryGetValue(u,out hit) && !_coverTasks.TryGetValue(u,out load))
                _coverTasks[u] = load = FetchCover(u,uri);
        }
        if (load != null) hit = await load.WaitAsync(c.RequestAborted);
        if (hit.Data == null) return Results.NotFound();
        c.Response.Headers["Cache-Control"] = "private, max-age=86400";
        return Results.Bytes(hit.Data,hit.Type);
    }

    private readonly Dictionary<string,Task<(byte[] Data,string Type)>> _coverTasks = new();
    private async Task<(byte[] Data,string Type)> FetchCover(string key,Uri uri)
    {
        await Task.Yield();
        await _coverSlots.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var resp = await _hub.Http.GetAsync(uri,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            var type = resp.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
            if (!resp.IsSuccessStatusCode || !type.StartsWith("image/") || resp.Content.Headers.ContentLength is > 2_000_000) return default;
            using var input = await resp.Content.ReadAsStreamAsync(timeout.Token);
            var data = await ReadCover(input,timeout.Token);
            if (data == null) return default;
            lock (_covers)
            {
                _covers[key] = (data,type);
                _coverOrder.Enqueue(key);
                _coverBytes+=data.Length; EvictCovers();
            }
            return (data,type);
        }
        catch { return default; }
        finally { _coverSlots.Release(); lock (_covers) _coverTasks.Remove(key); }
    }

    internal static async Task<byte[]> ReadCover(Stream input,CancellationToken ct)
    {
        const int cap = 2_000_000;
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        while (true)
        {
            var n = await input.ReadAsync(chunk.AsMemory(0,Math.Min(chunk.Length,cap+1-(int)buffer.Length)),ct);
            if (n == 0) return buffer.ToArray();
            if (buffer.Length+n > cap) return null;
            buffer.Write(chunk,0,n);
        }
    }
}
