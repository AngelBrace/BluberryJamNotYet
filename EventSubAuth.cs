using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace BluberryJam;

public static class EventSubAuth
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "eventsub-auth.json");

    public static IrcCredential? Ready()
    {
        try
        {
            if (!File.Exists(FilePath))
                return null;
            var cred = JsonSerializer.Deserialize<IrcCredential>(File.ReadAllText(FilePath), Json);
            if (cred == null || cred.AccessToken.Length == 0 || cred.Login.Length == 0)
                return null;
            return cred;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return null;
        }
    }

    public static void Save(IrcCredential cred)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(cred, Json));
    }

    public const string Scopes =
        "user:read:chat user:write:chat user:read:whispers user:manage:whispers channel:read:redemptions moderator:read:followers channel:read:polls channel:read:predictions channel:read:hype_train bits:read";

    public static readonly string[] StreamScopes =
    [
        "channel:read:redemptions",
        "moderator:read:followers",
        "channel:read:polls",
        "channel:read:predictions",
        "channel:read:hype_train",
        "bits:read"
    ];

    public static bool NeedsGrant(IrcCredential? cred)
    {
        if (cred == null)
            return false;
        if (cred.Scopes.Count == 0)
            return true;
        foreach (var scope in StreamScopes)
        {
            if (!cred.Scopes.Contains(scope))
                return true;
        }

        return false;
    }

    public static async Task<IrcCredential> FetchDeviceAsync(string clientId, Action<string, string> showCode, CancellationToken ct)
    {
        var started = await PostAsync("https://id.twitch.tv/oauth2/device", new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scopes"] = Scopes
        }, ct);
        if (!started.Ok)
            throw new IrcNeedLoginException(started.Body.Contains("client", StringComparison.OrdinalIgnoreCase)
                ? "Twitch did not accept that client id."
                : "Twitch did not start an EventSub login.");

        var device = Text(started.Doc, "device_code");
        var userCode = Text(started.Doc, "user_code");
        var uri = Text(started.Doc, "verification_uri");
        if (uri.Length == 0)
            uri = "https://www.twitch.tv/activate";
        var interval = Math.Max(5, Int(started.Doc, "interval", 5));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(30, Int(started.Doc, "expires_in", 1800)));
        showCode(userCode, uri);

        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), ct);
            var poll = await PostAsync("https://id.twitch.tv/oauth2/token", new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["device_code"] = device,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
            }, ct);
            if (poll.Ok)
                return await FinishAsync(clientId, poll.Doc, ct);

            var err = Error(poll.Body);
            if (err is "authorization_pending")
                continue;
            if (err is "slow_down")
            {
                interval += 5;
                continue;
            }
            if (err is "access_denied")
                throw new IrcNeedLoginException("Twitch login was cancelled.");
            if (err is "expired_token")
                throw new IrcNeedLoginException("The code expired. Click Connect again.");
            throw new IrcNeedLoginException("Twitch did not return a token. Click Connect to try again.");
        }

        throw new IrcNeedLoginException("The code expired. Click Connect again.");
    }

    private static async Task<IrcCredential> FinishAsync(string clientId, JsonDocument token, CancellationToken ct)
    {
        var access = Text(token, "access_token");
        var refresh = Text(token, "refresh_token");
        if (access.Length == 0)
            throw new IrcNeedLoginException("Twitch did not return a token. Click Connect to try again.");

        var cred = new IrcCredential
        {
            ClientId = clientId,
            AccessToken = access,
            RefreshToken = refresh,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, Int(token, "expires_in", 3600)))
        };

        var who = await GetAsync("https://id.twitch.tv/oauth2/validate", access, ct);
        if (who.Ok)
        {
            cred.Login = Text(who.Doc, "login");
            cred.UserId = Text(who.Doc, "user_id");
            if (who.Doc.RootElement.TryGetProperty("scopes", out var granted) && granted.ValueKind == JsonValueKind.Array)
            {
                foreach (var scope in granted.EnumerateArray())
                {
                    var name = scope.GetString() ?? "";
                    if (name.Length > 0)
                        cred.Scopes.Add(name);
                }
            }
        }

        Save(cred);
        return cred;
    }

    private static async Task<(bool Ok, JsonDocument Doc, string Body)> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(form);
        using var resp = await Http.PostAsync(url, content, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        return (resp.IsSuccessStatusCode, doc, body);
    }

    private static async Task<(bool Ok, JsonDocument Doc)> GetAsync(string url, string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("OAuth", token);
        using var resp = await Http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        return (resp.IsSuccessStatusCode, doc);
    }

    private static string Text(JsonDocument doc, string name)
        => doc.RootElement.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? ""
            : "";

    private static int Int(JsonDocument doc, string name, int fallback)
        => doc.RootElement.TryGetProperty(name, out var el) && el.TryGetInt32(out var n) ? n : fallback;

    private static string Error(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return Text(doc, "message").Length > 0 ? Text(doc, "message") : Text(doc, "error");
        }
        catch
        {
            return "";
        }
    }
}
