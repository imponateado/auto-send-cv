using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoSendCv.Config;
using AutoSendCv.Domain;
using Microsoft.AspNetCore.Http.Extensions;

namespace AutoSendCv.Handlers;

/// <summary>
/// Conexão de contas de e-mail por OAuth. As tentativas vivem no servidor, duram pouco e servem uma vez só, e
/// é o perfil verificado pelo provedor que decide qual e-mail é salvo.
/// </summary>
public class OAuthHandler
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int MaxPending = 1024;
    private const long MaxResponseBytes = 1 << 20;

    internal record Provider(OAuthClient Client, string AuthorizeUrl, string TokenUrl, string ProfileUrl, string Scope, string SendScope);

    private record Attempt(string Provider, string Browser, string Verifier, DateTimeOffset Expires);

    private record TokenResponse(string? AccessToken, string? RefreshToken, string? Scope);

    private readonly ICredentialsRepository _repo;
    private readonly string _baseUrl;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Attempt> _pending = [];

    internal Dictionary<string, Provider> Providers { get; }

    public OAuthHandler(ICredentialsRepository repo, OAuthConfig config, HttpMessageHandler? transport = null, TimeProvider? time = null)
    {
        _repo = repo;
        _time = time ?? TimeProvider.System;
        _baseUrl = ValidBaseUrl(config.BaseUrl.TrimEnd('/'));
        // Sem seguir redirecionamento: o code e o client_secret só vão para o endereço configurado.
        _http = new HttpClient(transport ?? new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = MaxResponseBytes,
        };
        Providers = new()
        {
            ["google"] = new(config.Google,
                "https://accounts.google.com/o/oauth2/v2/auth",
                "https://oauth2.googleapis.com/token",
                "https://openidconnect.googleapis.com/v1/userinfo",
                "openid email https://www.googleapis.com/auth/gmail.send",
                "https://www.googleapis.com/auth/gmail.send"),
            ["microsoft"] = new(config.Microsoft,
                "https://login.microsoftonline.com/common/oauth2/v2.0/authorize",
                "https://login.microsoftonline.com/common/oauth2/v2.0/token",
                "https://graph.microsoft.com/v1.0/me?$select=mail,userPrincipalName",
                "offline_access https://graph.microsoft.com/User.Read https://graph.microsoft.com/Mail.Send",
                "Mail.Send"),
        };
    }

    /// <summary>Só uma origem sem caminho: HTTPS, ou HTTP local. Vazio desliga a conexão por OAuth.</summary>
    private static string ValidBaseUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u is { UserInfo: "", Query: "", Fragment: "", AbsolutePath: "/" }
            && (u.Scheme == "https" || (u.Scheme == "http" && u.Host is "localhost" or "127.0.0.1" or "[::1]"))
            ? url : "";

    public void MapRoutes(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/oauth/{provider}").WithTags("Credenciais");
        group.MapGet("/start", Start).WithSummary("Inicia a conexão com google ou microsoft por redirecionamento");
        group.MapGet("/callback", Callback).WithSummary("Recebe a autorização, salva a conta e mostra o resultado");
    }

    internal Provider? ConfiguredProvider(string name) =>
        _baseUrl != "" && Providers.TryGetValue(name, out var p) && p.Client is { ClientId: not "", ClientSecret: not "" } ? p : null;

    private string CallbackUrl(string provider) => $"{_baseUrl}/api/v1/oauth/{provider}/callback";

    private static string CookieName(string provider) => "email_oauth_" + provider;

    private void SetCookie(HttpResponse response, string provider, string value, TimeSpan maxAge) =>
        response.Cookies.Append(CookieName(provider), value, new CookieOptions
        {
            Path = "/api/v1/oauth/" + provider,
            HttpOnly = true,
            Secure = _baseUrl.StartsWith("https://"),
            SameSite = SameSiteMode.Lax,
            MaxAge = maxAge,
        });

    private static void Redirect(HttpResponse response, string url)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.Location = url;
        response.StatusCode = StatusCodes.Status303SeeOther;
    }

    internal static readonly Dictionary<string, string> ResultMessages = new()
    {
        ["connected"] = "Conta conectada com sucesso.",
        ["unavailable"] = "A conexão com este provedor ainda não está configurada no .env do servidor.",
        ["busy"] = "Há muitas conexões em andamento. Tente novamente em alguns minutos.",
        ["invalid_state"] = "A conexão expirou ou foi iniciada em outro navegador. Clique no provedor para tentar novamente.",
        ["cancelled"] = "Conexão cancelada. Você pode tentar novamente quando quiser.",
        ["provider_error"] = "Não foi possível concluir a autorização com o provedor. Tente novamente.",
        ["missing_permission"] = "Para conectar a conta, autorize o envio de e-mails na tela do provedor.",
        ["missing_refresh_token"] = "O provedor não permitiu manter a conexão. Conecte novamente e autorize o acesso solicitado.",
        ["profile_error"] = "Não foi possível identificar o e-mail da conta autorizada. Tente conectar outra conta.",
        ["save_error"] = "Não foi possível salvar a conexão. Tente novamente.",
    };

    /// <summary>A autorização roda no navegador, fora do app: termina numa página que diz o que aconteceu.</summary>
    private static Task Result(HttpResponse response, string status, string email = "")
    {
        response.Headers.CacheControl = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.ContentType = "text/html; charset=utf-8";
        return response.WriteAsync($"""
            <!DOCTYPE html>
            <html lang="pt-BR">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>AutoSendCv</title></head>
            <body style="font-family: sans-serif; margin: 3rem">
            <h1>{ResultMessages[status]}</h1>
            <p>{WebUtility.HtmlEncode(email)}</p>
            <p>Pode fechar esta página e voltar ao AutoSendCv.</p>
            </body>
            </html>
            """);
    }

    private async Task Start(string provider, HttpContext context)
    {
        if (ConfiguredProvider(provider) is not { } p)
        {
            await Result(context.Response, "unavailable");
            return;
        }

        // Começa no host configurado, para o callback receber o mesmo cookie mesmo que o app use
        // outro nome local.
        var host = _baseUrl[(_baseUrl.IndexOf("://") + 3)..];
        if (!string.Equals(context.Request.Host.Value, host, StringComparison.OrdinalIgnoreCase))
        {
            Redirect(context.Response, $"{_baseUrl}/api/v1/oauth/{provider}/start");
            return;
        }

        var (state, browser, verifier) = (RandomToken(), RandomToken(), RandomToken());
        var now = _time.GetUtcNow();
        bool busy;
        lock (_pending)
        {
            foreach (var key in _pending.Where(a => a.Value.Expires <= now).Select(a => a.Key).ToList()) _pending.Remove(key);
            busy = _pending.Count >= MaxPending;
            if (!busy) _pending[state] = new Attempt(provider, browser, verifier, now + Lifetime);
        }
        if (busy)
        {
            await Result(context.Response, "busy");
            return;
        }

        SetCookie(context.Response, provider, browser, Lifetime);
        var query = new QueryBuilder
        {
            { "client_id", p.Client.ClientId },
            { "redirect_uri", CallbackUrl(provider) },
            { "response_type", "code" },
            { "scope", p.Scope },
            { "state", state },
            { "code_challenge", Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) },
            { "code_challenge_method", "S256" },
            { "prompt", "consent" },
        };
        if (provider == "google") query.Add("access_type", "offline");
        else query.Add("response_mode", "query");
        Redirect(context.Response, p.AuthorizeUrl + query);
    }

    /// <summary>256 bits em base64url: 43 caracteres, o mínimo que o PKCE aceita como verifier.</summary>
    private static string RandomToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private async Task Callback(string provider, HttpContext context, CancellationToken ct)
    {
        var (request, response) = (context.Request, context.Response);
        if (ConfiguredProvider(provider) is not { } p)
        {
            await Result(response, "unavailable");
            return;
        }
        if (TakeAttempt(provider, request.Query["state"].ToString(), request.Cookies[CookieName(provider)]) is not { } attempt)
        {
            await Result(response, "invalid_state");
            return;
        }
        SetCookie(response, provider, "", TimeSpan.Zero);

        var (status, email) = await ConnectAsync(provider, p, attempt, request.Query["error"].ToString(), request.Query["code"].ToString(), ct);
        await Result(response, status, email);
    }

    /// <summary>Consome a tentativa do state, se ela for deste provedor, deste navegador e estiver no prazo.</summary>
    private Attempt? TakeAttempt(string provider, string state, string? cookie)
    {
        lock (_pending)
        {
            var valid = _pending.TryGetValue(state, out var attempt) && attempt.Provider == provider && _time.GetUtcNow() < attempt.Expires
                && cookie is not null
                && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(attempt.Browser));
            if (valid) _pending.Remove(state);
            return valid ? attempt : null;
        }
    }

    /// <summary>Troca o code por tokens, confere a permissão de envio e salva a conta.</summary>
    private async Task<(string Status, string Email)> ConnectAsync(string name, Provider p, Attempt attempt, string error, string code, CancellationToken ct)
    {
        if (error == "access_denied") return ("cancelled", "");
        if (error != "" || code == "") return ("provider_error", "");

        using var exchange = new HttpRequestMessage(HttpMethod.Post, p.TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["client_id"] = p.Client.ClientId,
                ["client_secret"] = p.Client.ClientSecret,
                ["redirect_uri"] = CallbackUrl(name),
                ["code_verifier"] = attempt.Verifier,
            }),
        };
        var token = await RequestJsonAsync<TokenResponse>(exchange, Json.Options, ct);
        if (string.IsNullOrEmpty(token?.AccessToken)) return ("provider_error", "");
        if (!string.IsNullOrEmpty(token.Scope) && !HasSendScope(token.Scope, p.SendScope)) return ("missing_permission", "");
        if (string.IsNullOrEmpty(token.RefreshToken)) return ("missing_refresh_token", "");

        using var profileRequest = new HttpRequestMessage(HttpMethod.Get, p.ProfileUrl);
        profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var email = name == "google"
            ? await RequestJsonAsync<GoogleProfile>(profileRequest, Json.Options, ct) is { EmailVerified: true } google ? google.Email : null
            : await RequestJsonAsync<MicrosoftProfile>(profileRequest, JsonSerializerOptions.Web, ct) is { } microsoft
                ? string.IsNullOrEmpty(microsoft.Mail) ? microsoft.UserPrincipalName : microsoft.Mail
                : null;
        if (string.IsNullOrEmpty(email) || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            return ("profile_error", "");

        try
        {
            _repo.SaveEmailCredentials(new EmailCredentials(email, name, token.RefreshToken, p.Client.ClientId, p.Client.ClientSecret));
        }
        catch (Exception e)
        {
            Log.Print($"[OAuth] Falha ao salvar a conta conectada: {e.Message}");
            return ("save_error", "");
        }
        return ("connected", email);
    }

    private record GoogleProfile(string? Email, bool EmailVerified);

    private record MicrosoftProfile(string? Mail, string? UserPrincipalName);

    private static bool HasSendScope(string scopes, string required) =>
        scopes.Split(' ').Any(s => s == required || s == "https://graph.microsoft.com/" + required);

    /// <summary>Null em qualquer falha: o corpo do erro do provedor pode ter segredo e não vai para a página de resultado.</summary>
    private async Task<T?> RequestJsonAsync<T>(HttpRequestMessage request, JsonSerializerOptions options, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await _http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.OK) return await response.Content.ReadFromJsonAsync<T>(options, ct);
            Log.Print($"[OAuth] {request.RequestUri!.Host} respondeu status {(int)response.StatusCode}");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException)
        {
            Log.Print($"[OAuth] Falha na requisição a {request.RequestUri!.Host}: {e.Message}");
        }
        return null;
    }
}
