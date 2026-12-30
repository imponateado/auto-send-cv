using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AutoSendCv.Desktop.Views;

public partial class PromptView : UserControl
{
    private PromptInfo? _info;

    public PromptView() => InitializeComponent();

    public bool Dirty => _info is not null && Editor.Text != _info.Content;

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // O arquivo pode ter sido editado por fora: relê ao abrir a aba, exceto com edição não salva aqui.
        if (!Dirty) await this.RunAsync(Status, LoadAsync);
    }

    private async Task<string> LoadAsync()
    {
        Apply(await App.Api.GetAsync<PromptInfo>("/api/v1/match-prompt"));
        return "";
    }

    private void Apply(PromptInfo info)
    {
        _info = info;
        Editor.Text = info.Content;
        Variables.Text = $"Arquivo: {info.File}. Variáveis: {string.Join(' ', info.Variables)} (se faltar alguma, ela é acrescentada no fim).";
        ShowCounter();
    }

    private void EditorChanged(object? sender, TextChangedEventArgs e) => ShowCounter();

    private void ShowCounter() =>
        Counter.Text = _info is null ? "" : $"{(Editor.Text ?? "").EnumerateRunes().Count()} / {_info.MaxLength} caracteres" + (Dirty ? " — alterações não salvas" : "");

    private async void Save(object? sender, RoutedEventArgs e) =>
        await this.RunAsync(Status, async () =>
        {
            // Sem ter lido o prompt atual, o editor está vazio, e salvar vazio restauraria o padrão por cima dele.
            if (_info is null) throw new ApiException("O prompt ainda não foi carregado: use Recarregar do arquivo");
            Apply(await App.Api.SendAsync<PromptInfo>(HttpMethod.Put, "/api/v1/match-prompt", new { Content = Editor.Text }));
            return $"Salvo em {_info.File}. Vale a partir do próximo match.";
        });

    private async void Reload(object? sender, RoutedEventArgs e)
    {
        if (Dirty && !await this.ConfirmAsync("Descartar as alterações não salvas e recarregar o arquivo?", "Descartar")) return;
        await this.RunAsync(Status, LoadAsync);
    }

    private void RestoreDefault(object? sender, RoutedEventArgs e)
    {
        if (_info is null) return;
        Editor.Text = _info.Default;
        Status.Show("Texto padrão carregado no editor. Clique em Salvar para gravar no arquivo.");
    }
}
