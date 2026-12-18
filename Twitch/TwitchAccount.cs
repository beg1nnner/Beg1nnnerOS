using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Beg1nnnerOS.Core;

namespace Beg1nnnerOS.Twitch;

/// <summary>Один вход Twitch (стример или отдельный бот).</summary>
public sealed class TwitchAccount
{
    private readonly TwitchClient _tw;
    public readonly JsonStore Store;
    public readonly string Kind;
    private readonly SemaphoreSlim _lock = new(1, 1);
    public string Problem = "";

    public TwitchAccount(TwitchClient tw, JsonStore store, string kind)
    {
        _tw = tw; Store = store; Kind = kind;
    }

    private JsonObject D => Store.Data;
    public bool Ready => D.Str("access_token") != "" && D.Str("user_id") != "";
    public string UserId => D.Str("user_id");
    public string Login => D.Str("login");
    public List<string> Scopes => D.StrList("scopes");
    /// <summary>Вход через встроенное приложение (по коду, без своих ключей).</summary>
    public bool IsPublic => D.Bool("public");
    /// <summary>Client ID, которым выдан токен: запросы к Twitch обязаны идти с ним же.</summary>
    public string ClientId => D.Str("client_id") != "" ? D.Str("client_id") : _tw.ClientId;

    public List<string> MissingScopes()
    {
        var need = Kind == "streamer" ? TwitchClient.StreamerScopes : TwitchClient.BotScopes;
        var have = Scopes;
        // clips:edit (!клип), опросы и прогнозы — отдельные функции — без него программа работает, поэтому не требуем перезахода
        return need.Where(s => !have.Contains(s) && !TwitchClient.OptionalScopes.Contains(s)).ToList();
    }

    public void Logout()
    {
        Store.Data = new JsonObject();
        Store.Save();
    }

    public void SetTokens(JsonNode tok, JsonNode info, bool isPublic = false)
    {
        var scopes = new JsonArray();
        if (info?["scopes"] is JsonArray sc) foreach (var s in sc) scopes.Add(J.AsStr(s));
        Store.Data = new JsonObject
        {
            ["access_token"] = tok.Str("access_token"),
            ["refresh_token"] = tok.Str("refresh_token"),
            ["expires_at"] = ActionLog.Now + tok.Num("expires_in", 3600),
            ["user_id"] = info.Str("user_id"),
            ["login"] = info.Str("login"),
            ["scopes"] = scopes,
            ["client_id"] = info.Str("client_id"),
            ["public"] = isPublic,
        };
        Store.Save();
        Problem = "";
    }

    public async Task<string> Token(bool forceRefresh = false)
    {
        await _lock.WaitAsync();
        try
        {
            if (D.Str("access_token") == "") throw new TwitchException(401, "нет входа в Twitch");
            if (forceRefresh || ActionLog.Now > D.Num("expires_at") - 120)
            {
                var rt = D.Str("refresh_token");
                if (rt == "") throw new TwitchException(401, "требуется повторный вход");
                JsonNode tok;
                try
                {
                    tok = await _tw.OAuthToken(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = rt }, this);
                }
                catch (TwitchException e)
                {
                    Problem = "Требуется повторный вход в Twitch";
                    throw new TwitchException(401, $"не удалось обновить токен ({e.Reason}); войдите заново");
                }
                D["access_token"] = tok.Str("access_token");
                D["refresh_token"] = tok.Str("refresh_token", rt) == "" ? rt : tok.Str("refresh_token", rt);
                D["expires_at"] = ActionLog.Now + tok.Num("expires_in", 3600);
                if (tok["scope"] is JsonArray sc) D["scopes"] = sc.DeepClone();
                Store.Save();
            }
            return D.Str("access_token");
        }
        finally { _lock.Release(); }
    }
}
