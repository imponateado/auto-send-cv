using Avalonia;

namespace AutoSendCv.Desktop;

public static class Program
{
    /// <summary>Aceita a URL do servidor como argumento; sem ele, vale a última usada.</summary>
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
