using System.Net.Http.Json;
using System.Text.Json;

namespace AutoSendCv.Desktop;

// O lado do cliente do contrato JSON do servidor. ApiClientTests confere estes tipos contra as rotas reais.
public record Vacancy(int Index, string Text, string Id);
public record Match(string Role, string Reason, string ContactType, string ContactTarget, string Status);
public record MatchResult(List<Match> Matches, long DurationMs, string Status);
public record MatchRecord(string Id, DateTimeOffset CreatedAt, MatchResult Result)
{
    public string Title => $"{CreatedAt.LocalDateTime:g} — {Result.Matches.Count} match(es)";
}
public record Candidate(string Id, string Email, string Phone, bool Active, string CandidateName, string CandidateContact, string MessageTemplate);
public record DefaultMessage(string Template, string[] Variables);
public record Account(string Email, string Provider);
public record WhatsAppConnection(string Phone, string Status, string? Jid);
public record Group(string Jid, string Name);
public record WatchedGroup(string GroupJid, string GroupName);
public record FlushResult(int ItemsProcessed);
public record FlushStatus(DateTimeOffset? LastRun, int LastCount, string? LastError, int PendingCount);
public record PromptInfo(string Content, string Default, string[] Variables, string File, int MaxLength);
public record LlmCheck(bool Ok, long LatencyMs, string Error);
public record LlmProvider(bool Configured, string Model, string VisionModel, LlmCheck? Text, LlmCheck? Vision);
public record LlmTest(LlmProvider Primary, LlmProvider Fallback);

/// <summary>Erro já com texto para mostrar na tela.</summary>
public class ApiException(string message) : Exception(message);

public class ApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private record ErrorBody(string? Error);

    public string BaseUrl { get; private set; } = "http://localhost:8080";

    /// <summary>Só HTTP(S): a mesma URL é aberta no navegador para conectar contas de e-mail.</summary>
    public bool TrySetBaseUrl(string url)
    {
        url = url.Trim().TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return false;
        BaseUrl = url;
        return true;
    }

    public Task<T> GetAsync<T>(string path) => SendAsync<T>(HttpMethod.Get, path);

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body = null)
    {
        using var response = await RequestAsync(method, path, body);
        return await ReadAsync<T>(response);
    }

    public async Task SendAsync(HttpMethod method, string path, object? body = null) => (await RequestAsync(method, path, body)).Dispose();

    /// <summary>O PNG do QR Code, ou null se o número já está conectado.</summary>
    public async Task<byte[]?> GetQrAsync(string phone)
    {
        using var response = await RequestAsync(HttpMethod.Get, "/api/v1/whatsapp/qr?phone=" + Uri.EscapeDataString(phone), null);
        return response.Content.Headers.ContentType?.MediaType == "image/png" ? await response.Content.ReadAsByteArrayAsync() : null;
    }

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, BaseUrl + path);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            throw new ApiException($"O servidor não respondeu em {BaseUrl}. Confira se ele está rodando.");
        }
        catch (TaskCanceledException)
        {
            throw new ApiException("O servidor demorou demais para responder.");
        }
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            string? error = null;
            try
            {
                error = (await response.Content.ReadFromJsonAsync<ErrorBody>(Json))?.Error;
            }
            catch (JsonException)
            {
                // Quem respondeu não foi a API (um proxy, outro programa na porta): sobra o código HTTP.
            }
            throw new ApiException(string.IsNullOrEmpty(error) ? $"HTTP {(int)response.StatusCode}" : error);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ApiException("Resposta inesperada: o endereço é mesmo o do servidor AutoSendCv?");
        }
    }
}
