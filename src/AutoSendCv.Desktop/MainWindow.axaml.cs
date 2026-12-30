using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AutoSendCv.Desktop.Views;

namespace AutoSendCv.Desktop;

public partial class MainWindow : Window
{
    private bool _closeConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        ServerBox.Text = App.Api.BaseUrl;
        Body.Content = new Tabs();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => CheckServer());
        Opened += (_, _) =>
        {
            CheckServer();
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
    }

    private async void CheckServer()
    {
        try
        {
            await App.Api.GetAsync<FlushStatus>("/api/v1/whatsapp/groups/status");
            ServerStatus.Show("Conectado", "success");
        }
        catch (ApiException)
        {
            ServerStatus.Show("Sem resposta", "error");
        }
    }

    private void ServerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ChangeServer();
    }

    private void ServerLostFocus(object? sender, RoutedEventArgs e) => ChangeServer();

    private async void ChangeServer()
    {
        var url = ServerBox.Text ?? "";
        if (url == App.Api.BaseUrl) return;
        if (!await ConfirmDiscardAsync())
        {
            ServerBox.Text = App.Api.BaseUrl;
            return;
        }
        if (!App.Api.TrySetBaseUrl(url))
        {
            ServerStatus.Show("URL inválida", "error");
            return;
        }
        ServerBox.Text = App.Api.BaseUrl;
        Settings.SaveUrl(App.Api.BaseUrl);
        // Telas novas: as antigas mostram dados do outro servidor, e salvar gravaria neste.
        Body.Content = new Tabs();
        CheckServer();
    }

    private async Task<bool> ConfirmDiscardAsync() =>
        Body.Content is not Tabs { Prompt.Dirty: true } || await this.ConfirmAsync("O prompt de match tem alterações não salvas. Descartar?", "Descartar");

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || Body.Content is not Tabs { Prompt.Dirty: true }) return;
        e.Cancel = true; // antes do await: a janela fecharia sem esperar a resposta
        if (!await ConfirmDiscardAsync()) return;
        _closeConfirmed = true;
        Close();
    }
}
