using Beg1nnnerOS.Twitch;
using System;
using System.Collections.Generic;
using System.IO;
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
        origin,enabled=state?.Enabled==true,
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

    public async Task Run()
    {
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
            await Task.Delay(5000,hub.Health.Token);
        }
    }
}
