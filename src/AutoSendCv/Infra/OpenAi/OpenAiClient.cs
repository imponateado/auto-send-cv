using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoSendCv.Domain;
using AutoSendCv.Infra.Pdf;
using AutoSendCv.Prompt;

namespace AutoSendCv.Infra.OpenAi;

/// <summary>Host é a URL base, até antes de /chat/completions. VisionModel vazio usa Model; Temperature null não é enviada.</summary>
public record OpenAiOptions(string Host, string Model, string Key = "", string VisionModel = "", double? Temperature = null, int TimeoutSeconds = 120);

/// <summary>Resultado de uma chamada do teste: latência e, em falha, a mensagem de erro.</summary>
public record LlmCheck(bool Ok, long LatencyMs, string Error = "");

/// <summary>Teste de um provedor: uma chamada de texto e uma de visão, com os modelos efetivamente usados.</summary>
public record LlmProbe(string Model, string VisionModel, LlmCheck Text, LlmCheck Vision);

/// <summary>Qualquer API compatível com o chat completions da OpenAI.</summary>
public class OpenAiClient(OpenAiOptions options) : ILlmService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };

    public async Task<MatchResult> MatchResumeAsync(string fileB64, string fileMime, IReadOnlyList<string> vacancies, CancellationToken ct)
    {
        // ExtractTextAsync e não o parser direto: currículo em PDF só com imagem precisa do OCR, senão o
        // prompt vai sem currículo e a resposta é sempre zero matches.
        var resume = await ExtractTextAsync(fileB64, fileMime, ct);
        if (string.IsNullOrWhiteSpace(resume)) throw new InvalidDataException("currículo sem texto legível");

        // A persona e o critério estão no MatchPrompt.MD; o system prompt só garante a resposta em JSON.
        var text = await ChatAsync(options.Model, new()
        {
            ["messages"] = new[]
            {
                new { role = "system", content = "Você responde apenas com o JSON estruturado solicitado." },
                new { role = "user", content = MatchPrompt.BuildMatch(resume, vacancies) },
            },
            ["response_format"] = new { type = "json_object" },
        }, ct);
        Log.Print($"[OpenAiClient] Raw response content from model:\n{text}");
        // Alguns modelos embrulham o JSON em ```json ou escrevem algo em volta.
        var (start, end) = (text.IndexOf('{'), text.LastIndexOf('}'));
        if (start < 0 || end < start) throw new JsonException("a resposta da LLM não contém um objeto JSON");
        return JsonSerializer.Deserialize<MatchResult>(text[start..(end + 1)], Json.Options)!;
    }

    public Task<List<float[]>> GetEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
        throw new NotSupportedException("os embeddings vêm do Ollama, não da API de chat");

    // PNG 160x60 com a palavra "OK", gerado uma vez com ImageMagick; o teste de visão pede a transcrição.
    private const string ProbeImageB64 = "iVBORw0KGgoAAAANSUhEUgAAAKAAAAA8CAAAAADEAO7JAAACnklEQVRo3u2ZTWgTURDH56lNNaXYVolrxBaJCLXgRcQiCra1qFhQT17Eg4hUpLSHqqgo+IUfIOqloCCI9OCl1CKCFxG9VDC0olgURUVjGpuWQItpMbHPw8wmb7PrwQ2OOcy7zJv/bDK/sG/fzMsqDaU95oAACqAACqAACqAACqAAlihgqq+jMVIVsBq2Xxw028pxpZRSapftv7FQaEn7yaL9jlhX0Pia+ruZXCSJ0k5yXy5Gf2vaTxrfgPcqCn7p+pg3YLQG3bYZzQl4wn0vQlEvwMGF6O3+qTkBb+awKqx59nTZqBvwWSU6ezKaE3CojOjOftI6+2QHEW5yAT6mhbA3q1kB2zDtkhHyLxPhwwLARwtwuv+XZgUcJp6nOWUfCo1OwAflOGuf1byAp2jd55VRWohxE7CPFkKn1syAGzDxgPum9xqAYYI+Ugyf9lNJ9Au0Gw2N5s8NKZ4FAICTV9hLXSoDAABWjaE1oBlzXXzmPH8tHkdTbWrVjlB+LO/8D83CDJqAqQUcofz4uiXFD0i3dsrUJh0hY0RbJtgBqTtJzJpPhCMEAAC0CQ43J7kB54cBACD91tCG0EQMaVsX2ldNY9wNaxOa+8bOM4C22bzsWjc1rJsTRRD62Tzv4Edr8x1oPyqVGWctPk5JVsV4K8mPEOY9bAuJWrNoGN3MaSJc+YW3m7GLw6Ep7L7q0Q1+d/WD5+jKFZ9ZAafX2Q/0geu3L7TOJa/Ho6O+RLG6j6wd9belHsv5oOeZ5KpdU96znkk+rHHxHc16n+puUDz8jvVUl64od+BF+v907NQ9CgVrhBNQ6/ix1TZdsLXXOHQUAupbRBh6/fdZVFFvmpLR5MR01aK6tWX/7K8PJa/CBFAABVAABVAABVAABbCUx28AwLhsxqig2AAAAABJRU5ErkJggg==";
    private const int ProbeTimeoutSeconds = 30;

    /// <summary>
    /// Teste interativo do app: um chat mínimo e o OCR da imagem de teste, uma tentativa cada, com prazo
    /// curto — sem o retry nem os 120 s da produção. A visão é testada mesmo se o texto falhar.
    /// </summary>
    public async Task<LlmProbe> ProbeAsync(CancellationToken ct)
    {
        var text = await CheckAsync(token => ChatAsync(options.Model, new()
        {
            ["messages"] = new[] { new { role = "user", content = "Responda apenas: OK" } },
        }, token), ct);
        var vision = await CheckAsync(token => OcrImageAsync(ProbeImageB64, "image/png",
            "Transcreva o texto desta imagem. Responda apenas com o texto.", token), ct);
        return new(options.Model, options.VisionModel != "" ? options.VisionModel : options.Model, text, vision);
    }

    /// <summary>Uma tentativa com prazo curto; o erro vira resultado, não exceção. Só o cancelamento do chamador passa.</summary>
    private static async Task<LlmCheck> CheckAsync(Func<CancellationToken, Task<string>> call, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(ProbeTimeoutSeconds));
            await call(timeout.Token);
            return new(true, clock.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, clock.ElapsedMilliseconds, $"tempo esgotado ({ProbeTimeoutSeconds} s)");
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            return new(false, clock.ElapsedMilliseconds, e.Message);
        }
    }

    /// <summary>
    /// Imagem vai para o OCR com visão; PDF e texto puro ficam no parser local, exceto PDF sem camada de
    /// texto, cujas imagens vão para o OCR (receber PDF não é padrão entre as APIs compatíveis).
    /// </summary>
    public async Task<string> ExtractTextAsync(string fileB64, string fileMime, CancellationToken ct)
    {
        if (fileMime.StartsWith("image/")) return await OcrImageAsync(fileB64, fileMime, Ocr.VacancyPrompt, ct);

        var text = PdfExtractor.ExtractTextFromBase64(fileB64, fileMime);
        if (!string.IsNullOrWhiteSpace(text) || !fileMime.Contains("pdf")) return text;

        Log.Print("[OpenAiClient] PDF sem texto extraível, recorrendo ao OCR das imagens...");
        var pages = new List<string>();
        foreach (var (image, mime) in PdfExtractor.PageImages(fileB64))
            pages.Add(await OcrImageAsync(image, mime, Ocr.ResumePrompt, ct));
        text = string.Join('\n', pages).Trim();
        return text != "" ? text : throw new InvalidDataException("OCR do PDF não retornou texto");
    }

    private async Task<string> OcrImageAsync(string fileB64, string fileMime, string prompt, CancellationToken ct)
    {
        var text = await ChatAsync(options.VisionModel != "" ? options.VisionModel : options.Model, new()
        {
            ["messages"] = new[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new { type = "image_url", image_url = new { url = $"data:{fileMime};base64,{PdfExtractor.NormalizeBase64(fileB64)}", detail = "high" } },
                    },
                },
            },
        }, ct);
        text = text.Trim();
        Log.Print($"[OpenAiClient] OCR: {text.Length} caracteres transcritos.");
        return text;
    }

    /// <summary>Manda o pedido ao chat completions e devolve o conteúdo da primeira resposta.</summary>
    private async Task<string> ChatAsync(string model, Dictionary<string, object> payload, CancellationToken ct)
    {
        if (options.Host == "" || model == "")
            throw new InvalidOperationException("LLM não configurada: preencha OPENAI_API_HOST e OPENAI_API_MODEL no .env");

        payload["model"] = model;
        if (options.Temperature is { } temperature) payload["temperature"] = temperature;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.Host.TrimEnd('/')}/chat/completions");
        // Servidor local (LM Studio, llama.cpp, Ollama) costuma não ter chave.
        if (options.Key != "") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);
        request.Content = JsonContent.Create(payload);

        Log.Print($"[OpenAiClient] Enviando pedido para {request.RequestUri} (model: {model})...");
        using var response = await _http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Log.Print($"[OpenAiClient] Resposta recebida. Status: {(int)response.StatusCode}");
        if ((int)response.StatusCode != 200)
        {
            Log.Print($"[OpenAiClient] Error response body: {body}");
            throw new LlmStatusException(request.RequestUri!.Host, (int)response.StatusCode, body);
        }

        var content = (string?)JsonNode.Parse(body)?["choices"]?.AsArray().FirstOrDefault()?["message"]?["content"];
        return !string.IsNullOrEmpty(content) ? content : throw new InvalidDataException("a LLM devolveu uma resposta vazia");
    }
}
