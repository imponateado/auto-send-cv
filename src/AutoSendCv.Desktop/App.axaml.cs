using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace AutoSendCv.Desktop;

public class App : Application
{
    // O /match responde só depois da LLM, com prazo de 10 minutos no servidor: o padrão de 100 s cortaria antes.
    public static ApiClient Api { get; set; } = new(new HttpClient { Timeout = TimeSpan.FromMinutes(11) });

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.Args is not [var url, ..] || !Api.TrySetBaseUrl(url)) Api.TrySetBaseUrl(Settings.LoadUrl());
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
