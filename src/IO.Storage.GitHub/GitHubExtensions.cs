namespace Regira.IO.Storage.GitHub;

public static class GitHubExtensions
{
    /// <summary>
    /// The raw download address of a contents API address (<c>https://api.github.com/repos/{owner}/{repo}/contents/{path}</c>),
    /// on the ref its <c>?ref=</c> names, or <paramref name="defaultBranch"/> when it names none.
    /// </summary>
    /// <exception cref="ArgumentException">The address names no ref and no <paramref name="defaultBranch"/> is given; or the ref is not a git ref name.</exception>
    public static string ToDownloadUri(this string gitUrl, string? folder = null, string? defaultBranch = null)
    {
        var parts = gitUrl.Split('?', 2);
        var address = parts[0];
        var gitSegments = address
            .Substring("https://api.github.com/repos/".Length)// to be replaced below
            .Split("/".ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
        var owner = gitSegments.First();
        var repo = gitSegments.Skip(1).First();
        // Extract full repo-relative path from the URL rather than using the caller-supplied folder,
        // because folder is Root-relative and would be missing the ContentPath prefix.
        const string contentsMarker = "/contents/";
        var contentsIdx = address.IndexOf(contentsMarker, StringComparison.OrdinalIgnoreCase);
        var file = contentsIdx >= 0
            ? address.Substring(contentsIdx + contentsMarker.Length)
            : $"{folder}/{gitSegments.Last()}".TrimStart('/');

        var branch = RefOf(parts.Length > 1 ? parts[1] : null);
        if (string.IsNullOrEmpty(branch))
            branch = defaultBranch;
        if (string.IsNullOrEmpty(branch))
            throw new ArgumentException($"'{gitUrl}' names no ref (?ref=) and no {nameof(defaultBranch)} is given.", nameof(gitUrl));
        if (!IsRefName(branch))
            throw new ArgumentException($"'{branch}' is not a git ref name.", nameof(gitUrl));

        // the ref's segments become path segments of the download address, each escaped
        var refPath = string.Join("/", branch.Split('/').Select(Uri.EscapeDataString));
        return $"https://raw.githubusercontent.com/{owner}/{repo}/{refPath}/{file}";
    }

    // the value of the query's ref parameter, percent-decoded (a + is a plus, as in a ref name)
    private static string? RefOf(string? query)
        => query?.Split('&')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && p[0] == "ref")
            .Select(p => Uri.UnescapeDataString(p[1]))
            .FirstOrDefault();

    // git's ref name rules (git check-ref-format)
    internal static bool IsRefName(string gitRef)
        => !gitRef.StartsWith('/') && !gitRef.EndsWith('/') && !gitRef.EndsWith('.')
           && gitRef != "@"
           && !gitRef.Contains("..", StringComparison.Ordinal)
           && !gitRef.Contains("//", StringComparison.Ordinal)
           && !gitRef.Contains("@{", StringComparison.Ordinal)
           && !gitRef.Any(c => c < 0x20 || c == 0x7F || " ~^:?*[\\".Contains(c))
           && gitRef.Split('/').All(s => !s.StartsWith('.') && !s.EndsWith(".lock", StringComparison.Ordinal));
}
