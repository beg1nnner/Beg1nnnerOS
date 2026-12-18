using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace Beg1nnnerOS.Core;

internal static class ProfileSecrets
{
    private const string Prefix = "dpapi:v1:";
    private static string[] Paths(string file) => Path.GetFileName(file) switch
    {
        "settings.json" => Array.ConvertAll(Backup.Secrets, x=>x.Sec+"."+x.Key),
        "bot_tokens.json" or "tokens.json" => new[]{"access_token","refresh_token","client_secret"},
        "remote.json" => new[]{"token"},
        _ => Array.Empty<string>()
    };

    internal static bool Transform(string path,JsonNode obj,bool protect)
    {
        bool legacy=false;
        foreach (var key in Paths(path))
        {
            var value=obj.Str(key);
            if (value.Length==0) continue;
            if (protect)
            {
                var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(value),null,DataProtectionScope.CurrentUser);
                obj.Set(key,Prefix+Convert.ToBase64String(bytes));
            }
            else if (value.StartsWith(Prefix,StringComparison.Ordinal))
            {
                var bytes=Convert.FromBase64String(value[Prefix.Length..]);
                obj.Set(key,Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser)));
            }
            else legacy=true;
        }
        return legacy;
    }
    internal static string Encode(string path,JsonObject data)
    {
        if (Paths(path).Length==0) return data.ToJsonString(J.Pretty);
        var copy=data.DeepClone();
        Transform(path,copy,true);
        return copy.ToJsonString(J.Pretty);
    }
    internal static string Portable(string file,string raw)
    {
        var obj=JsonNode.Parse(raw);
        Transform(file,obj,false);
        return obj.ToJsonString(J.Pretty);
    }
}
