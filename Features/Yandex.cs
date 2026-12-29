using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Beg1nnnerOS.Core;

namespace Beg1nnnerOS.Features;

public sealed class YandexException : Exception
{
    public YandexException(string message) : base(message) { }
}

public sealed record YandexTrack(string Id, string Title, int Duration, string Url, bool Available, string Artists = "", string Cover = "", string Variant = "");

/// <summary>Яндекс Музыка: поиск и прямые ссылки на аудио через API api.music.yandex.net.</summary>
public sealed class YandexMusic
{
    public static readonly Regex TrackRe = new(@"^https?://music\.yandex\.(?:ru|com|by|kz|uz)/(?:album/\d+/)?track/(\d+)", RegexOptions.IgnoreCase);
    private const string Api = "https://api.music.yandex.net";
    private const string SignSalt = "XGRlBW9FXlekgbPrRHuSiA";

    private readonly Hub _hub;
    public string Status = "";

    public YandexMusic(Hub hub) { _hub = hub; }

    public string Token => _hub.S.Str("yandex.token").Trim();

    private async Task<JsonNode> Request(HttpMethod method, string path, HttpContent content = null)
    {
        try { return await RequestOnce(method,path,content); }
        catch { _hub.SourceStats.YandexErrors++; throw; }
    }

    private async Task<JsonNode> RequestOnce(HttpMethod method, string path, HttpContent content)
    {
        if (Token == "") throw new YandexException("не указан токен Яндекс Музыки");
        using var req = new HttpRequestMessage(method, Api + path) { Content = content };
        req.Headers.TryAddWithoutValidation("Authorization", "OAuth " + Token);
        req.Headers.TryAddWithoutValidation("X-Yandex-Music-Client", "YandexMusicAndroid/24023621");
        using var resp = await _hub.Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
        {
            Status = "токен не принят";
            throw new YandexException("токен не принят (проверьте или обновите его)");
        }
        if (!resp.IsSuccessStatusCode)
            throw new YandexException($"ошибка {(int)resp.StatusCode}");
        Status = "подключено";
        return J.ParseLoose(text)?["result"];
    }

    /// <summary>coverUri Яндекса выглядит как «avatars.yandex.net/get-music-content/…/%%» — подставляем размер.</summary>
    private static string CoverUrl(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return "";
        uri = uri.Replace("%%", "400x400").Replace("%25%25", "400x400");
        return uri.StartsWith("http") ? uri : "https://" + uri.TrimStart('/');
    }

