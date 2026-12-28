using System.Globalization;
using System.Net;
using System.Net.Http.Headers;

namespace TotalWarModTool.Updates;

/// <summary>Outcome of the search for a new release.</summary>
public enum UpdateCheckStatus
{
    /// <summary>The installed version is the latest (or there is no release at all yet).</summary>
    UpToDate,

    UpdateAvailable,

    /// <summary>See <see cref="UpdateCheckResult.Problem"/>.</summary>
    Failed,
}

/// <summary>Why a search failed.</summary>
public enum UpdateCheckProblem { None, Network, HttpStatus, Unreadable }

/// <summary>Detail is for the log: the status code or the message of the error.</summary>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status, ReleaseInfo? Release = null, UpdateCheckProblem Problem = UpdateCheckProblem.None, string? Detail = null);

/// <summary>
/// Asks for the latest release of a public GitHub repository (<c>GET /repos/{repo}/releases/latest</c>, without sign-in) and compares
/// it with the installed version. Sends no user data beyond the usual HTTP request.
/// </summary>
public sealed class UpdateChecker(HttpClient client, string repository)
{
    /// <summary>Throws only OperationCanceledException, and only when the caller cancelled.</summary>
    public async Task<UpdateCheckResult> CheckAsync(AppVersion installed, CancellationToken cancellation)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("TotalWarModTool", installed.ToString()));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await client.SendAsync(request, cancellation).ConfigureAwait(false);

            // No release published yet: not an error, there is simply nothing newer.
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate);
            }

            if (!response.IsSuccessStatusCode)
            {
                return Failed(UpdateCheckProblem.HttpStatus, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
            }

            // Bytes, not a string: a wrong charset in the answer would make ReadAsStringAsync throw.
            var json = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
            var release = ReleaseParser.Parse(json);
            if (release is null)
            {
                return Failed(UpdateCheckProblem.Unreadable);
            }

            return new UpdateCheckResult(release.Version > installed ? UpdateCheckStatus.UpdateAvailable : UpdateCheckStatus.UpToDate, release);
        }
        // UnauthorizedAccessException: a file of the local feed. An OperationCanceledException without the caller's wish is a timeout.
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            return Failed(UpdateCheckProblem.Network, ex.Message);
        }
    }

    private static UpdateCheckResult Failed(UpdateCheckProblem problem, string? detail = null) =>
        new(UpdateCheckStatus.Failed, Problem: problem, Detail: detail);
}

/// <summary>Decides whether the automatic search at startup shall run.</summary>
public static class UpdateSchedule
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    public static bool IsDue(DateTimeOffset? lastCheck, DateTimeOffset now) =>
        lastCheck is null || now - lastCheck.Value >= Interval || lastCheck.Value > now;

    /// <summary>Whether the user does not want to hear of this version at startup. A text that is no version skips nothing.</summary>
    public static bool IsSkipped(AppVersion found, string? skipped) => AppVersion.TryParse(skipped, out var version) && found <= version;
}
