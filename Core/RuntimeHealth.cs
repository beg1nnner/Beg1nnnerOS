using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Beg1nnnerOS.Core;

public sealed class RuntimeHealth
{
    private readonly Hub hub;
    private readonly CancellationTokenSource stop = new();
    public CancellationToken Token => stop.Token;
    private double cpu,ram,peak,lag;
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    private ulong lastIdle,lastTotal;
    private double systemCpu;
    private int lastErrors;
    private void UpdateLoad()
    {
        if (!GetSystemTimes(out var idle,out var kernel,out var user)) return;
        var total=kernel+user;
        if(lastTotal>0 && total>lastTotal && idle>=lastIdle)
            systemCpu=Math.Round(Math.Clamp(100d-100d*(idle-lastIdle)/(total-lastTotal),0,100),1);
        lastIdle=idle; lastTotal=total;
    }
    private long webRam,obsRam;
    private static long Memory(string name)
    {
        long total=0;
        foreach(var p in Process.GetProcessesByName(name))
            using(p) { try { total+=p.WorkingSet64; } catch(Exception) {} }
        return total/1048576;
    }
    public int Interval {get; private set;}=500;
    public readonly System.Collections.Generic.Dictionary<string,(double at,bool? active,bool visible)> Sources=new();
    internal int CpuPercent => (int)Math.Clamp(Math.Round(cpu),0,100);
    internal int MemoryMb => (int)Math.Round(ram);
    internal int DelayMs => (int)Math.Round(lag);
    internal string DoctorSummary()
    {
        var hints=Advice();
        return hints.Length==0?"Stream Doctor · замечаний нет":string.Join(" · ",hints.Take(4));
    }
    internal string ErrorSummary()
    {
        var names=new[]{"Twitch","OBS","SQLite","YouTube"};
        var groups=hub.Log.Tail(100,"error").GroupBy(x=>names.FirstOrDefault(n=>
            x.text.Contains(n,StringComparison.OrdinalIgnoreCase))??"прочее");
        return $"Ошибок за запуск {hub.Log.Errors} · последние 100 записей по категориям · "+
            string.Join(", ",groups.Select(g=>$"{g.Key} {g.Count()}").DefaultIfEmpty("нет"));
    }
    private string[] Advice()
    {
        var list=new System.Collections.Generic.List<string>();
        if(hub.SafeMode) list.Add("Безопасный режим. Перезапустите для запуска сервисов.");
        if(!hub.Twitch.Streamer.Ready) list.Add("Войдите в Twitch в подключениях.");
        else if(!hub.EventSub.Connected && !hub.SafeMode) list.Add("Нет событий Twitch. Переподключите EventSub.");
        if(hub.Music.ObsMode && !hub.Music.ObsConnected) list.Add("Откройте источник /music-obs в OBS и обновите его кэш.");
        if(hub.Stats.Integrity=="ERROR") list.Add("Ошибка SQLite. Закройте программу и сохраните копию stats.sqlite.");
        if(hub.SourceStats.YoutubeErrors>0) list.Add("Были ошибки YouTube. Проверьте версию yt-dlp и связь с YouTube.");
        if(hub.Yandex.Token!="" && hub.Yandex.Status=="токен не принят") list.Add("Проверьте подключение Яндекс Музыки.");
        if(lag>150) list.Add("Задержка панели. Включите экономный режим.");
        return list.ToArray();
    }
    private int restarts;
    private long offlineSince;
    private readonly string marker=Path.Combine(Config.Profile,"running.flag");
    private bool interrupted;

    public RuntimeHealth(Hub h) { hub=h; }
    public void Start()
    {
        interrupted=File.Exists(marker);
        try { File.WriteAllText(marker,DateTime.UtcNow.ToString("O")); } catch (Exception e) { hub.Log.Error(e.Message); }
        if (interrupted) hub.Log.Add("system","Предыдущая сессия завершилась неожиданно. Проверяю данные.");
        _=Task.Run(() => {
            hub.Stats.Check();
            if (hub.Stats.Integrity=="ERROR") hub.Log.Error("SQLite quick_check: ошибка проверки базы статистики");
        });
        Supervise("SQLite",FlushLoop);
        Supervise("Monitor",Monitor);
    }

    private async Task FlushLoop()
    {
        while (!Token.IsCancellationRequested)
        {
            await Task.Delay(250,Token);
            hub.Stats.Flush();
        }
    }

    public void Supervise(string name,Func<Task> run)
    {
        hub.Loop.Start(async () => {
            int delay=1;
            while (!Token.IsCancellationRequested)
            {
                var since=Environment.TickCount64;
                try { await run(); }
                catch (OperationCanceledException) when(Token.IsCancellationRequested) { return; }
                catch (Exception e) { hub.Log.Error(name+" · "+e.Message); }
                if (Token.IsCancellationRequested) return;
                restarts++;
                if (Environment.TickCount64-since>60000) delay=1;
                await Task.Delay(delay*1000,Token);
                delay=Math.Min(60,delay*2);
            }
        });
    }

