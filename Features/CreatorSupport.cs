using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;
using Beg1nnnerOS.Twitch;

namespace Beg1nnnerOS.Features;

public sealed class CreatorSupport
{
    private readonly Hub hub;
    private readonly SupportGate gate=new();
    private readonly string file=Path.Combine(Config.Profile,"creator-support.txt");
    private static long Now=>Environment.TickCount64;
    private string Channel=>hub.Twitch.BroadcasterId;
    private bool enabled,confirming;
    private int revision;
    public Func<string,Task<bool>> Confirm=message=>Task.FromResult(false);
    public CreatorSupport(Hub h) {hub=h;}
    public const string Notice="Автор Beg1nnner (Twitch ID 160084618) может запросить версию и общий статус модулей. Ответы видны всем в чате. Подробные данные требуют вашего временного разрешения. Отчёт отправляется только после отдельного подтверждения. Настройки → Производительность → Поддержка создателя.";
    public void Initialize(Func<bool> first)
    {
        if(hub.SafeMode)return;
        if(!File.Exists(file)) Save(first());
        else enabled=File.ReadAllText(file).Trim()=="on";
    }
    private void Audit(string text)=>hub.Log.Add("support",text);
    private void Save(bool on)
    {
        File.WriteAllText(file+".tmp",on?"on":"off");
        File.Move(file+".tmp",file,true);
        enabled=on;
        Reset();
        Audit(on?"Базовая поддержка включена":"Поддержка отключена");
    }
    public void Reset()
    {
        if(gate.Channel!="")Audit("Сеанс поддержки закрыт");
        revision++;
        gate.Clear();
    }
    private void Expire()
    {
        if(gate.Channel!=""&&!gate.Active(Channel,Now)&&!gate.Requested(Channel,Now))Reset();
    }
    public object State()
    {
        Expire();
        return new { enabled,request=gate.Requested(Channel,Now),report=gate.Report(Channel,Now),
            seconds=gate.Seconds(Now),endpoint=hub.Analytics.Endpoint,
            journal=hub.Log.Tail(12,"support").Select(x=>new{x.ts,x.text}).ToArray() };
    }
    private string Status()=> $"Twitch {(hub.EventSub.Connected?"●":"○")} · OBS-плеер {(hub.Music.ObsConnected?"●":"○")} · музыка {(hub.Music.Current!=null?"активна":"ожидание")}";
    private object Snapshot()=>new {
        version=Config.Version, errors=hub.Log.Errors, cpu=hub.Health.CpuPercent, ram_mb=hub.Health.MemoryMb,
        twitch=hub.EventSub.Connected, obs=hub.Music.ObsConnected, music=hub.Music.Current!=null,
        db_error=hub.Stats.Integrity=="ERROR",lag_ms=hub.Health.DelayMs
    };
    public async Task Control(string action)
    {
        Expire();
        if(action=="off"){Save(false);return;}
        if(action=="revoke"){Reset();return;}
        if(confirming||hub.SafeMode)throw new UserError("Действие недоступно");
        var channel=Channel;
        int original=revision;
        confirming=true;
        try {
            if(action=="on"){
                if(!enabled && await Confirm(Notice+"\n\nРазрешить базовые команды?") && original==revision)Save(true);
                return;
            }
            if(!enabled||channel=="")throw new UserError("Поддержка недоступна");
            if(action=="grant"&&gate.Requested(channel,Now)){
                if(!await Confirm("На 30 минут разрешить Beg1nnner запросы !bos errors, performance и doctor? Ответы с категориями ошибок, CPU, памятью и результатами проверки будут опубликованы в чате Twitch. Для отчёта потребуется отдельное согласие.")){
                    if(original==revision)Reset();
                    return;
                }
                if(original!=revision||channel!=Channel||!gate.Grant(channel,Now))throw new UserError("Запрос истёк");
                Audit("Расширенный доступ разрешён на 30 минут");
                return;
            }
            if(action=="report"&&gate.Report(channel,Now)){
                var endpoint=hub.Analytics.Endpoint??throw new UserError("Нет analytics-endpoint.txt с адресом сервера");
                var data=Snapshot();
                if(!await Confirm($"Отправить один отчёт на {endpoint}/v1/support? В панели до 7 дней. Очистка базы каждый час. Сервер увидит сетевой IP.\n\n{J.Serialize(data)}")){
                    if(original==revision)gate.Consume(channel,Now);
                    Audit("Отчёт отклонён");
                    return;
                }
                if(original!=revision||channel!=Channel||!gate.Consume(channel,Now))throw new UserError("Запрос истёк");
                Audit("Подтверждена разовая отправка");
                try{
                    var id=await hub.Analytics.SendSupport(data);
                    Audit("Отчёт отправлен · "+id);
                }catch{Audit("Ошибка отправки отчёта");throw new UserError("Сервер не подтвердил отчёт");}
                return;
            }
            throw new UserError("Запрос недоступен или истёк");
        } finally {confirming=false;}
    }

    public async Task<bool> Handle(JsonNode ev,string text)
    {
        if(string.IsNullOrWhiteSpace(text)||!text.TrimStart().StartsWith("!bos",StringComparison.OrdinalIgnoreCase))return false;
        var words=text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        if(words.Length==0||!words[0].Equals("!bos",StringComparison.OrdinalIgnoreCase))return false;
        var channel=Channel;
        if(!SupportGate.IsCreator(ev.Str("chatter_user_id"),ev.Str("broadcaster_user_id"),ev.Str("source_broadcaster_user_id"),channel)){
            Audit("Отклонён запрос !bos без прав");
            return true;
        }
        if(!enabled||hub.SafeMode){Audit("Команды отключены");return true;}
        Expire();
        var key=words.Length==1?"help":words.Length==2?words[1].ToLowerInvariant():"";
        var decision=gate.Check(key,channel,Now);
        if(decision=="ok" && (key=="support"||key=="report"))revision++;
        if(decision=="unknown"){Audit("Неизвестная команда !bos");return true;}
        Audit("!bos "+(SupportGate.Basic(key)||SupportGate.Extended(key)?key:"?")+" · "+decision);
        if(decision=="limit")return true;
        var reply=decision=="denied"?"Нужно временное разрешение стримера. Запросите !bos support.":key switch {
            "version"=>"Версия "+Config.Version,
            "status"=>Status(),
            "help"=>"!bos version, status, help, support · с разрешением: errors, performance, doctor, report",
            "support"=>gate.Active(channel,Now)?"Поддержка уже активна":"Запрос на 2 минуты · Настройки → Производительность → Поддержка создателя",
            "errors"=>hub.Health.ErrorSummary(),
            "performance"=>$"CPU {hub.Health.CpuPercent}% · RAM {hub.Health.MemoryMb} МиБ · задержка {hub.Health.DelayMs} мс",
            "doctor"=>hub.Health.DoctorSummary(),
            "report"=>"Ожидается отдельное подтверждение отчёта в программе",
            _=>""
        };
        int original=revision;
        bool Valid()=>enabled&&channel==Channel&&original==revision&&
            (decision=="denied"||SupportGate.Basic(key)||gate.Active(channel,Now));
        if(Valid()){
            var sent=await hub.Twitch.SendChat("Beg1nnnerOS · "+reply,guard:Valid);
            if(!sent)Audit("Ответ не отправлен");
        }
        return true;
    }
}
