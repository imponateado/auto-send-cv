using System.Net;
using AutoSendCv.Desktop;
using AutoSendCv.Desktop.Views;
using AutoSendCv.Handlers;
using AutoSendCv.Infra.Db;
using AutoSendCv.Prompt;
using AutoSendCv.Services;

namespace AutoSendCv.Tests;

/// <summary>O cliente do app contra as rotas reais: os tipos dele são declarados à parte dos do servidor.</summary>
[Collection("MatchPrompt")]
public class ApiClientTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _oldPrompt = MatchPrompt.MatchFile;

    public ApiClientTests() => MatchPrompt.MatchFile = _dir.File("MatchPrompt.MD");

    public void Dispose()
    {
        MatchPrompt.MatchFile = _oldPrompt;
        _dir.Dispose();
    }

    private class Reply(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, null, "text/html") });
    }

    [Fact]
    public async Task Reads_what_the_routes_return()
    {
        var watched = new GroupWatchRepository(_dir.Db());
        watched.SetWatchedGroups("5511", [new("g@g.us", "Vagas")]);
        await using var app = new TestApp(routes =>
        {
            new ProcessorHandler(new FakeOrchestrator()).MapRoutes(routes);
            new CandidateHandler(new CandidateRepository(_dir.Db())).MapRoutes(routes);
            new CredentialsHandler(new FakeCredentials { Saved = [new("a@x.com", "google", "r", "i", "s")] }, null!).MapRoutes(routes);
            new GroupWatchHandler(new GroupWatcher(watched, null!, new FakeOrchestrator(), null)).MapRoutes(routes);
            new PromptHandler().MapRoutes(routes);
            new LlmHandler(null, null).MapRoutes(routes);
        });
        var api = new ApiClient(app.Client);

        Assert.Equal(new Vacancy(0, "vaga 1", "vac_1"), Assert.Single(await api.GetAsync<List<Vacancy>>("/api/v1/vacancies")));
        var record = Assert.Single(await api.GetAsync<List<MatchRecord>>("/api/v1/matches"));
        Assert.Equal(("match_1", "success", 0), (record.Id, record.Result.Status, record.Result.Matches.Count));

        await api.SendAsync(HttpMethod.Post, "/api/v1/candidates", new { FileBase64 = "aGVsbG8=", Email = "a@x.com", Phone = "5511", Active = false });
        await api.SendAsync(HttpMethod.Put, "/api/v1/candidates/a%40x.com/message", new { CandidateName = "Ana", CandidateContact = "61", MessageTemplate = "oi {nome}" });
        Assert.Equal(new Candidate("a@x.com", "a@x.com", "5511", false, "Ana", "61", "oi {nome}"), Assert.Single(await api.GetAsync<List<Candidate>>("/api/v1/candidates")));
        Assert.Contains("{vaga}", (await api.GetAsync<DefaultMessage>("/api/v1/candidates/default-message")).Template);

        Assert.Equal(new Account("a@x.com", "google"), Assert.Single(await api.GetAsync<List<Account>>("/api/v1/credentials")));
        Assert.Equal(new WatchedGroup("g@g.us", "Vagas"), Assert.Single(await api.GetAsync<List<WatchedGroup>>("/api/v1/whatsapp/groups/watched?phone=5511")));
        Assert.Equal(new Desktop.FlushStatus(null, 0, null, 0), await api.GetAsync<Desktop.FlushStatus>("/api/v1/whatsapp/groups/status"));

        var prompt = await api.SendAsync<PromptInfo>(HttpMethod.Put, "/api/v1/match-prompt", new { Content = "{vagas}" });
        Assert.Equal(("{vagas}", MatchPrompt.DefaultMatch, 20000), (prompt.Content, prompt.Default, prompt.MaxLength));
        Assert.False((await api.SendAsync<LlmTest>(HttpMethod.Post, "/api/v1/llm/test")).Primary.Configured);
    }

    [Fact]
    public async Task Errors_have_a_readable_message()
    {
        await using var app = new TestApp(new CandidateHandler(new CandidateRepository(_dir.Db())).MapRoutes);
        var fromServer = await Assert.ThrowsAsync<ApiException>(() => new ApiClient(app.Client).SendAsync(HttpMethod.Post, "/api/v1/candidates", new { Email = "a@x.com" }));
        Assert.Contains("file_base64", fromServer.Message);

        async Task<string> MessageAsync(HttpStatusCode status, string body) =>
            (await Assert.ThrowsAsync<ApiException>(() => new ApiClient(new HttpClient(new Reply(status, body))).GetAsync<List<Vacancy>>("/"))).Message;
        Assert.Equal("HTTP 502", await MessageAsync(HttpStatusCode.BadGateway, "<html>"));
        Assert.Equal("HTTP 404", await MessageAsync(HttpStatusCode.NotFound, ""));
        Assert.Contains("Resposta inesperada", await MessageAsync(HttpStatusCode.OK, "<html>"));
    }

    [Theory]
    [InlineData(" http://localhost:9090/ ", "http://localhost:9090")]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("localhost:8080", null)]
    [InlineData("", null)]
    public void Only_http_servers_are_accepted(string url, string? want)
    {
        var api = new ApiClient(new HttpClient());
        Assert.Equal(want is not null, api.TrySetBaseUrl(url));
        Assert.Equal(want ?? "http://localhost:8080", api.BaseUrl);
    }

    [Fact]
    public void Message_preview() =>
        Assert.Equal("Boa tarde, Ana (61): à vaga de Analista Administrativo", MatchView.RenderPreview("{saudacao}, {nome} ({contato}): {vaga}", "Ana", "61", 12));
}
