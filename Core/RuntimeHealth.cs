using System;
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
    public object State() => new {
        cpu,ram,peak,lag,restarts,interrupted,db=hub.Stats.Integrity,
        errors=hub.Log.Errors,dropped=hub.Log.Dropped,seconds=(long)(ActionLog.Now-hub.Started),
        twitch=hub.EventSub.Connected,obs=hub.Music.ObsConnected,
        recent=hub.Log.Tail(4,"error").Select(x=>new {x.ts, text=Report.Safe(x.text)}).ToArray()
    };
    public void Cancel()=>stop.Cancel();
    public void Completed() { try { File.Delete(marker); } catch { } }
}