    private static string Field(JsonNode node, params string[] names)
    {
        foreach (var name in names)
        {
            var value = node?.AsObject()?.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
            var text = J.AsStr(value);
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        return "";
    }

    private static YandexTrack Info(JsonNode t)
    {
        var artists = string.Join(", ", (t["artists"] as JsonArray ?? new JsonArray()).Select(a => a.Str("name")).Where(n => n != ""));
        var title = artists != "" ? $"{artists} — {t.Str("title")}" : t.Str("title");
        var id = t.Str("id");

        // В ответах API обложка часто отсутствует в объекте трека и находится в albums[0].coverUri.
        var album = (t["albums"] as JsonArray)?.FirstOrDefault();
        var cover = Field(t, "coverUri", "cover_uri", "ogImage", "og_image");
        if (cover == "") cover = Field(album, "coverUri", "cover_uri", "ogImage", "og_image");
        if (cover == "") cover = Field(album?["cover"], "uri", "itemsUri", "items_uri");
        if (cover == "") cover = Field(t["cover"], "uri", "itemsUri", "items_uri");
        if (cover == "") cover = Field(album, "ogImage", "og_image", "image");

        return new YandexTrack(id, title, (int)(t.Num("durationMs") / 1000), $"https://music.yandex.ru/track/{id}",
            t.Bool("available", true), artists, CoverUrl(cover), t.Str("version"));
    }

    public async Task<YandexTrack> Track(string id)
    {
        var res = await Request(HttpMethod.Post, "/tracks",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["track-ids"] = id, ["with-positions"] = "False" }));
        var first = (res as JsonArray)?.FirstOrDefault();
        if (first == null) throw new YandexException("трек не найден");
        return Info(first);
    }

    /// <summary>
    /// Загружает публичный плейлист по старой ссылке /users/{owner}/playlists/{kind}
    /// или по новой общей ссылке /playlists/{uuid}, включая плейлисты lk.*.
    /// </summary>
    public async Task<List<YandexTrack>> Playlist(string url)
    {
        var input = (url ?? "").Trim();
        var oldLink = Regex.Match(input,
            @"music\.yandex\.(?:ru|com|by|kz|uz)/users/([^/?#]+)/playlists/(\d+)",
            RegexOptions.IgnoreCase);
        var sharedLink = Regex.Match(input,
            @"music\.yandex\.(?:ru|com|by|kz|uz)/playlists/([A-Za-z0-9._-]+)",
            RegexOptions.IgnoreCase);

        JsonNode res;
        if (oldLink.Success)
        {
            var owner = Uri.EscapeDataString(Uri.UnescapeDataString(oldLink.Groups[1].Value));
            var kind = oldLink.Groups[2].Value;
            res = await Request(HttpMethod.Get, $"/users/{owner}/playlists/{kind}");
        }
        else if (sharedLink.Success)
        {
            // Новый формат Яндекса использует UUID, а у «Мне нравится» он начинается с lk.
            // Этот endpoint возвращает тот же объект плейлиста с массивом tracks.
            var uuid = Uri.EscapeDataString(sharedLink.Groups[1].Value);
            res = await Request(HttpMethod.Get, $"/playlist/{uuid}?resumeStream=false&richTracks=true");
        }
        else
        {
            throw new YandexException("укажите ссылку Яндекс Музыки вида /playlists/lk.… или /users/имя/playlists/123");
        }

        var tracks = res?.At("tracks") as JsonArray ?? new JsonArray();
        var result = new List<YandexTrack>();
        foreach (var item in tracks)
        {
            // В зависимости от endpoint трек может находиться в item.track или прямо в item.
            var track = item?["track"] ?? item;
            if (track == null || track.Str("id") == "") continue;
            var t = Info(track);
            if (t.Available) result.Add(t);
        }
        if (result.Count == 0) throw new YandexException("в плейлисте нет доступных треков (проверьте доступность плейлиста и токен Яндекс Музыки)");

        // В ответе /playlist/{uuid} часто приходят сокращённые TrackShort без albums/coverUri.
        // Догружаем полные карточки треков через /tracks пакетами и дополняем обложки.
        var missing = result.Where(t => t.Cover == "" || t.Title == "").Select(t => t.Id).Distinct().ToList();
        for (var offset = 0; offset < missing.Count; offset += 50)
        {
            var batch = missing.Skip(offset).Take(50).ToList();
            try
            {
                var full = await Request(HttpMethod.Post, "/tracks",
                    new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["track-ids"] = string.Join(",", batch),
                        ["with-positions"] = "False"
                    }));
                if (full is not JsonArray fullTracks) continue;
                var byId = fullTracks.OfType<JsonNode>().Select(Info)
                    .Where(t => t.Id != "").GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
                for (var i = 0; i < result.Count; i++)
                    if (byId.TryGetValue(result[i].Id, out var fullTrack))
                    {
                        var old = result[i];
                        result[i] = fullTrack with {
                            Title = fullTrack.Title == "" ? old.Title : fullTrack.Title,
                            Cover = fullTrack.Cover == "" ? old.Cover : fullTrack.Cover,
                            Artists = fullTrack.Artists == "" ? old.Artists : fullTrack.Artists,
                            Duration = fullTrack.Duration <= 0 ? old.Duration : fullTrack.Duration
                        };
                    }
            }
            catch
            {
                // Обложки необязательны для воспроизведения; не прерываем загрузку плейлиста.
            }
        }
        result.RemoveAll(t => !t.Available || string.IsNullOrWhiteSpace(t.Title));
        if (result.Count == 0) throw new YandexException("в плейлисте нет доступных треков");
        return result;
    }

    public async Task<YandexTrack> Search(string query)
    {
        var items=await Candidates(query);
        return SourcePolicy.Match(items,query,"",0) ?? items[0];
    }

    internal async Task<List<YandexTrack>> Candidates(string query)
    {
        var res = await Request(HttpMethod.Get, "/search?type=track&page=0&nocorrect=False&text=" + Uri.EscapeDataString(query));
        var items = (res?.At("tracks.results") as JsonArray ?? new JsonArray())
            .Where(x=>x is JsonObject).Select(Info).Where(t => t.Available && t.Id!="").Take(10).ToList();
        if (items.Count == 0) throw new YandexException("ничего не найдено");
        return items;
    }

    public async Task<string> DirectLink(string id)
    {
        var all = (await Request(HttpMethod.Get, $"/tracks/{id}/download-info") as JsonArray ?? new JsonArray())
            .OfType<JsonNode>().ToList();
        // без подписки Плюс Яндекс отдаёт 30-секундный отрывок (preview) — такой файл как песню не играем
        var infos = all.Where(i => !i.Bool("preview"))
            .OrderByDescending(i => i.Str("codec") == "mp3")
            .ThenByDescending(i => i.Int("bitrateInKbps"))
            .ToList();
        if (infos.Count == 0 && all.Count > 0)
            throw new YandexException("в Яндекс Музыке доступен только отрывок (нужна подписка Плюс)");
        foreach (var info in infos)
        {
            var url = info.Str("downloadInfoUrl");
            if (url == "") continue;
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Authorization", "OAuth " + Token);
            using var resp = await _hub.Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) continue;
            var xml = XDocument.Parse(await resp.Content.ReadAsStringAsync());
            string Node(string name) => xml.Descendants(name).FirstOrDefault()?.Value ?? "";
            var host = Node("host");
            var path = Node("path");
            var ts = Node("ts");
            var s = Node("s");
            if (host == "" || path == "") continue;
            var sign = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(SignSalt + path[1..] + s))).ToLowerInvariant();
            return $"https://{host}/get-mp3/{sign}/{ts}{path}";
        }
        throw new YandexException("нет доступной ссылки (возможно, нужна подписка Плюс)");
    }

    public async Task<string> Check()
    {
        var res = await Request(HttpMethod.Get, "/account/status");
        var acc = res?["account"];
        var login = acc.Str("login");
        return login != "" ? login : acc.Str("displayName", "аккаунт");
    }
}