    private async Task Monitor()
    {
        using var proc=Process.GetCurrentProcess();
        double lastCpu=proc.TotalProcessorTime.TotalMilliseconds;
        long last=Environment.TickCount64;
        long housekeeping=last-3600000, backup=last;
        while (!Token.IsCancellationRequested)
        {
            await Task.Delay(3000,Token);
            long now=Environment.TickCount64;
            proc.Refresh();
            double current=proc.TotalProcessorTime.TotalMilliseconds;
            cpu=Math.Round(Math.Clamp((current-lastCpu)*100/Math.Max(1,now-last)/Environment.ProcessorCount,0,100),1);
            lag=Math.Max(0,now-last-3000);
            ram=Math.Round(proc.WorkingSet64/1048576d,1);
            peak=Math.Max(peak,ram);
            UpdateLoad();
            Interval=lag>120 || cpu>35 || systemCpu>80 ? 1000 : lag<40 && cpu<12 && systemCpu<50 ? 250 : 500;
            var count=hub.Log.Errors;
            if(count>lastErrors && hub.Stream.Live && !hub.SafeMode)
                try { hub.Stats.Event(hub.Stream.Key,"technical","Ошибок за интервал",count-lastErrors,""); }
                catch (Exception e) { hub.Log.Add("skip","Хронология: "+e.Message); }
            lastErrors=count;
            (webRam,obsRam)=await Task.Run(()=>(Memory("msedgewebview2"),Memory("obs64")+Memory("obs32")));
            if (hub.SafeMode) { lastCpu=current; last=now; continue; }
            lastCpu=current; last=now;
            if (!hub.Twitch.Streamer.Ready || hub.EventSub.Connected) offlineSince=now;
            else if (offlineSince==0) offlineSince=now;
            else if (now-offlineSince>180000)
            {
                offlineSince=now;
                hub.EventSub.Restart();
                restarts++;
                hub.Log.Add("system","Перезапуск подключения Twitch после трёх минут без связи");
            }
            if (now-housekeeping>=3600000)
            {
                housekeeping=now;
                await Task.Run(Clean);
            }
            if (now-backup>=21600000 && !Backup.Busy && !RestoreBatch.Frozen)
            {
                backup=now;
                await Backup.CreateAsync("automatic");
            }
        }
    }
    private static void Clean()
    {
        try
        {
            foreach (var f in new DirectoryInfo(Config.BackupDir).EnumerateFiles("backup-*.zip.tmp"))
                if (f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-2)) f.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private bool probing;
    internal async Task ProbeSources()
    {
        if(probing) return;
        probing=true;
        try
        {
            await hub.YtDlp.CheckVersion();
            if(hub.Yandex.Token!="")
            {
                try { await hub.Yandex.Check(); }
                catch { if(hub.Yandex.Status!="токен не принят") hub.Yandex.Status="не удалось проверить подключение"; }
            }
        }
        finally { probing=false; }
    }
    public object State() => new {
        doctorHistory=hub.Doctor.History.ToArray(), musicStats=hub.SourceStats.Snapshot(), probing, ytVersion=hub.YtDlp.VersionCheck,
        ymStatus=hub.Yandex.Token==""?"не подключена":hub.Yandex.Status==""?"не проверена":hub.Yandex.Status,
        systemCpu,webRam,obsRam,interval=Interval,advice=Advice(),
        sources=Sources.Select(x=>new {name=x.Key,status=ActionLog.Now-x.Value.at>10?"нет данных":!x.Value.visible?"скрыт":x.Value.active==false?"вне эфира":x.Value.active==true?"виден":"активность неизвестна"}).ToArray(),
        ahead=hub.Music.Ahead,checks=hub.Music.Queue.Take(hub.Music.Ahead).Select(t=>new {title=t.Title,status=hub.Music.Checks.GetValueOrDefault(t.Vid,"ожидание")}).ToArray(),
        reconnect=!hub.SafeMode && hub.Twitch.Streamer.Ready && !hub.EventSub.Connected,
        cpu,ram,peak,lag,restarts,interrupted,db=hub.Stats.Integrity,
        errors=hub.Log.Errors,dropped=hub.Log.Dropped,seconds=(long)(ActionLog.Now-hub.Started),
        twitch=hub.EventSub.Connected,obs=hub.Music.ObsConnected,
        recent=hub.Log.Tail(4,"error").Select(x=>new {x.ts, text=Report.Safe(x.text)}).ToArray()
    };
    public void Cancel()=>stop.Cancel();
    public void Completed() { try { File.Delete(marker); } catch { } }
}
