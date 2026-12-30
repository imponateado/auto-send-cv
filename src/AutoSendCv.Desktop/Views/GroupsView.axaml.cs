using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AutoSendCv.Desktop.Views;

public class GroupChoice(string jid, string name, bool watched)
{
    public string Jid => jid;
    public string Name => name;
    public bool Watched { get; set; } = watched;
}

public partial class GroupsView : UserControl
{
    private List<string> _phones = [];
    private List<GroupChoice> _groups = [];

    public GroupsView() => InitializeComponent();

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        await Phone.RunAsync(PhoneStatus, LoadPhonesAsync);
    }

    private string WatchedPath => "/api/v1/whatsapp/groups/watched?phone=" + Uri.EscapeDataString(SelectedPhone);

    private string SelectedPhone => Phone.SelectedItem as string ?? throw new ApiException("Escolha um número");

    private async Task<string> LoadPhonesAsync()
    {
        var connected = await App.Api.GetAsync<List<WhatsAppConnection>>("/api/v1/whatsapp/connections");
        var watching = await App.Api.GetAsync<List<string>>("/api/v1/whatsapp/groups/watched-phones");
        List<string> phones = [.. connected.Select(c => c.Phone).Union(watching)];
        // Trocar a lista recarrega os grupos e perderia uma seleção ainda não salva.
        if (!phones.SequenceEqual(_phones))
        {
            var selected = Phone.SelectedItem as string;
            Phone.ItemsSource = _phones = phones;
            Phone.SelectedItem = phones.Contains(selected!) ? selected : phones.FirstOrDefault();
        }
        return phones.Count == 0 ? "Nenhum número: conecte um na aba WhatsApp" : "";
    }

    private void PhoneChanged(object? sender, SelectionChangedEventArgs e)
    {
        List.ItemsSource = _groups = [];
        if (Phone.SelectedItem is not null) Refresh(null, null);
    }

    private async Task<string> LoadGroupsAsync()
    {
        // Os monitorados vêm antes e aparecem mesmo com o número desconectado, quando a segunda chamada falha.
        var watched = await App.Api.GetAsync<List<WatchedGroup>>(WatchedPath);
        List.ItemsSource = _groups = [.. watched.Select(w => new GroupChoice(w.GroupJid, w.GroupName, true))];
        var joined = await App.Api.GetAsync<List<Group>>("/api/v1/whatsapp/groups?phone=" + Uri.EscapeDataString(SelectedPhone));
        var known = watched.Select(w => w.GroupJid).ToHashSet();
        List.ItemsSource = _groups = [.. _groups, .. joined.Where(g => !known.Contains(g.Jid)).OrderBy(g => g.Name).Select(g => new GroupChoice(g.Jid, g.Name, false))];
        return $"{_groups.Count} grupo(s), {watched.Count} monitorado(s)";
    }

    private async void Refresh(object? sender, RoutedEventArgs? e) => await GroupsArea.RunAsync(Status, LoadGroupsAsync);

    private async void Save(object? sender, RoutedEventArgs e) =>
        await GroupsArea.RunAsync(Status, async () =>
        {
            var selected = _groups.Where(g => g.Watched).Select(g => new Group(g.Jid, g.Name)).ToList();
            await App.Api.SendAsync(HttpMethod.Put, WatchedPath, new { Groups = selected });
            return $"Monitorando {selected.Count} grupo(s)";
        });

    private async void UnwatchAll(object? sender, RoutedEventArgs e)
    {
        if (!await this.ConfirmAsync("Parar de monitorar todos os grupos deste número?", "Parar tudo")) return;
        await GroupsArea.RunAsync(Status, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Delete, WatchedPath);
            return await LoadGroupsAsync();
        });
    }

    private async void Flush(object? sender, RoutedEventArgs e) =>
        await BufferCard.RunAsync(BufferStatus, async () =>
            $"{(await App.Api.SendAsync<FlushResult>(HttpMethod.Post, "/api/v1/whatsapp/groups/flush")).ItemsProcessed} mensagem(ns) processada(s)");

    private async void ShowBuffer(object? sender, RoutedEventArgs e) =>
        await BufferCard.RunAsync(BufferStatus, async () =>
        {
            var status = await App.Api.GetAsync<FlushStatus>("/api/v1/whatsapp/groups/status");
            var last = status.LastRun is { } run ? $"Último processamento: {run.LocalDateTime:g}, {status.LastCount} item(ns)." : "Nenhum processamento ainda.";
            return $"{status.PendingCount} pendente(s). {last}" + (string.IsNullOrEmpty(status.LastError) ? "" : $" Erro: {status.LastError}");
        });
}
