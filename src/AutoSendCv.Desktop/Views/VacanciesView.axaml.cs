using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AutoSendCv.Desktop.Views;

public partial class VacanciesView : UserControl
{
    public VacanciesView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh(null, null);
    }

    private async Task<string> LoadAsync()
    {
        var vacancies = await App.Api.GetAsync<List<Vacancy>>("/api/v1/vacancies");
        List.ItemsSource = vacancies;
        return $"{vacancies.Count} vaga(s)";
    }

    private async void Refresh(object? sender, RoutedEventArgs? e) => await this.RunAsync(Status, LoadAsync);

    private async void Delete(object? sender, RoutedEventArgs e)
    {
        var vacancy = (Vacancy)((Button)sender!).DataContext!;
        await this.RunAsync(Status, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Delete, "/api/v1/vacancies/" + Uri.EscapeDataString(vacancy.Id));
            return await LoadAsync();
        });
    }

    private async void Clear(object? sender, RoutedEventArgs e)
    {
        if (!await this.ConfirmAsync("Remover todas as vagas do banco?", "Limpar todas")) return;
        await this.RunAsync(Status, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Post, "/api/v1/vacancies/clear");
            return await LoadAsync();
        });
    }
}
