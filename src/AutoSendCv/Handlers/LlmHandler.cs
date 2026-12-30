using AutoSendCv.Infra.OpenAi;

namespace AutoSendCv.Handlers;

/// <summary>
/// Testa a LLM primária e a fallback separadamente: pelo FallbackLlmService, um fallback saudável esconderia
/// um primário quebrado. Uma chamada de texto e uma de visão por provedor, em paralelo e sem retry.
/// </summary>
public class LlmHandler(OpenAiClient? primary, OpenAiClient? secondary)
{
    public record ProviderResult(string Name, bool Configured, string Model = "", string VisionModel = "", LlmCheck? Text = null, LlmCheck? Vision = null);

    public record TestResponse(ProviderResult Primary, ProviderResult Fallback);

    public void MapRoutes(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/llm").WithTags("LLM");
        group.MapPost("/test", TestAsync)
            .WithSummary("Testa a LLM primária e a fallback (texto e visão)")
            .WithDescription("Uma chamada mínima por provedor, em paralelo e sem retry, com prazo de 30 s por chamada. Provedor sem HOST no .env aparece como não configurado.")
            .Produces<TestResponse>();
    }

    private async Task<IResult> TestAsync(CancellationToken ct)
    {
        var results = await Task.WhenAll(ProbeAsync("primary", primary, ct), ProbeAsync("fallback", secondary, ct));
        return Results.Ok(new TestResponse(results[0], results[1]));
    }

    private static async Task<ProviderResult> ProbeAsync(string name, OpenAiClient? client, CancellationToken ct)
    {
        if (client is null) return new(name, false);
        var probe = await client.ProbeAsync(ct);
        return new(name, true, probe.Model, probe.VisionModel, probe.Text, probe.Vision);
    }
}