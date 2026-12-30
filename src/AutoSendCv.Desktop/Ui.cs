using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AutoSendCv.Desktop;

internal static class Ui
{
    public static void Show(this TextBlock status, string text, string kind = "")
    {
        status.Classes.Set("error", kind == "error");
        status.Classes.Set("success", kind == "success");
        status.Text = text;
    }

    /// <summary>
    /// Roda a ação com a área desabilitada, para um clique duplo não repetir o pedido, e mostra em
    /// <paramref name="status"/> o texto devolvido ou o erro.
    /// </summary>
    public static async Task RunAsync(this Control area, TextBlock status, Func<Task<string>> action)
    {
        if (!area.IsEnabled) return;
        area.IsEnabled = false;
        status.Show("Carregando...");
        try
        {
            status.Show(await action(), "success");
        }
        catch (Exception e)
        {
            status.Show(e.Message, "error");
        }
        finally
        {
            area.IsEnabled = true;
        }
    }

    public static async Task<bool> ConfirmAsync(this Control owner, string question, string action)
    {
        var yes = new Button { Content = action, Classes = { "danger" } };
        var no = new Button { Content = "Cancelar", IsCancel = true, IsDefault = true };
        var dialog = new Window
        {
            Title = "Confirmar",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new(20),
                Spacing = 20,
                Children =
                {
                    new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } },
                },
            },
        };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>((Window)TopLevel.GetTopLevel(owner)!);
    }

    /// <summary>Nome e conteúdo em base64 do PDF escolhido, ou null se a escolha foi cancelada.</summary>
    public static async Task<(string Name, string Base64)?> PickPdfAsync(Control owner)
    {
        var files = await TopLevel.GetTopLevel(owner)!.StorageProvider.OpenFilePickerAsync(new() { Title = "Currículo", FileTypeFilter = [FilePickerFileTypes.Pdf] });
        if (files is not [var file, ..]) return null;
        await using var stream = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return (file.Name, Convert.ToBase64String(buffer.ToArray()));
    }
}
