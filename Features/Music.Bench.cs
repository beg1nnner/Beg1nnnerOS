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
    // ---------- проверка скорости заказа ----------
    // Прогоняет набор заказов двумя способами — прежним (до 2.7.1) и новым — и печатает время каждого шага.
    // Файлы скачиваются во временную папку и удаляются; очередь, кэш и баллы не затрагиваются.
    private sealed class BenchPass { public double Search = -1, Info = -1, Download = -1, Loudness = -1, Total = -1; public string Error = ""; }
    private sealed class BenchRow { public string Query = ""; public BenchPass Old = new(), New = new(); }
    private sealed class BenchRun { public bool Running; public int Done, Total; public double Launch = -1; public string Text = "", Error = ""; public List<BenchRow> Rows = new(); }
    private BenchRun _bench;

    public object BenchState()
    {
        var b = _bench;
        if (b == null) return null;
        object P(BenchPass p) => new { search = R(p.Search), info = R(p.Info), download = R(p.Download), loudness = R(p.Loudness), total = R(p.Total), error = p.Error };
        return new
        {
            running = b.Running, done = b.Done, total = b.Total, launch = R(b.Launch), text = b.Text, error = b.Error,
            rows = b.Rows.Select(r => new { query = r.Query, old = P(r.Old), @new = P(r.New) }).ToList(),
        };
    }

    private static double R(double x) => x < 0 ? -1 : Math.Round(x, 2);

    public void StartBench(List<string> items)
    {
        if (_bench?.Running == true) throw new UserError("Проверка уже идёт");
        items = items.Select(x => x.Trim()).Where(x => x != "").Take(20).ToList();
        if (items.Count == 0) throw new UserError("Добавьте хотя бы один заказ: название или ссылку YouTube");
        _bench = new BenchRun { Running = true, Total = items.Count };
        _ = RunBench(items, _bench);
    }

    private async Task RunBench(List<string> items, BenchRun b)
    {
        var root = Path.Combine(Path.GetTempPath(), "Beg1nnnerOS-bench");
        try
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            b.Launch = await _hub.YtDlp.LaunchTime();
            for (var i = 0; i < items.Count; i++)
            {
                var row = new BenchRow { Query = items[i] };
                b.Rows.Add(row);
                // порядок способов чередуется, чтобы ни один не выигрывал за счёт «прогретого» YouTube
                foreach (var pass in i % 2 == 0 ? new[] { "new", "old" } : new[] { "old", "new" })
                {
                    var dir = Path.Combine(root, pass + i);
                    Directory.CreateDirectory(dir);
                    var p = pass == "old" ? row.Old : row.New;
                    try { await (pass == "old" ? BenchOld(items[i], dir, p) : BenchNew(items[i], dir, p)); }
                    catch (Exception e) { p.Error = Reason(e); }
                }
                b.Done++;
            }
            b.Text = BenchTable(b);
            foreach (var line in b.Text.Split('\n')) _hub.Log.Add("debug", line);
        }
        catch (Exception e) { b.Error = Reason(e); }
        finally
        {
            b.Running = false;
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    /// <summary>Прежний способ: поиск → отдельный запуск за сведениями → отдельный запуск для скачивания → измерение громкости до старта.</summary>
    private async Task BenchOld(string q, string dir, BenchPass p)
    {
        var all = Stopwatch.StartNew();
        var sw = Stopwatch.StartNew();
        string url = q;
        if (!YtRe.IsMatch(q)) { var c = await _hub.YtDlp.SearchFlat(q, "search"); p.Search = sw.Elapsed.TotalSeconds; url = c[0].PageUrl; }
        else p.Search = 0;
        sw.Restart();
        var info = await _hub.YtDlp.ByUrl(url, "youtube");
        p.Info = sw.Elapsed.TotalSeconds;
        sw.Restart();
        var path = await _hub.YtDlp.DownloadAudio(info.Vid, dir);
        p.Download = sw.Elapsed.TotalSeconds;
        sw.Restart();
        await Task.Run(() => Loudness.Measure(path));
        p.Loudness = sw.Elapsed.TotalSeconds;
        p.Total = all.Elapsed.TotalSeconds;
    }

    /// <summary>Новый способ: поиск → сведения и звук одним запуском → старт без ожидания громкости (её время — для справки).</summary>
    private async Task BenchNew(string q, string dir, BenchPass p)
    {
        var all = Stopwatch.StartNew();
        var sw = Stopwatch.StartNew();
        string url = q;
        if (!YtRe.IsMatch(q)) { var c = await _hub.YtDlp.SearchFlat(q, "search"); p.Search = sw.Elapsed.TotalSeconds; url = c[0].PageUrl; }
        else p.Search = 0;
        sw.Restart();
        var job = _hub.YtDlp.Fetch(url, "youtube", dir);
        await job.Info;
        p.Info = sw.Elapsed.TotalSeconds;
        sw.Restart();
        var path = await job.File;
        p.Download = sw.Elapsed.TotalSeconds;
        p.Total = all.Elapsed.TotalSeconds;   // плеер стартует здесь — громкость меряется уже во время воспроизведения
        sw.Restart();
        await Task.Run(() => Loudness.Measure(path, maxSeconds: 25));
        p.Loudness = sw.Elapsed.TotalSeconds;
    }

    private static string BenchTable(BenchRun b)
    {
        string F(double x) => x < 0 ? "—" : x.ToString("0.0", Ru);
        var lines = new List<string>
        {
            $"Проверка скорости заказа: {b.Rows.Count} заказов · запуск yt-dlp (--version) {F(b.Launch)} с",
            "Заказ | было: поиск / сведения / загрузка / громкость = всего | стало: поиск / сведения+загрузка… / громкость (в фоне) = всего",
        };
        foreach (var r in b.Rows)
        {
            var o = r.Old.Error != "" ? "ошибка: " + r.Old.Error : $"{F(r.Old.Search)} / {F(r.Old.Info)} / {F(r.Old.Download)} / {F(r.Old.Loudness)} = {F(r.Old.Total)}";
            var n = r.New.Error != "" ? "ошибка: " + r.New.Error : $"{F(r.New.Search)} / {F(r.New.Info)} / {F(r.New.Download)} / ({F(r.New.Loudness)}) = {F(r.New.Total)}";
            lines.Add($"{Short(r.Query, 50)} | {o} | {n}");
        }
        var ok = b.Rows.Where(r => r.Old.Error == "" && r.New.Error == "").ToList();
        if (ok.Count > 0)
            lines.Add($"В среднем: было {F(ok.Average(r => r.Old.Total))} с, стало {F(ok.Average(r => r.New.Total))} с");
        return string.Join("\n", lines);
    }
}
