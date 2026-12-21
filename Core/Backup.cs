using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Beg1nnnerOS.Twitch;

namespace Beg1nnnerOS.Core;

/// <summary>Резервные копии конфигурации (без токенов, истории и секретов) — раздел 16.</summary>
public static class Backup
{
    private static readonly string[] ConfigFiles = { "settings.json", "commands.json", "timers.json", "alerts.json" };
    internal static readonly (string Sec, string Key)[] Secrets =
        { ("twitch", "client_secret"), ("yandex", "token"), ("donationalerts", "token"), ("donationalerts", "client_secret"),
          ("donationalerts", "refresh_token"), ("announce", "tg_token"), ("announce", "dc_webhook"), ("tools", "translate.api_key"), ("pro", "cloud.password") };

    internal static void ClearSecrets(JsonNode settings)
    {
        foreach (var (sec, key) in Secrets)
            if (settings?[sec] is JsonObject o && o.At(key) != null) o.Set(key, "");
    }

    internal static bool Busy;
    internal static Dictionary<string,string> Snapshot(IEnumerable<string> names)
    {
        var snapshot = new Dictionary<string,string>();
        foreach (var name in names)
        {
            var path = Path.Combine(Config.Profile,name);
            if (File.Exists(path)) snapshot[name] = File.ReadAllText(path);
        }
        return snapshot;
    }

    public static async Task<string> CreateAsync(string reason="manual")
    {
        if (Busy || RestoreBatch.Frozen) throw new UserError("Копирование уже выполняется или нужен перезапуск");
        Busy = true;
        try
        {
            var snapshot = Snapshot(ConfigFiles);
            if (reason=="migration")
                foreach(var name in snapshot.Keys.ToArray())
                {
                    bool Valid(string json) {
                        try { return JsonNode.Parse(json) is JsonObject; }
                        catch(System.Text.Json.JsonException) { return false; }
                    }
                    if(Valid(snapshot[name])) continue;
                    var previous=Path.Combine(Config.Profile,name+".previous");
                    if(File.Exists(previous) && Valid(File.ReadAllText(previous))) snapshot[name]=File.ReadAllText(previous);
                    else snapshot.Remove(name); // JsonStore сохраняет повреждённый файл отдельно
                }
            return await Task.Run(()=>Pack(reason,snapshot));
        }
        finally { Busy = false; }
    }

    internal static async Task RestoreAsync(string reason,Action<RestoreBatch> prepare,Func<bool> canApply)
    {
        if (Busy || RestoreBatch.Frozen) throw new UserError("Копирование уже выполняется или нужен перезапуск");
        Busy = true;
        try
        {
            using var batch = new RestoreBatch();
            var snapshot = Snapshot(ConfigFiles);
            var watched = ConfigFiles.Concat(new[]{"tokens.json","bot_tokens.json"}).ToArray();
            var initial = Snapshot(watched);
            await Task.Run(() => { prepare(batch); Pack(reason,snapshot); });
            var current = Snapshot(watched);
            if (!canApply() || current.Count != initial.Count || !current.All(kv=>initial.TryGetValue(kv.Key,out var value) && kv.Value == value))
                throw new UserError("Профиль изменился во время восстановления. Повторите операцию.");
            batch.Apply();
        }
        finally { Busy = false; }
    }

    private static string Pack(string reason,Dictionary<string,string> snapshot)
    {
        var name = $"backup-{DateTime.Now:yyyyMMdd-HHmmss}-{reason}-{Guid.NewGuid():N}.zip";
        var used = new HashSet<string>();
        var dest = Path.Combine(Config.BackupDir,name);
        try
        {
            using (var zip = ZipFile.Open(dest+".tmp", ZipArchiveMode.Create))
            {
                foreach (var (f,text) in snapshot)
                {
                    var data = JsonNode.Parse(text);
                    if (f == "settings.json") ClearSecrets(data);
                    if (f == "alerts.json")
                        foreach (var a in data?["items"] as JsonArray ?? new JsonArray())
                            foreach (var media in new[] {a.Str("media"),a.Str("sound")})
                                if (media != "") used.Add(media);
                    using var writer = new StreamWriter(zip.CreateEntry(f).Open());
                    writer.Write(data.ToJsonString(J.Pretty));
                }
                foreach (var m in used)
                {
                    var p = Path.Combine(Config.MediaDir, m);
                    if (File.Exists(p)) zip.CreateEntryFromFile(p, "media/" + m);
                }
            }
            File.Move(dest+".tmp",dest);
            // Only rotate automatically generated checkpoints.
            try
            {
                var auto = new DirectoryInfo(Config.BackupDir).GetFiles("backup-*.zip")
                    .Where(x=>x.Name.Contains("-before-") || x.Name.Contains("-automatic-"))
                    .OrderByDescending(x=>x.LastWriteTimeUtc);
                foreach (var old in auto.Skip(10)) old.Delete();
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return name;
        }
        finally { if (File.Exists(dest+".tmp")) File.Delete(dest+".tmp"); }
    }

    public static List<object> List() =>
        new DirectoryInfo(Config.BackupDir).GetFiles("*.zip").OrderByDescending(f => f.Name)
            .Select(f => (object)new { name = f.Name, size = f.Length, ts = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeSeconds() })
            .ToList();

    public static Task Restore(string name,Func<bool> canApply)
    {
        var path = Path.Combine(Config.BackupDir, Path.GetFileName(name));
        if (!File.Exists(path)) throw new UserError("Копия не найдена");
        return RestoreAsync("before-restore",batch =>
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var e in zip.Entries)
            {
                if (ConfigFiles.Contains(e.FullName))
                {
                    using var r = new StreamReader(e.Open());
                    var text = r.ReadToEnd();
                    if (e.FullName == "settings.json")
                    {
                        // Секреты текущего профиля сохраняются
                        var data = JsonNode.Parse(text);
                        {
                            var local = Path.Combine(Config.Profile, "settings.json");
                            var cur = File.Exists(local) ? JsonNode.Parse(ProfileSecrets.Portable(local,File.ReadAllText(local))) : new JsonObject();
                            foreach (var (sec, key) in Secrets)
                                if (data?[sec] is JsonObject || cur?[sec]?.At(key) != null) data.Set(sec+"."+key, J.AsStr(cur?[sec]?.At(key)));
                        }
                        text = data.ToJsonString(J.Pretty);
                    }
                    batch.Json(e.FullName, text);
                }
                else if (e.FullName.StartsWith("media/") && e.Name != "" && !e.FullName[6..].Contains('/'))
                    batch.Media(e);
            }
        },canApply);
    }
}
