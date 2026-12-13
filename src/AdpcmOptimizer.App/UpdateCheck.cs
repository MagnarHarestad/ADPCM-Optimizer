using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace AdpcmOptimizer.App;

/// <summary>
/// This build's version, and whether a newer one is out: this version against the latest
/// published GitHub release - the same one the website shows and offers for download. Drafts are
/// not seen.
/// </summary>
internal static class UpdateCheck
{
    public const string Website = "https://magnarharestad.github.io/ADPCM-Optimizer/";
    public const string Releases = "https://github.com/MagnarHarestad/ADPCM-Optimizer/releases";

    private const string LatestRelease = "https://api.github.com/repos/MagnarHarestad/ADPCM-Optimizer/releases/latest";

    /// <summary>The version this build was stamped with - the app's csproj, or the tag's when
    /// tools/Release.ps1 builds a release.</summary>
    public static Version Current { get; } = Normalise(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0));

    // After Current, which the client's User-Agent names: static fields start in the order written.
    private static readonly HttpClient Http = CreateClient();

    /// <summary>The app and its version, as the title bar and About give it: ADPCM Optimizer v2.0.</summary>
    public static string Product => $"ADPCM Optimizer {Describe(Current)}";

    /// <summary>The latest release, when it is newer than this build; null when it is not, or when
    /// there is no answer - offline, or GitHub busy - which is no reason to bother anyone.</summary>
    public static async Task<Release?> NewerReleaseAsync(CancellationToken cancel = default)
    {
        var latest = await LatestAsync(cancel);
        return latest is not null && latest.Version > Current ? latest : null;
    }

    /// <summary>The latest published release, or null when GitHub does not answer.</summary>
    public static async Task<Release?> LatestAsync(CancellationToken cancel = default)
    {
        try
        {
            using var response = await Http.GetAsync(LatestRelease, cancel);
            if (!response.IsSuccessStatusCode)
                return null;

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            var root = json.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            string page = root.TryGetProperty("html_url", out var url) ? url.GetString() ?? Releases : Releases;
            return Version.TryParse(tag.TrimStart('v', 'V').Split('-')[0], out var version)
                ? new Release(Normalise(version), page)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"2.0" and "2.0.0.0" are the same version; <see cref="Version"/> says otherwise.</summary>
    private static Version Normalise(Version v) =>
        new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>A version as the releases name it: v2.0, not 2.0.0.0.</summary>
    public static string Describe(Version v) =>
        "v" + (v.Revision > 0 ? v.ToString(4) : v.Build > 0 ? v.ToString(3) : v.ToString(2));

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // GitHub's API turns away requests that do not say who they are.
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ADPCM-Optimizer", Describe(Current)[1..]));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    public sealed record Release(Version Version, string Page)
    {
        public string Name => Describe(Version);
    }
}
