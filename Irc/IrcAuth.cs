using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace BluberryJam;

public sealed class IrcNeedLoginException : Exception
{
    public IrcNeedLoginException(string message) : base(message)
    {
    }
}

public sealed class IrcCredential
{
    public string ClientId { get; set; } = "";
    public string Login { get; set; } = "";
    public string UserId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public List<string> Scopes { get; set; } = new();
}

public static class IrcAuth
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "irc-auth.json");

    public static IrcCredential? Ready()
    {
        var saved = Read();
        if (saved != null && saved.AccessToken.Length > 0 && saved.Login.Length > 0)
            return saved;
        return ImportChatty();
    }

    public static IrcCredential? Load(string clientId)
    {
        var cred = Read();
        if (cred == null || cred.RefreshToken.Length == 0 || cred.AccessToken.Length == 0)
            return null;
        if (!cred.ClientId.Equals(clientId, StringComparison.Ordinal))
            return null;
        return cred;
    }

    private static IrcCredential? Read()
    {
        try
        {
            if (!File.Exists(FilePath))
                return null;
            return JsonSerializer.Deserialize<IrcCredential>(File.ReadAllText(FilePath), Json);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return null;
        }
    }

    private static IrcCredential? ImportChatty()
    {
        if (AppPaths.Demo)
            return null;
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".chatty",
                "login");
            if (!File.Exists(path))
                return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var token = Text(doc, "token").Trim();
            var login = Text(doc, "username").Trim().ToLowerInvariant();
            if (token.Length == 0 || login.Length == 0)
                return null;
            var granted = new List<string>();
            if (doc.RootElement.TryGetProperty("scopes", out var scopes) && scopes.ValueKind == JsonValueKind.Array)
            {
                foreach (var scope in scopes.EnumerateArray())
                {
                    var name = scope.ValueKind == JsonValueKind.String ? scope.GetString() ?? "" : "";
                    if (name.Length > 0)
                        granted.Add(name);
                }

                if (!granted.Contains("chat:read"))
                    return null;
            }

            var cred = new IrcCredential
            {
                Login = login,
                AccessToken = token,
                ExpiresAt = DateTimeOffset.UtcNow.AddYears(5),
                Scopes = granted
            };
            Save(cred);
            return cred;
        }
        catch
        {
            Logger.Log("IRC could not read the saved Chatty token.");
            return null;
        }
    }

    public static void Save(IrcCredential cred)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(cred, Json));
    }

    public static async Task<IrcCredential> FetchDeviceAsync(string clientId, Action<string, string> showCode, CancellationToken ct)
    {
        using var started = await PostAsync("https://id.twitch.tv/oauth2/device", new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scopes"] = "chat:read chat:edit"
        }, ct);
        if (!started.Ok)
            throw new IrcNeedLoginException(started.Body.Contains("client", StringComparison.OrdinalIgnoreCase)
                ? "Twitch did not accept that client id."
                : "Twitch did not start a login.");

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
            using var poll = await PostAsync("https://id.twitch.tv/oauth2/token", new Dictionary<string, string>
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
                throw new IrcNeedLoginException("Twitch declined the login.");
            if (err is "expired_token")
                throw new IrcNeedLoginException("That code expired. Click Connect to fetch another.");
            throw new IrcNeedLoginException("Twitch did not return a token. Click Connect to try again.");
        }

        throw new IrcNeedLoginException("That code expired. Click Connect to fetch another.");
    }

    public static async Task<IrcCredential> RefreshAsync(IrcCredential cred, CancellationToken ct)
    {
        using var poll = await PostAsync("https://id.twitch.tv/oauth2/token", new Dictionary<string, string>
        {
            ["client_id"] = cred.ClientId,
            ["refresh_token"] = cred.RefreshToken,
            ["grant_type"] = "refresh_token"
        }, ct);
        if (!poll.Ok)
            throw new IrcNeedLoginException("The saved token expired. Click Connect to fetch another.");
        var next = await FinishAsync(cred.ClientId, poll.Doc, ct);
        if (next.RefreshToken.Length == 0)
            next.RefreshToken = cred.RefreshToken;
        if (next.Login.Length == 0)
            next.Login = cred.Login;
        return next;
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
        var who = await ValidateAsync(access, ct);
        cred.Login = who.Login;
        cred.Scopes = who.Scopes;
        if (cred.ClientId.Length == 0)
            cred.ClientId = who.ClientId;
        Save(cred);
        return cred;
    }

    public static async Task<IrcCredential> EnsureClientAsync(IrcCredential cred, CancellationToken ct)
    {
        if (cred.ClientId.Length > 0)
            return cred;
        var who = await ValidateAsync(cred.AccessToken, ct);
        if (who.ClientId.Length == 0)
            return cred;
        cred.ClientId = who.ClientId;
        if (who.Login.Length > 0)
            cred.Login = who.Login;
        if (cred.Scopes.Count == 0 && who.Scopes.Count > 0)
            cred.Scopes = who.Scopes;
        Save(cred);
        return cred;
    }

    public static async Task<IrcCredential> WithScopesAsync(IrcCredential cred, CancellationToken ct)
    {
        if (cred.Scopes.Count > 0 && cred.ClientId.Length > 0)
            return cred;
        try
        {
            var who = await ValidateAsync(cred.AccessToken, ct);
            var changed = false;
            if (who.Scopes.Count > 0 && cred.Scopes.Count == 0)
            {
                cred.Scopes = who.Scopes;
                changed = true;
            }

            if (who.ClientId.Length > 0 && cred.ClientId.Length == 0)
            {
                cred.ClientId = who.ClientId;
                changed = true;
            }

            if (changed)
                Save(cred);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // The scopes stay unknown. Sending is tried and Twitch answers.
        }

        return cred;
    }

    private static async Task<(string Login, string ClientId, List<string> Scopes)> ValidateAsync(string access, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
        request.Headers.TryAddWithoutValidation("Authorization", "OAuth " + access);
        using var response = await Http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new IrcNeedLoginException("Twitch did not accept that token. Click Connect to fetch another.");
        using var doc = JsonDocument.Parse(body);
        var login = Text(doc, "login").Trim().ToLowerInvariant();
        if (login.Length == 0)
            throw new IrcNeedLoginException("Twitch did not return the account name. Click Connect to try again.");
        var scopes = new List<string>();
        if (doc.RootElement.TryGetProperty("scopes", out var granted) && granted.ValueKind == JsonValueKind.Array)
        {
            foreach (var scope in granted.EnumerateArray())
            {
                var name = scope.ValueKind == JsonValueKind.String ? scope.GetString() ?? "" : "";
                if (name.Length > 0)
                    scopes.Add(name);
            }
        }

        return (login, Text(doc, "client_id"), scopes);
    }

    private static async Task<AuthReply> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await Http.PostAsync(url, content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        JsonDocument? doc = null;
        try
        {
            if (body.Length > 0 && body[0] == '{')
                doc = JsonDocument.Parse(body);
        }
        catch
        {
            doc = null;
        }

        return new AuthReply(response.IsSuccessStatusCode, body, doc);
    }

    private static string Error(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var raw = Text(doc, "error");
            if (raw.Length == 0)
                raw = Text(doc, "message");
            return raw.Trim().ToLowerInvariant().Replace(' ', '_');
        }
        catch
        {
            return "";
        }
    }

    private static string Text(JsonDocument doc, string name)
    {
        if (!doc.RootElement.TryGetProperty(name, out var value))
            return "";
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    }

    private static int Int(JsonDocument doc, string name, int fallback)
    {
        if (!doc.RootElement.TryGetProperty(name, out var value))
            return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        return fallback;
    }

    private sealed class AuthReply : IDisposable
    {
        public AuthReply(bool ok, string body, JsonDocument? doc)
        {
            Ok = ok;
            Body = body;
            Doc = doc ?? JsonDocument.Parse("{}");
        }

        public bool Ok { get; }
        public string Body { get; }
        public JsonDocument Doc { get; }

        public void Dispose() => Doc.Dispose();
    }
}
