using Beg1nnnerOS.Twitch;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Beg1nnnerOS.Core;

public sealed class Telemetry
{
    private readonly Hub hub;
    private readonly string origin;
    private readonly string file=Path.Combine(Config.Profile,"analytics-consent.json");
    private sealed record Consent(string Origin,Guid Id,bool Enabled,string Channel,PlayCounts Plays=null,string ListedId="",CommunityCounts Community=null);
    private static int Today=>(int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds()/86400);
    private const string DefaultOrigin="https://stats.beg1nnner.ru";
    private Consent state;
    private readonly HttpClient client=new(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false })
        {Timeout=TimeSpan.FromSeconds(8)};
    private readonly HashSet<string> modules=new();
    private readonly SemaphoreSlim sending=new(1,1);
    private int errors;
    private long next;
    private string status="Отключено";

    public Telemetry(Hub owner)
    {
        hub=owner;
        try {
            var path=Path.Combine(AppContext.BaseDirectory,"analytics-endpoint.txt");
            var url=File.Exists(path)?File.ReadAllText(path).Trim():DefaultOrigin;
            if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                uri.UserInfo!="" || uri.PathAndQuery!="/" || uri.Fragment!="") return;
            origin=uri.GetLeftPart(UriPartial.Authority);
            if(!File.Exists(file))return;
            var saved=JsonSerializer.Deserialize<Consent>(File.ReadAllText(file));
            if(saved?.Origin==origin && saved.Id!=Guid.Empty) state=saved;
        } catch { state=null; }
    }

    internal string Endpoint => origin;
    internal async Task<string> SendSupport(object data)
    {
        using var response=await AnalyticsHttp.Post(client,origin+"/v1/support",data,hub.Health.Token);
        response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(hub.Health.Token));
        return Guid.Parse(doc.RootElement.GetProperty("ticket").GetString()).ToString("N")[..10];
    }

    private string CurrentChannel=>hub.Twitch.Streamer.Ready?hub.Twitch.Streamer.UserId:"";
    private string CurrentLogin=>CurrentChannel==""?"":hub.Twitch.Streamer.Login?.ToLowerInvariant()??"";
    private string lastListing="";
    private string PublicLogin(Consent s)=>s?.Enabled==true && s.ListedId!="" &&
        s.ListedId==CurrentChannel && hub.Stream.Live ? CurrentLogin : "";
    public object Info()=>new {
        login=CurrentLogin,listed=CurrentChannel!="" && state?.ListedId==CurrentChannel,
        passportStatus=PassportStatus,origin,enabled=state?.Enabled==true,
        channel=CurrentChannel!="" && state?.Channel==CurrentChannel,
        community=state?.Community!=null,tracks=state?.Plays!=null,ready=CurrentChannel!="",status,pending=state?.Enabled==false
    };

    private void Save(Consent updated)
    {
        File.WriteAllText(file+".tmp",JsonSerializer.Serialize(updated));
        File.Move(file+".tmp",file,true);
    }

    internal void TrackStarted()
    {
        if(hub.SafeMode || state?.Enabled!=true || state.Plays==null)return;
        try {
            state.Plays.Record(Today);
            Save(state);
        } catch { hub.Log.Add("skip","Не удалось сохранить счётчик воспроизведений"); }
    }

    private bool dirty;
    internal void Count(Metric metric)
    {
        if(hub.SafeMode || state?.Enabled!=true || state.Community==null)return;
        state.Community.Record(Today,metric);
        dirty=true;
    }

    public async Task Set(bool enabled,bool channel,string listing="",bool community=false)
    {
        if(origin==null || hub.SafeMode) throw new UserError("Нет адреса аналитики или включён безопасный режим");
        if(enabled && listing!="" && (CurrentLogin=="" || CurrentLogin!=listing))
            throw new UserError("Канал изменился. Обновите настройки и подтвердите канал ещё раз");
        if(enabled && channel && CurrentChannel=="") throw new UserError("Сначала подключите Twitch");
        if(enabled && state?.Enabled==false)throw new UserError("Дождитесь удаления предыдущих данных");
        var updated=new Consent(origin,state?.Id??Guid.NewGuid(),enabled,enabled&&channel?CurrentChannel:"",
            enabled ? state?.Plays??new PlayCounts() : null,enabled && listing!=""?CurrentChannel:"",
            enabled && community?state?.Community??new CommunityCounts():null);
        Save(updated);
        state=updated;
        modules.Clear();
        errors=hub.Log.Errors;
        await Send();
    }

    private readonly Guid doctorSession=Guid.NewGuid();
    internal async Task SendDoctor(string stage)
    {
        if(!hub.S.Bool("music.doctor_share",false) || hub.SafeMode)return;
        try {
            using var result=await AnalyticsHttp.Post(client,DefaultOrigin+"/v1/doctor",
                new {session=doctorSession,stage,version=Config.Version},hub.Health.Token);
            if(!result.IsSuccessStatusCode)hub.Doctor.Add("Статистика · HTTP "+(int)result.StatusCode);
        } catch { hub.Doctor.Add("Статистика · сервер недоступен"); }
    }

    private async Task Send()
    {
        await sending.WaitAsync(hub.Health.Token);
        try {
            var s=state;
            if(s==null)return;
            next=Environment.TickCount64+300000;
            status="Подключение…";
            try {
                object body=s.Enabled ? new {
                    installation_id=s.Id,version=Config.Version,stream_live=hub.Stream.Live,
                    uptime_minutes=Math.Clamp((int)((ActionLog.Now-hub.Started)/60),0,5256000),
                    modules=new List<string>(modules),
                    twitch_id=s.Channel!="" && s.Channel==CurrentChannel?s.Channel:null,
                    errors=hub.Log.Errors>errors
                } : new { installation_id=s.Id };
                lastListing=PublicLogin(s);
                if(lastListing!=""){
                    var payload=JsonSerializer.SerializeToNode(body).AsObject();
                    payload["public_login"]=lastListing;
                    body=payload;
                }
                var before=hub.Log.Errors;
                modules.Clear();
                using var result=await AnalyticsHttp.Post(client,origin+(s.Enabled?"/v1/heartbeat":"/v1/forget"),body,hub.Health.Token);
                if(!ReferenceEquals(state,s))return;
                if(result.StatusCode==System.Net.HttpStatusCode.UnprocessableEntity && lastListing!=""){
                    var payload=(System.Text.Json.Nodes.JsonObject)body;
                    payload.Remove("public_login");
                    using var fallback=await AnalyticsHttp.Post(client,origin+"/v1/heartbeat",payload,hub.Health.Token);
                    if(!ReferenceEquals(state,s))return;
                    status=fallback.IsSuccessStatusCode?"Сервер принял статистику без ссылки. Обновите Analytics.":"Ошибка отправки";
                    return;
                }
                if(result.StatusCode!=System.Net.HttpStatusCode.NoContent) throw new HttpRequestException(null,null,result.StatusCode);
                if(!s.Enabled) {
                    File.Delete(file);state=null;status="Отключено, записи удалены";
                } else {
                    errors=before;
                    if(s.Plays!=null){
                        foreach(var entry in s.Plays.Pending(Today)){
                            if(!ReferenceEquals(state,s))return;
                            using var reply=await AnalyticsHttp.Post(client,origin+"/v1/plays",
                                new {installation_id=s.Id,day=entry.Key,count=entry.Value},hub.Health.Token);
                            if(!ReferenceEquals(state,s))return;
                            if(reply.StatusCode!=System.Net.HttpStatusCode.NoContent){
                                status=$"Основная статистика отправлена. Счётчик треков · HTTP {(int)reply.StatusCode}";
                                return;
                            }
                            s.Plays.Acknowledge(entry.Key,entry.Value);
                        }
                    }
                    if(s.Community!=null){
                        foreach(var entry in s.Community.Pending(Today)){
                            var v=entry.Value;
                            using var response=await AnalyticsHttp.Post(client,origin+"/v1/usage",new {
                                installation_id=s.Id,day=entry.Key,messages=v.Messages,commands=v.Commands,passports=v.Passports
                            },hub.Health.Token);
                            if(!ReferenceEquals(state,s))return;
                            if(response.StatusCode!=System.Net.HttpStatusCode.NoContent){
                                status=$"Основная статистика отправлена. Дополнительные счётчики · HTTP {(int)response.StatusCode}";
                                return;
                            }
                            s.Community.Accept(entry.Key,v);
                        }
                    }
                    status="Отправлено в "+DateTime.Now.ToString("HH:mm");
                }
            } catch (Exception e) {
                if(!ReferenceEquals(state,s))return;
                status=(s.Enabled?"":"Удаление ожидает связи · ")+AnalyticsHttp.Describe(e);
                hub.Log.Add("skip","Analytics · "+status);
            }
        } finally {sending.Release();}
    }

    private string passportState="";
    private string passportLogin="";
    public string PassportStatus => CurrentLogin=="" ? "Подключите Twitch" :
        !hub.S.Bool("ui.passport_web",true) ? "Выдача выключена" :
        passportLogin==CurrentLogin ? passportState : "Ожидает подключения";

    private string KeyFile(string channel) => Path.Combine(Config.Profile,"passport-"+channel+".bin");
    private readonly SemaphoreSlim linking=new(1,1);

    public async Task<string> StartPassportLink()
    {
        if (!await linking.WaitAsync(0)) throw new UserError("Подключение уже запущено");
        try {
            var channel=CurrentLogin;
            if (channel=="" || hub.SafeMode || !hub.S.Bool("ui.passport_web",true))
                throw new UserError("Подключите Twitch и включите выдачу паспортов в обычном режиме");
            var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            using var request=new HttpRequestMessage(HttpMethod.Post,DefaultOrigin+"/passport/link");
            request.Headers.Add("X-BOS","1");
            request.Headers.Add("X-Passport-Key",key);
            request.Content=new StringContent(JsonSerializer.Serialize(new {channel}),System.Text.Encoding.UTF8,"application/json");
            using var response=await client.SendAsync(request,hub.Health.Token);
            response.EnsureSuccessStatusCode();
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(hub.Health.Token));
            var ticket=json.RootElement.GetProperty("ticket").GetString();
            if (channel!=CurrentLogin || !System.Text.RegularExpressions.Regex.IsMatch(ticket,"^[a-f0-9]{48}$"))
                throw new UserError("Запустите подключение заново");
            var file=KeyFile(channel)+".pending";
            File.WriteAllBytes(file+".tmp",ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(key),null,DataProtectionScope.CurrentUser));
            File.Move(file+".tmp",file,true);
            passportLogin=channel;
            passportState="Сверьте код "+ticket[..8].ToUpperInvariant()+" в браузере · 5 минут";
            Desktop.Shell.OpenUrl(DefaultOrigin+"/passport#"+ticket);
            return passportState;
        } finally { linking.Release(); }
    }

    private async Task ExchangePassports()
    {
        if (hub.SafeMode || !hub.S.Bool("ui.passport_web", true) || CurrentLogin=="") return;
        var channel=CurrentLogin;
        var file=KeyFile(channel);
        var pending=file+".pending";
        if (!await linking.WaitAsync(0)) return;
        try {
            if (File.Exists(pending)) {
                if (File.GetLastWriteTimeUtc(pending)>DateTime.UtcNow.AddMinutes(-6)) {
                    if (await TryPassportKey(channel,ReadProtectedKey(pending))) {
                        File.Move(pending,file,true);
                        passportLogin=channel;
                        passportState="Подключено · @"+channel;
                        return;
                    }
                } else {
                    File.Delete(pending);
                    passportState="Время истекло. Подключите паспорта повторно";
                }
            }
            string key;
            if (File.Exists(file)) key=ReadProtectedKey(file);
            else {
                var old=Path.Combine(AppContext.BaseDirectory,"passport-channel.json");
                if (!File.Exists(old)) return;
                using var config=JsonDocument.Parse(File.ReadAllText(old));
                if (config.RootElement.GetProperty("channel").GetString()!=channel) return;
                key=config.RootElement.GetProperty("key").GetString();
            }
            var ok=await TryPassportKey(channel,key);
            if (!File.Exists(pending)) {
                passportLogin=channel;
                passportState=ok?"Подключено · @"+channel:"Повторите подключение";
            }
        } finally { linking.Release(); }
    }

    private static string ReadProtectedKey(string file) =>
        System.Text.Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));

    private async Task<bool> TryPassportKey(string channel,string key)
    {
        object payload=new {channel};
        for (int i=0;i<5;i++) {
            if (CurrentLogin!=channel || !hub.S.Bool("ui.passport_web",true)) return false;
            using var request=new HttpRequestMessage(HttpMethod.Post,"https://stats.beg1nnner.ru/passport/exchange");
            request.Headers.Add("X-BOS","1");
            request.Headers.Add("X-Passport-Key",key);
            request.Content=new StringContent(JsonSerializer.Serialize(payload),System.Text.Encoding.UTF8,"application/json");
            using var result=await client.SendAsync(request,hub.Health.Token);
            if (result.StatusCode==System.Net.HttpStatusCode.Forbidden) return false;
            result.EnsureSuccessStatusCode();
            using var json=JsonDocument.Parse(await result.Content.ReadAsStringAsync(hub.Health.Token));
            if (!json.RootElement.TryGetProperty("login",out var login)) return true;
            var p=await hub.ViewerPassport(login.GetString());
            payload=new {channel,owner=json.RootElement.GetProperty("owner").GetString(),
                card=p==null?null:new {channel,p.login,p.messages,p.streams,p.orders,p.points,p.created,p.followed,p.first,p.last,artist=p.artist.Length>120?p.artist[..120]:p.artist}};
        }
        return true;
    }

    public async Task Run()
    {
        long nextExchange=0;
        errors=hub.Log.Errors;
        while(!hub.Health.Token.IsCancellationRequested) {
            if(dirty && state!=null) {
                try { Save(state); dirty=false; }
                catch { status="Не удалось сохранить счётчики"; }
            }
            if(state?.Enabled==true) {
                if(hub.Music.Current!=null && !hub.Music.Loading)modules.Add("music");
                if(hub.Music.ObsConnected)modules.Add("obs");
                if(hub.Alerts.Current!=null)modules.Add("alerts");
                if(hub.CardActive)modules.Add("passport");
                if(hub.Captions.Running)modules.Add("captions");
                if(hub.EventSub.Connected)modules.Add("twitch");
            }
            if(state!=null && (Environment.TickCount64>=next || lastListing!=PublicLogin(state))) await Send();
            if (Environment.TickCount64>=nextExchange) {
                nextExchange=Environment.TickCount64+15000;
                try { await ExchangePassports(); } catch (Exception) { nextExchange=Environment.TickCount64+60000; }
            }
            await Task.Delay(5000,hub.Health.Token);
        }
    }
}
