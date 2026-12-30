namespace AutoSendCv.Desktop;

/// <summary>A última URL de servidor usada, na pasta de configuração do usuário.</summary>
internal static class Settings
{
    private static readonly string UrlFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "AutoSendCv", "server-url.txt");

    public static string LoadUrl()
    {
        try
        {
            return File.ReadAllText(UrlFile).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    public static void SaveUrl(string url)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UrlFile)!);
            File.WriteAllText(UrlFile, url);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Só a conveniência se perde: a URL continua valendo até fechar o app.
        }
    }
}
