using Beg1nnnerOS.Twitch;
using System;
using System.IO;
using NAudio.Wave;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;

namespace Beg1nnnerOS.Features;

/// <summary>
/// «Проверить связь с YouTube»: по шагам находит, где именно рвётся связь, и советует, что делать.
/// 1) DNS — узнаём адрес youtube.com; 2) HTTPS-соединение; 3) yt-dlp получает сведения о видео.
/// </summary>
public static class YouTubeCheck
{
    public sealed record Step(string Name, bool Ok, string Detail, string Advice);

    private const string TestVideo = "https://www.youtube.com/watch?v=jNQXAC9IVRw";

    private const string DnsAdvice="Проверьте настройки DNS и повторите тест.";
    private const string ConnAdvice="Проверьте доступность youtube.com и время на компьютере.";

    public static async Task<object> Run(Hub hub)
    {
        if(hub.Doctor.Busy) throw new UserError("Проверка уже запущена");
        hub.Doctor.Busy=true;
        try { return await Probe(hub); }
        finally { hub.Doctor.Busy=false; }
    }

    static async Task<object> Probe(Hub hub)
    {
        var steps = new List<Step>();
        var sw = Stopwatch.StartNew();

        // 1. DNS
        IPAddress[] ips = Array.Empty<IPAddress>();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            ips = await Dns.GetHostAddressesAsync("www.youtube.com", cts.Token);
            var bad = ips.Where(IsFake).ToList();
            if (ips.Length == 0)
                steps.Add(new Step("Адрес youtube.com (DNS)", false, "адрес не найден", DnsAdvice));
            else if (bad.Count == ips.Length)
                steps.Add(new Step("Адрес youtube.com (DNS)", false, $"провайдер подменяет адрес ({bad[0]})", DnsAdvice));
            else
                steps.Add(new Step("Адрес youtube.com (DNS)", true, string.Join(", ", ips.Take(2).Select(i => i.ToString())), ""));
        }
        catch (Exception e)
        {
            steps.Add(new Step("Адрес youtube.com (DNS)", false, ShortNet(e), DnsAdvice));
        }

