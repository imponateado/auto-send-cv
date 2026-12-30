using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;

namespace AutoSendCv.Desktop.Views;

public partial class WhatsAppView : UserControl
{
    public WhatsAppView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh(null, null);
    }

    private async Task<string> LoadAsync()
    {
        var connections = await App.Api.GetAsync<List<WhatsAppConnection>>("/api/v1/whatsapp/connections");
        List.ItemsSource = connections;
        return connections.Count == 0 ? "Nenhum número conectado" : "";
    }

    private async void Refresh(object? sender, RoutedEventArgs? e) => await ListCard.RunAsync(Status, LoadAsync);

    private async void Disconnect(object? sender, RoutedEventArgs e)
    {
        var connection = (WhatsAppConnection)((Button)sender!).DataContext!;
        if (!await this.ConfirmAsync($"Desconectar {connection.Phone}? A sessão é apagada, e para voltar será preciso ler o QR Code de novo.", "Desconectar")) return;
        await ListCard.RunAsync(Status, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Post, "/api/v1/whatsapp/disconnect?phone=" + Uri.EscapeDataString(connection.Phone));
            return await LoadAsync();
        });
    }

    private async void ShowQr(object? sender, RoutedEventArgs e) =>
        await QrCard.RunAsync(QrStatus, async () =>
        {
            Qr.IsVisible = false;
            var phone = Phone.Text?.Trim() ?? "";
            if (phone == "") throw new ApiException("Informe o telefone");
            if (await App.Api.GetQrAsync(phone) is not { } png) return "Este número já está conectado";
            Qr.Source = new Bitmap(new MemoryStream(png));
            Qr.IsVisible = true;
            return "Escaneie o QR Code com o WhatsApp e depois atualize a lista acima.";
        });
}
