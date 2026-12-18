using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Beg1nnnerOS.Core;

internal sealed class RestoreBatch : IDisposable
{
    internal static bool Frozen;
    internal static bool Protected(string path) => Path.GetFileName(path) is
        "commands.json" or "settings.json" or "timers.json" or "alerts.json" or "tokens.json" or "bot_tokens.json";
    private readonly string dir = Directory.CreateDirectory(Path.Combine(Config.Profile,".stage-"+Guid.NewGuid().ToString("N"))).FullName;
    private readonly Dictionary<string,string> files = new(StringComparer.OrdinalIgnoreCase);
    private bool keep;

    private string Stage(string path)
    {
        var temp = Path.Combine(dir, Guid.NewGuid().ToString("N"));
        if (!files.TryAdd(path,temp)) throw new InvalidDataException("Повтор файла в архиве");
        return temp;
    }

    public void Json(string file,string text)
    {
        if (!Protected(file) || JsonNode.Parse(text) is not JsonObject obj)
            throw new InvalidDataException(file);
        if (file == "settings.json")
        {
            foreach (var kv in Config.DefaultSettings())
                if (kv.Value is JsonObject && obj.ContainsKey(kv.Key) && obj[kv.Key] is not JsonObject)
                    throw new InvalidDataException(kv.Key);
        }
        string list = file switch { "commands.json"=>"custom", "alerts.json"=>"items", "timers.json"=>"repeating", _=>null };
        if (list != null && obj.ContainsKey(list))
        {
            if (obj[list] is not JsonArray arr) throw new InvalidDataException(file);
            foreach (var item in arr) if (item is not JsonObject) throw new InvalidDataException(file);
        }
        if (file == "commands.json" && obj.ContainsKey("standard") && obj["standard"] is not JsonObject)
            throw new InvalidDataException(file);
        File.WriteAllText(Stage(Path.Combine(Config.Profile,file)),ProfileSecrets.Encode(file,obj));
    }

    public void Media(ZipArchiveEntry entry)
    {
        if (entry.FullName != "media/" + entry.Name || entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            entry.Name is "." or "..") throw new InvalidDataException();
        entry.ExtractToFile(Stage(Path.Combine(Config.MediaDir,entry.Name)));
    }

    public void Apply()
    {
        if (Frozen || !files.ContainsKey(Path.Combine(Config.Profile,"settings.json"))) throw new InvalidDataException();
        var undo = new Stack<(string path,string backup)>();
        try
        {
            foreach (var (path,temp) in files)
            {
                var old = File.Exists(path) ? temp+".old" : null;
                if (old != null) File.Replace(temp,path,old);
                else File.Move(temp,path);
                undo.Push((path,old));
            }
            Frozen = true;
        }
        catch
        {
            while (undo.TryPop(out var x))
                try { if (x.backup == null) File.Delete(x.path); else File.Move(x.backup,x.path,true); }
                catch { keep=true; }
            if (keep) throw new IOException("Нужен ручной откат из " + dir);
            throw;
        }
    }

    public void Dispose() { if (!keep) try { Directory.Delete(dir,true); } catch { } }
}
