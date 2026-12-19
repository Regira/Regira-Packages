namespace Regira.IO.Storage.GitHub;

public class GitHubOptions
{
    /// <summary>
    /// The URI of the GitHub repository where content will be stored, in the format "https://api.github.com/repos/{owner}/{repo}". This is required and must be a valid GitHub API endpoint for repository contents.
    /// </summary>
    public string Uri { get; set; } = null!;
    /// <summary>
    /// Optional personal access token or other authentication key to use for GitHub API requests. If not specified, unauthenticated requests will be made, which may be subject to stricter rate limits.
    /// </summary>
    public string? Key { get; set; }
    /// <summary>
    /// Optional user agent string to use for GitHub API requests. If not specified, the name of the executing assembly will be used as the user agent.
    /// </summary>
    public string? UserAgent { get; set; }
    /// <summary>
    /// The branch <c>Save</c>, <c>Move</c> and <c>Delete</c> commit to ("main" by default). Reads take the repository's
    /// default branch; <c>GitHubService.WithRef</c> reads and writes another ref.
    /// </summary>
    public string Branch { get; set; } = "main";
    /// <summary>
    /// Optional commit message to use when saving content. If not specified, a default message will be used.
    /// </summary>
    public string? CommitMessage { get; set; }
    /// <summary>
    /// Optional path within the repository where the content will be stored. If not specified, content will be stored at the root of the repository.
    /// </summary>
    public string? ContentPath { get; set; }
    /// <summary>
    /// Refuses an identifier that addresses a path outside <see cref="ContentPath"/>, through <c>../</c>, say (default).
    /// Without the check a request follows the identifier's dot segments, out of the content path and up to the API's root.
    /// </summary>
    public bool Contained { get; set; } = true;
    /// <summary>
    /// Lets a read name the branch, tag or commit it reads from at the end of its identifier, as <c>?ref={ref}</c>
    /// (default <c>false</c>): <c>Exists</c>, <c>GetBytes</c>, <c>GetStream</c>, <c>GetInfo</c> and a <c>List</c> folder,
    /// whose file and folder identifiers then carry the same <c>?ref=</c>, the ref escaped (<c>?ref=feature%2Fx</c>). Any ref the token can read is then open to whoever chooses the
    /// identifier, history included. Writes never take a ref from an identifier.
    /// Off, an identifier holding a <c>?</c> is refused with <see cref="UnauthorizedAccessException"/> before any request.
    /// </summary>
    public bool AllowRefInIdentifier { get; set; }
}
