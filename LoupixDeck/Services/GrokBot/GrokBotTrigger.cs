using System.Net.Http.Headers;
using System.Text;
using LoupixDeck.Utils;

namespace LoupixDeck.Services.GrokBot;

public enum GrokBotTriggerMode
{
    Background,
    Open
}

public enum GrokBotHttpMethod
{
    Post,
    Get
}

/// <summary>
/// Parsed Grok Bot shortcut. Background is the default so a press never opens a
/// browser or takes the foreground from a game.
/// </summary>
public sealed record GrokBotRequest(
    string Bot,
    GrokBotTriggerMode Mode,
    string Target,
    GrokBotHttpMethod Method,
    string TokenEnv,
    string Headers,
    string Payload);

public static class GrokBotTrigger
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static GrokBotRequest Parse(string[] parameters)
    {
        string[] values = parameters ?? [];
        string Decode(int index) =>
            index < values.Length ? CommandParameterEncoding.Decode(values[index] ?? string.Empty).Trim() : string.Empty;

        GrokBotTriggerMode mode = ParseMode(Decode(1));
        GrokBotHttpMethod method = ParseMethod(Decode(3));
        string payload = values.Length > 6
            ? CommandParameterEncoding.Decode(string.Join(",", values.Skip(6))).Trim()
            : Decode(6);

        return new GrokBotRequest(Decode(0), mode, Decode(2), method, Decode(4), Decode(5), payload);
    }

    public static GrokBotTriggerMode ParseMode(string value) =>
        value.Equals("Open", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("OpenInApp", StringComparison.OrdinalIgnoreCase)
            ? GrokBotTriggerMode.Open
            : GrokBotTriggerMode.Background;

    public static GrokBotHttpMethod ParseMethod(string value) =>
        value.Equals("Get", StringComparison.OrdinalIgnoreCase)
            ? GrokBotHttpMethod.Get
            : GrokBotHttpMethod.Post;

    public static bool TryCreateUri(string target, out Uri uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        string candidate = target.Contains("://", StringComparison.Ordinal) ? target : "https://" + target;
        return Uri.TryCreate(candidate, UriKind.Absolute, out uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
               && !string.IsNullOrEmpty(uri.Host);
    }

    public static HttpRequestMessage BuildHttpRequest(GrokBotRequest request, Uri uri)
    {
        HttpMethod method = request.Method == GrokBotHttpMethod.Get ? HttpMethod.Get : HttpMethod.Post;
        var message = new HttpRequestMessage(method, uri);

        if (!string.IsNullOrWhiteSpace(request.TokenEnv))
        {
            string token = Environment.GetEnvironmentVariable(request.TokenEnv.Trim());
            if (!string.IsNullOrEmpty(token))
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        foreach ((string name, string value) in ParseHeaders(request.Headers))
            message.Headers.TryAddWithoutValidation(name, value);

        if (method == HttpMethod.Post && !string.IsNullOrEmpty(request.Payload))
        {
            message.Content = new StringContent(request.Payload, Encoding.UTF8, "application/json");
        }

        return message;
    }

    public static IEnumerable<(string Name, string Value)> ParseHeaders(string headers)
    {
        if (string.IsNullOrWhiteSpace(headers))
            yield break;

        foreach (string part in headers.Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int split = part.IndexOfAny([':', '=']);
            if (split <= 0)
                continue;

            string name = part[..split].Trim();
            string value = part[(split + 1)..].Trim();
            if (name.Length > 0)
                yield return (name, value);
        }
    }

    /// <summary>
    /// Runs the shortcut. Background never launches a browser. Open is used only
    /// when the user explicitly chose that mode.
    /// </summary>
    public static async Task<bool> ExecuteAsync(GrokBotRequest request, CancellationToken cancellationToken = default)
    {
        if (!TryCreateUri(request.Target, out Uri uri))
        {
            Console.WriteLine($"GrokBot.Trigger: refused '{request.Target}' (only http and https addresses are used)");
            return false;
        }

        if (request.Mode == GrokBotTriggerMode.Open)
            return LoupixDeck.Commands.OpenUrlCommand.TryOpen(uri.AbsoluteUri);

        try
        {
            using HttpRequestMessage message = BuildHttpRequest(request, uri);
            using HttpResponseMessage response = await Http.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"GrokBot.Trigger: {request.Bot} returned {(int)response.StatusCode} for {uri.Host}");
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            Console.WriteLine($"GrokBot.Trigger: {request.Bot} failed: {ex.Message}");
            return false;
        }
    }
}
