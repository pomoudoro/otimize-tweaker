using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Lunyx.App;

public sealed record UpdateInfo(Version? LatestVersion, string Tag, string Url, bool IsNewer)
{
    public string Summary => IsNewer
        ? $"Nova versão {Tag} disponível."
        : $"Você já está na versão mais recente ({Tag}).";
}

/// <summary>
/// Verificação manual de atualizações via GitHub Releases. Só roda quando o usuário
/// clica; nenhum dado do PC é enviado — apenas a requisição HTTP padrão.
/// </summary>
public static class UpdateCheckService
{
    public const string Repository = "pomoudoro/otimize-tweaker";
    private const string LatestReleaseUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";

    public static string CurrentVersionTag =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static async Task<UpdateInfo?> CheckAsync(HttpClient? client = null, CancellationToken cancellationToken = default)
    {
        var ownsClient = client is null;
        client ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Lunyx", CurrentVersionTag));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseLatestRelease(json, CurrentVersionTag);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Falha ao verificar atualizações: " + ex.Message);
            return null;
        }
        finally
        {
            if (ownsClient) client.Dispose();
        }
    }

    public static UpdateInfo? ParseLatestRelease(string json, string currentVersion)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagValue) ? tagValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag)) return null;
            var url = root.TryGetProperty("html_url", out var urlValue) ? urlValue.GetString() ?? "" : "";
            var latest = ParseVersion(tag);
            return new UpdateInfo(latest, tag, url, IsNewerThan(currentVersion, latest));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsNewerThan(string currentVersion, Version? latest) =>
        latest is not null && latest > ParseVersion(currentVersion);

    public static Version? ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().TrimStart('v', 'V');
        return Version.TryParse(normalized, out var version) ? version : null;
    }
}
