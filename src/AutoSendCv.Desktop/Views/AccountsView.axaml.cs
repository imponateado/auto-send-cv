using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AutoSendCv.Desktop.Views;

public partial class AccountsView : UserControl
{
    private Window? _window;

    public AccountsView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        // A autorização termina no navegador: ao voltar para o app, a conta nova já aparece.
        if (_window is not null) _window.Activated += WindowActivated;
        Refresh(null, null);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window is not null) _window.Activated -= WindowActivated;
        base.OnDetachedFromVisualTree(e);
    }

    private void WindowActivated(object? sender, EventArgs e) => Refresh(null, null);

    private async Task<string> LoadAsync()
    {
        var accounts = await App.Api.GetAsync<List<Account>>("/api/v1/credentials");
        List.ItemsSource = accounts;
        return accounts.Count == 0 ? "Nenhuma conta conectada" : "";
    }

    private async void Refresh(object? sender, RoutedEventArgs? e) => await this.RunAsync(Status, LoadAsync);

    private async void Connect(object? sender, RoutedEventArgs e)
    {
        var url = new Uri($"{App.Api.BaseUrl}/api/v1/oauth/{((Button)sender!).Tag}/start");
        if (await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(url)) Status.Show("Conclua a autorização no navegador.");
        else Status.Show($"Não consegui abrir o navegador. Abra este endereço: {url}", "error");
    }

    private async void Delete(object? sender, RoutedEventArgs e)
    {
        var account = (Account)((Button)sender!).DataContext!;
        if (!await this.ConfirmAsync($"Remover a conta {account.Email}?", "Remover")) return;
        await this.RunAsync(Status, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Delete, "/api/v1/credentials/" + Uri.EscapeDataString(account.Email));
            return await LoadAsync();
        });
    }
}
