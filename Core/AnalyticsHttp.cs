using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Beg1nnnerOS.Core;

internal static class AnalyticsHttp
{
    // Older Analytics instances require a known byte length before reading JSON.
    internal static async Task<HttpResponseMessage> Post(HttpClient client,string url,object data,CancellationToken token)
    {
        using var content=new StringContent(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json");
        return await client.PostAsync(url,content,token);
    }

    internal static string Describe(Exception error) => error switch
    {
        OperationCanceledException => "Время ожидания ответа истекло",
        HttpRequestException { StatusCode: { } code } => $"Сервер ответил HTTP {(int)code}",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "Ошибка HTTPS. Проверьте сертификат и время на компьютере",
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "Не удалось определить адрес сервера (DNS)",
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => "Не удалось подключиться к серверу",
        HttpRequestException => "Ошибка сети при отправке",
        _ => "Ошибка обработки данных аналитики"
    };
}
