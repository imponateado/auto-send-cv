using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AutoSendCv.Desktop.Views;

public partial class LlmView : UserControl
{
    public LlmView() => InitializeComponent();

    private async void Test(object? sender, RoutedEventArgs e) =>
        await this.RunAsync(Status, async () =>
        {
            Results.Children.Clear();
            var test = await App.Api.SendAsync<LlmTest>(HttpMethod.Post, "/api/v1/llm/test");
            ShowProvider("Primário", test.Primary);
            ShowProvider("Fallback (opcional)", test.Fallback);
            return "";
        });

    private void ShowProvider(string name, LlmProvider provider)
    {
        var model = provider.VisionModel == provider.Model ? provider.Model : $"{provider.Model} (visão: {provider.VisionModel})";
        Results.Children.Add(new TextBlock { Text = provider.Configured ? $"{name} — {model}" : name, FontWeight = FontWeight.SemiBold, Margin = new(0, 8, 0, 0) });
        if (!provider.Configured) AddLine("Não configurado", "");
        if (provider.Text is { } text) ShowCheck("Texto", text);
        if (provider.Vision is { } vision) ShowCheck("Visão", vision);
    }

    private void ShowCheck(string name, LlmCheck check) =>
        AddLine(check.Ok ? $"{name}: OK ({check.LatencyMs} ms)" : $"{name}: falhou ({check.LatencyMs} ms) — {check.Error}", check.Ok ? "success" : "error");

    private void AddLine(string text, string kind)
    {
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
        line.Show(text, kind);
        Results.Children.Add(line);
    }
}
