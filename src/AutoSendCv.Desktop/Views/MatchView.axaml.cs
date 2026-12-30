using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AutoSendCv.Desktop.Views;

public partial class MatchView : UserControl
{
    private string? _matchPdf;
    private string? _candidatePdf;
    private DefaultMessage? _default;

    public MatchView() => InitializeComponent();

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RefreshHistory(null, null);
        // Só até carregar uma vez: recarregar ao trocar de aba apagaria uma mensagem ainda não salva.
        if (_default is null) await CandidateCard.RunAsync(CandidateStatus, LoadCandidatesAsync);
    }

    // ---------- Match avulso ----------
    private async void PickMatchFile(object? sender, RoutedEventArgs e) =>
        await MatchCard.RunAsync(MatchStatus, async () =>
        {
            if (await Ui.PickPdfAsync(this) is { } pdf) (MatchFile.Text, _matchPdf) = pdf;
            return "";
        });

    private async void RunMatch(object? sender, RoutedEventArgs e)
    {
        await MatchCard.RunAsync(MatchStatus, async () =>
        {
            var result = await App.Api.SendAsync<MatchResult>(HttpMethod.Post, "/api/v1/match", new
            {
                FileBase64 = _matchPdf ?? throw new ApiException("Escolha um arquivo PDF"),
                CandidateEmail = MatchEmail.Text?.Trim(),
                CandidatePhone = MatchPhone.Text?.Trim(),
            });
            return $"{result.Matches.Count} match(es) em {result.DurationMs / 1000.0:F1} s. Os detalhes estão no histórico, abaixo.";
        });
        RefreshHistory(null, null);
    }

    // ---------- Currículo salvo ----------
    private async Task<string> LoadCandidatesAsync()
    {
        var fallback = await App.Api.GetAsync<DefaultMessage>("/api/v1/candidates/default-message");
        var candidates = await App.Api.GetAsync<List<Candidate>>("/api/v1/candidates");
        _default = fallback;
        Variables.Text = "Variáveis: " + string.Join(' ', fallback.Variables);
        var selected = (Profile.SelectedItem as Candidate)?.Id;
        Candidates.ItemsSource = candidates;
        Profile.ItemsSource = candidates;
        Profile.SelectedItem = candidates.Find(c => c.Id == selected) ?? candidates.FirstOrDefault();
        ShowPreview();
        return candidates.Count == 0 ? "Nenhum currículo salvo" : "";
    }

    private async void PickCandidateFile(object? sender, RoutedEventArgs e) =>
        await CandidateCard.RunAsync(CandidateStatus, async () =>
        {
            if (await Ui.PickPdfAsync(this) is { } pdf) (CandidateFile.Text, _candidatePdf) = pdf;
            return "";
        });

    private async void SaveCandidate(object? sender, RoutedEventArgs e) =>
        await CandidateCard.RunAsync(CandidateStatus, async () =>
        {
            if (_candidatePdf is null) throw new ApiException("Escolha um arquivo PDF");
            var (email, phone) = (CandidateEmail.Text?.Trim() ?? "", CandidatePhone.Text?.Trim() ?? "");
            if (email == "" && phone == "") throw new ApiException("Informe ao menos o e-mail ou o telefone");
            await App.Api.SendAsync(HttpMethod.Post, "/api/v1/candidates",
                new { FileBase64 = _candidatePdf, Email = email, Phone = phone, Active = CandidateActive.IsChecked == true });
            await LoadCandidatesAsync();
            return "Currículo salvo";
        });

    private async void DeleteCandidate(object? sender, RoutedEventArgs e)
    {
        var candidate = (Candidate)((Button)sender!).DataContext!;
        if (!await this.ConfirmAsync($"Deletar o currículo salvo de {candidate.Id}?", "Deletar")) return;
        await CandidateCard.RunAsync(CandidateStatus, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Delete, "/api/v1/candidates/" + Uri.EscapeDataString(candidate.Id));
            return await LoadCandidatesAsync();
        });
    }

    // ---------- Mensagem ----------
    private void ProfileChanged(object? sender, SelectionChangedEventArgs e)
    {
        var candidate = Profile.SelectedItem as Candidate;
        CandidateName.Text = candidate?.CandidateName;
        CandidateContact.Text = candidate?.CandidateContact;
        MessageText.Text = candidate?.MessageTemplate;
    }

    private void MessageChanged(object? sender, TextChangedEventArgs e) => ShowPreview();

    private void ShowPreview()
    {
        var template = string.IsNullOrEmpty(MessageText.Text) ? _default?.Template ?? "" : MessageText.Text;
        Preview.Text = RenderPreview(template, CandidateName.Text ?? "", CandidateContact.Text ?? "", DateTime.Now.Hour);
    }

    internal static string RenderPreview(string template, string name, string contact, int hour) => template
        .Replace("{saudacao}", hour is < 5 or >= 18 ? "Boa noite" : hour < 12 ? "Bom dia" : "Boa tarde")
        .Replace("{vaga}", "à vaga de Analista Administrativo")
        .Replace("{cargo}", "Analista Administrativo")
        .Replace("{nome}", name)
        .Replace("{contato}", contact);

    private void DefaultMessageText(object? sender, RoutedEventArgs e) => MessageText.Text = "";

    private async void SaveMessage(object? sender, RoutedEventArgs e) =>
        await MessageCard.RunAsync(MessageStatus, async () =>
        {
            if (Profile.SelectedItem is not Candidate candidate) throw new ApiException("Salve um currículo antes");
            await App.Api.SendAsync(HttpMethod.Put, $"/api/v1/candidates/{Uri.EscapeDataString(candidate.Id)}/message",
                new { CandidateName = CandidateName.Text, CandidateContact = CandidateContact.Text, MessageTemplate = MessageText.Text });
            await LoadCandidatesAsync();
            return "Mensagem salva";
        });

    // ---------- Histórico ----------
    private async Task<string> LoadHistoryAsync()
    {
        var records = await App.Api.GetAsync<List<MatchRecord>>("/api/v1/matches");
        History.ItemsSource = records.OrderByDescending(r => r.CreatedAt).ToList();
        return records.Count == 0 ? "Nenhum match no histórico" : "";
    }

    private async void RefreshHistory(object? sender, RoutedEventArgs? e) => await HistoryCard.RunAsync(HistoryStatus, LoadHistoryAsync);

    private async void DeleteMatch(object? sender, RoutedEventArgs e)
    {
        var record = (MatchRecord)((Button)sender!).DataContext!;
        await HistoryCard.RunAsync(HistoryStatus, async () =>
        {
            await App.Api.SendAsync(HttpMethod.Delete, "/api/v1/matches/" + Uri.EscapeDataString(record.Id));
            return await LoadHistoryAsync();
        });
    }
}