        // 2. HTTPS
        if (steps[^1].Ok)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var resp = await hub.Http.GetAsync("https://www.youtube.com/generate_204", cts.Token);
                var code = (int)resp.StatusCode;
                steps.Add(code is 204 or 200
                    ? new Step("Соединение с YouTube (HTTPS)", true, $"ответ за {sw.ElapsedMilliseconds} мс", "")
                    : new Step("Соединение с YouTube (HTTPS)", false, $"YouTube ответил кодом {code}", ConnAdvice));
            }
            catch (Exception e)
            {
                steps.Add(new Step("Соединение с YouTube (HTTPS)", false, ShortNet(e), ConnAdvice));
            }
        }

        var stage="Версия yt-dlp";
        var dir=Path.Combine(Path.GetTempPath(),"bos-doctor-"+Guid.NewGuid().ToString("N"));
        if(steps[^1].Ok)
        try
        {
            await hub.YtDlp.CheckVersion();
            if(hub.YtDlp.VersionCheck.StartsWith("не удалось")) throw new ResolveException("загрузчик не запускается");
            steps.Add(new(stage,true,hub.YtDlp.VersionCheck,""));
            stage="Сведения о видео";
            var track=await hub.YtDlp.ByUrl(TestVideo,"check");
            if(track.Vid!="jNQXAC9IVRw" || track.Duration<1 || track.Duration>60) throw new ResolveException("неожиданное тестовое видео");
            steps.Add(new(stage,true,$"{track.Duration} с",""));
            stage="Выбор аудиоформата";
            if(!await hub.YtDlp.AudioAvailable(TestVideo)) throw new ResolveException("нет аудиоформата");
            steps.Add(new(stage,true,"аудиоформат доступен",""));
            stage="Загрузка аудио";
            var job=hub.YtDlp.Fetch(TestVideo,"check",dir);
            using var cancel=hub.Health.Token.Register(job.Cancel);
            string file;
            try { file=await job.File; }
            finally { await job.Run; }
            steps.Add(new(stage,true,$"{new FileInfo(file).Length/1024} КБ",""));
            stage="Целостность и декодирование";
            var format=await Task.Run(()=>{
                using var reader=new MediaFoundationReader(file);
                var buf=new byte[32768];long bytes=0;int n;
                while((n=reader.Read(buf,0,buf.Length))>0) bytes+=n;
                var sec=(double)bytes/reader.WaveFormat.AverageBytesPerSecond;
                if(bytes==0 || !double.IsFinite(sec) || Math.Abs(sec-track.Duration)>2)
                    throw new ResolveException("длина декодированного файла не совпадает с видео");
                return reader.WaveFormat;
            });
            steps.Add(new(stage,true,"файл прочитан до конца",""));
            stage="Тихий тест вывода Windows";
            await Task.Run(()=>{
                using var stream=new RawSourceWaveStream(new MemoryStream(new byte[format.AverageBytesPerSecond/2]),format);
                using var player=new WaveOutEvent();
                var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception err=null;
                player.PlaybackStopped+=(_,e)=>{err=e.Exception;done.TrySetResult(true);};
                player.Init(stream);
                player.Play();
                if(!done.Task.Wait(5000) || err!=null || stream.Position==0) throw new ResolveException("устройство не воспроизвело тестовый буфер");
            });
            steps.Add(new(stage,true,"устройство по умолчанию приняло 0,5 с тишины",""));
        }
        catch(Exception e)
        {
            var why=e is ResolveException?SourcePolicy.Diagnostic(e.Message,1):"ошибка "+e.GetType().Name;
            steps.Add(new(stage,false,why,"Скопируйте отчёт для разработчика."));
        }
        finally { try { if(Directory.Exists(dir)) Directory.Delete(dir,true); } catch(IOException){} catch(UnauthorizedAccessException){} }
        var ok=steps.All(x=>x.Ok);
        var summary=ok?"Тестовый ролик загружен и декодирован. Доступность других видео и звук в OBS не проверялись.":"Проверка остановилась на этапе «"+steps.Last().Name+"».";
        hub.Doctor.Add("Тест · "+summary);
        hub.Log.Add(ok?"system":"skip",summary);
        var report="Beg1nnnerOS "+Config.Version+" · YouTube Doctor 2.0\n"+string.Join("\n",steps.Select((v,i)=>v.Name+" · "+(v.Ok?"OK":"сбой")+(i<2?"":" · "+(v.Ok?v.Detail:DoctorLog.Classify(v.Detail)))))+"\n"+string.Join("\n",hub.Doctor.History);
        return new { report, ok, summary, steps = steps.Select(s => new { name = s.Name, ok = s.Ok, detail = s.Detail, advice = s.Advice }) };
    }

    /// <summary>Адреса-заглушки, которые подставляют провайдеры при блокировке.</summary>
    private static bool IsFake(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || b[0] == 0;
    }

    private static string ShortNet(Exception e)
    {
        var inner = e;
        while (inner.InnerException != null) inner = inner.InnerException;
        var m = inner.Message;
        if (e is OperationCanceledException || inner is TimeoutException) return "нет ответа (превышено время ожидания)";
        if (inner is SocketException se)
            return se.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "адрес не найден",
                SocketError.ConnectionReset => "соединение сброшено",
                SocketError.ConnectionRefused => "соединение отклонено",
                SocketError.TimedOut => "нет ответа",
                _ => "ошибка сети: " + se.SocketErrorCode,
            };
        if (m.Contains("SSL", StringComparison.OrdinalIgnoreCase) || m.Contains("TLS", StringComparison.OrdinalIgnoreCase) ||
            m.Contains("handshake", StringComparison.OrdinalIgnoreCase))
            return "защищённое соединение оборвано";
        return m.Length > 120 ? m[..120] : m;
    }
}

internal sealed class DoctorLog
{
    internal bool Busy;
    internal readonly Queue<string> History=new();
    private long next;
    internal void Add(string message)
    {
        if(History.Count>=20) History.Dequeue();
        History.Enqueue(DateTime.Now.ToString("HH:mm:ss")+" · "+message);
    }
    internal static string Classify(string error) =>
        error.Contains("сертификат")?"TLS":
        error.Contains("бота")?"проверка YouTube":
        error.Contains("JavaScript")?"JavaScript":
        error.Contains("длина")?"длина файла":
        error.Contains("формат")?"формат":
        error.Contains("устройство")?"вывод Windows":
        error.Contains("403")?"403":error.Contains("ограничил")?"429":
            SourcePolicy.Transient(error)?"сеть или пустой ответ":"прочее";
    internal void Failed(Hub hub,string stage,string error)
    {
        Add(stage+" · "+Classify(error));
        if(hub.S.Bool("music.doctor_share",false))
            hub.Loop.Start(()=>hub.Analytics.SendDoctor(stage));
        if(Busy || Environment.TickCount64<next || stage=="Яндекс")return;
        next=Environment.TickCount64+300000;
        hub.Loop.Start(async ()=>{
            if(Busy)return;
            try
            {
                using var timeout=new CancellationTokenSource(8000);
                using var resp=await hub.Http.GetAsync("https://www.youtube.com/generate_204",timeout.Token);
                Add("Автопроверка HTTPS · "+(int)resp.StatusCode+" · yt-dlp "+(hub.YtDlp.Ready?"найден":"недоступен"));
            }
            catch { Add("Автопроверка · нет ответа HTTPS"); }

        });
    }
}
