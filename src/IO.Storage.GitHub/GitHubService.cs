using Regira.IO.Storage.Abstractions;
using Regira.IO.Storage.Utilities;
using Regira.Serializing.Abstractions;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Regira.IO.Storage.GitHub;

/// <summary>
/// Based on https://docs.github.com/en/rest/repos/contents?apiVersion=2022-11-28
/// </summary>
/// <remarks>
/// An identifier is a path below <see cref="Root"/> and nothing else: one holding a <c>?</c> is refused with
/// <see cref="UnauthorizedAccessException"/> before any request, unless <see cref="GitHubOptions.AllowRefInIdentifier"/>
/// lets a read name its ref. <see cref="WithRef"/> addresses another branch, tag or commit from code.
/// </remarks>
public class GitHubService : IFileService
{
    private readonly GitHubCommunicator communicator;
    private readonly ISerializer serializer;
    // the ref this instance reads from and writes to; null: reads take the repository's default branch, writes Branch
    private readonly string? _ref;

    public GitHubService(GitHubCommunicator communicator, ISerializer serializer)
        : this(communicator, serializer, null, new ConcurrentDictionary<string, string>())
    {
    }
    private GitHubService(GitHubCommunicator communicator, ISerializer serializer, string? gitRef, ConcurrentDictionary<string, string> shaCache)
    {
        this.communicator = communicator;
        this.serializer = serializer;
        _ref = gitRef;
        _shaCache = shaCache;
    }

    public string Root => communicator.Root;

    /// <summary>
    /// A service on the same repository and content path that reads <paramref name="gitRef"/> (a branch, a tag or a
    /// commit sha) and commits its writes to it, which GitHub accepts for a branch only.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="gitRef"/> is not a valid git ref name</exception>
    public GitHubService WithRef(string gitRef)
    {
        if (!IsValidRef(gitRef))
        {
            throw new ArgumentException($"'{gitRef}' is not a valid git ref name.", nameof(gitRef));
        }
        return new GitHubService(communicator, serializer, gitRef, _shaCache);
    }

    // GitHub's contents API is eventually consistent: a GET right after a write can
    // still 404 (or serve the pre-write blob), which used to make GetFileSha return
    // null and break the next write (update -> 422 "sha wasn't supplied"; delete ->
    // silent no-op). Writes return the authoritative new SHA, so cache it per
    // (branch, path) and prefer it over the racy read-back.
    private readonly ConcurrentDictionary<string, string> _shaCache;

    public async Task<bool> Exists(string identifier)
    {
        var uri = GetAbsoluteUri(identifier);
        var response = await communicator.GetAsync(uri);
        return response.IsSuccessStatusCode;
    }
    public async Task<byte[]?> GetBytes(string identifier)
    {
        var uri = GetAbsoluteUri(identifier);
        var response = await communicator.GetAsync(uri);
        if (!response.IsSuccessStatusCode)
            return null;
        var json = await response.Content.ReadAsStringAsync();
        var item = serializer.Deserialize<GitHubItem>(json);
        if (item?.Content == null)
            return null;
        // the contents API leaves out the content of a file over 1 MB ("encoding": "none"); its blob holds it
        if (item.Content.Length == 0 && item.Size > 0)
            return await GetBlob(item.Sha);
        return Convert.FromBase64String(item.Content.Replace("\n", ""));
    }
    public async Task<Stream?> GetStream(string identifier)
    {
        var bytes = await GetBytes(identifier);
        return bytes != null ? new MemoryStream(bytes) : null;
    }
    /// <inheritdoc />
    /// <remarks>The contents API gives a file's size but no time, so <see cref="StoredFileInfo.LastModified"/> is <c>null</c>.</remarks>
    public async Task<StoredFileInfo?> GetInfo(string identifier)
    {
        var uri = GetAbsoluteUri(identifier);
        var response = await communicator.GetAsync(uri);
        if (!response.IsSuccessStatusCode)
            return null;
        var json = await response.Content.ReadAsStringAsync();
        // a folder answers with the list of its items
        if (json.TrimStart().StartsWith('['))
            return null;
        var item = serializer.Deserialize<GitHubItem>(json);
        return item?.Type == GitHubItemType.File ? new StoredFileInfo(item.Size, null) : null;
    }
    /// <inheritdoc />
    /// <remarks>
    /// An entry is addressed by the name the repository stores, escaped as one path segment: a <c>?</c>, <c>#</c>,
    /// <c>%</c> or <c>\</c> in a name is written <c>%3F</c>, <c>%23</c>, <c>%25</c> or <c>%5C</c>, so every entry
    /// listed reads, lists and deletes that entry and no other. An entry named <c>.</c>, <c>..</c> or nothing, which git
    /// does not store, is left out.
    /// </remarks>
    public Task<IEnumerable<string>> List(FileSearchObject? so = null)
    {
        var (folder, gitRef) = ParseIdentifier(so?.FolderUri ?? string.Empty, write: false);
        return List(so, PathUri(folder), gitRef);
    }
    // gitRef: the ref an identifier named, which every identifier listed carries on, so it reads from the same ref
    private async Task<IEnumerable<string>> List(FileSearchObject? so, Uri folder, string? gitRef)
    {
        var response = await communicator.GetAsync(ReadUri(folder, gitRef ?? _ref));
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return [];
        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsStringAsync();
        var items = serializer.Deserialize<GitHubItem[]>(content)!;

        // every entry is addressed from this folder's own address and the entry's name, never from an address the
        // answer gives
        var folderIdentifier = IdentifierOf(folder);
        var refQuery = gitRef != null ? $"?ref={Uri.EscapeDataString(gitRef)}" : string.Empty;
        var files = new List<string>();
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.Name) || item.Name is "." or "..")
            {
                continue;
            }
            var identifier = folderIdentifier.Length > 0 ? $"{folderIdentifier}/{EscapeName(item.Name)}" : EscapeName(item.Name);
            if (item.Type == GitHubItemType.Dir)
            {
                if (so == null || so.Type == FileEntryTypes.All || so.Type == FileEntryTypes.Directories)
                {
                    if (so?.Extensions == null)
                    {
                        // a folder is listed as its address; one outside Root (not Contained) is that already
                        var folderAddress = identifier.Contains("://", StringComparison.Ordinal) ? identifier : FileNameUtility.GetUri(identifier, Root);
                        files.Add($"{folderAddress}/{refQuery}");
                    }
                }
                if (so?.Recursive == true)
                {
                    var dirSo = new FileSearchObject
                    {
                        FolderUri = identifier,
                        Type = so.Type,
                        Extensions = so.Extensions,
                        Recursive = true
                    };
                    var dirFiles = await List(dirSo, PathUri(identifier), gitRef);
                    files.AddRange(dirFiles);
                }
            }

            if (item.Type == GitHubItemType.File)
            {
                if (so == null || so.Type == FileEntryTypes.All || so.Type == FileEntryTypes.Files)
                {
                    if (so == null || (so.Extensions?.Count ?? 0) == 0 || so.Extensions?.Any(e => item.Name.EndsWith(e, StringComparison.InvariantCultureIgnoreCase)) == true)
                    {
                        files.Add(identifier + refQuery);
                    }
                }
            }
        }

        return files;
    }
#if NET10_0_OR_GREATER
    public async IAsyncEnumerable<string> ListAsync(FileSearchObject? so = null)
    {
        foreach (var identifier in await List(so))
        {
            yield return identifier;
        }
    }
#endif

    /// <summary>
    /// The address a read of <paramref name="identifier"/> goes to: below <see cref="Root"/>, with a <c>?ref=</c> query
    /// for the ref this instance or, with <see cref="GitHubOptions.AllowRefInIdentifier"/>, the identifier names.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">
    /// Contained, the address leaves <see cref="Root"/>; or the identifier holds a query this service does not accept.
    /// </exception>
    public string GetAbsoluteUri(string identifier)
    {
        var (path, gitRef) = ParseIdentifier(identifier, write: false);
        return ReadUri(PathUri(path), gitRef ?? _ref);
    }
    // the path's address, contained: built once, so the address checked is the address every request sends, with the
    // whitespace at its ends trimmed as a URL is; a # is part of a file's name, where a URL would read it as the start
    // of a fragment and request a shorter name
    private Uri PathUri(string path)
    {
        var uri = new Uri(FileNameUtility.GetUri(path, Root).Replace("#", "%23"));
        if (communicator.Contained)
        {
            UrlPath.EnsureContained(uri, communicator.RootUri);
        }
        return uri;
    }
    // a read's address: the path's address, with the ref added as its query
    private static string ReadUri(Uri address, string? gitRef)
        => gitRef == null ? WriteUri(address) : $"{WriteUri(address)}?ref={Uri.EscapeDataString(gitRef)}";
    private static string WriteUri(Uri address) => address.GetLeftPart(UriPartial.Path);
    // the identifier of a folder's address: its path below Root, or the address itself where it lies outside
    private string IdentifierOf(Uri address)
    {
        var root = WriteUri(communicator.RootUri).TrimEnd('/') + "/";
        var path = WriteUri(address);
        return path.StartsWith(root, StringComparison.Ordinal) ? path[root.Length..].TrimEnd('/')
            : path.TrimEnd('/') + "/" == root ? string.Empty
            : path.TrimEnd('/');
    }
    // a name the repository stores, as one path segment of an address: escaped, it adds no query, fragment, separator
    // or dot segment; the characters a path takes as they are stay readable
    internal static string EscapeName(string name)
    {
        var escaped = Uri.EscapeDataString(name);
        foreach (var c in "!$&'()*,;=@")
        {
            escaped = escaped.Replace(Uri.EscapeDataString(c.ToString()), c.ToString());
        }
        return escaped;
    }

    /// <summary>
    /// The path an identifier names and the ref it reads from, which only <see cref="GitHubOptions.AllowRefInIdentifier"/>
    /// lets it carry: as <c>?ref={ref}</c>, once, and only for a read.
    /// </summary>
    private (string Path, string? Ref) ParseIdentifier(string identifier, bool write)
    {
        var index = identifier.IndexOf('?');
        if (index < 0)
        {
            return (identifier, null);
        }
        var path = identifier[..index];
        var query = identifier[(index + 1)..];
        if (!communicator.AllowRefInIdentifier)
        {
            throw new UnauthorizedAccessException(
                $"Identifier '{identifier}' holds a query: a GitHub storage identifier is a path. Address another branch, tag or commit " +
                $"through {nameof(GitHubService)}.{nameof(WithRef)}, or let a read name its ref with {nameof(GitHubOptions)}.{nameof(GitHubOptions.AllowRefInIdentifier)}.");
        }
        if (write)
        {
            throw new UnauthorizedAccessException(
                $"Identifier '{identifier}' names a ref in a write: {nameof(GitHubOptions)}.{nameof(GitHubOptions.AllowRefInIdentifier)} covers reads only. " +
                $"Commit to another branch through {nameof(GitHubService)}.{nameof(WithRef)} or {nameof(GitHubOptions)}.{nameof(GitHubOptions.Branch)}.");
        }
        // the ref as written, or escaped as List writes it (feature%2Fx), so a listed identifier keeps one folder separator
        var gitRef = query.StartsWith("ref=", StringComparison.Ordinal) ? Uri.UnescapeDataString(query["ref=".Length..]) : null;
        if (!IsValidRef(gitRef))
        {
            throw new UnauthorizedAccessException(
                $"Identifier '{identifier}' holds a query other than one ?ref= with a valid git ref name, the only one {nameof(GitHubOptions)}.{nameof(GitHubOptions.AllowRefInIdentifier)} accepts.");
        }
        return (path, gitRef);
    }

    // git's ref name rules (git check-ref-format), narrowed to characters that need no escaping: letters, digits, . _ - and /
    private static readonly Regex RefPattern = new(@"^[A-Za-z0-9_\-](?:[A-Za-z0-9._\-]|/(?=[A-Za-z0-9_\-]))*$", RegexOptions.CultureInvariant);
    internal static bool IsValidRef(string? gitRef)
        => !string.IsNullOrEmpty(gitRef)
           && gitRef.Length <= 255
           && RefPattern.IsMatch(gitRef)
           && !gitRef.Contains("..", StringComparison.Ordinal)
           && !gitRef.EndsWith('.')
           && !gitRef.EndsWith(".lock", StringComparison.Ordinal)
           && !gitRef.Contains("/.", StringComparison.Ordinal);
    public string GetIdentifier(string uri)
    {
        return FileNameUtility.GetRelativeUri(uri, Root);
    }
    public string? GetRelativeFolder(string identifier)
    {
        // opted in, an identifier may end in ?ref=: the folder is its path's
        var path = communicator.AllowRefInIdentifier ? identifier.Split('?', 2)[0] : identifier;
        return FileNameUtility.GetRelativeFolder(path, Root);
    }

    public async Task Move(string sourceIdentifier, string targetIdentifier)
    {
        // both are written: the source is deleted, so neither may name a ref
        ParseIdentifier(sourceIdentifier, write: true);
        ParseIdentifier(targetIdentifier, write: true);
        var bytes = await GetBytes(sourceIdentifier) ?? throw new FileNotFoundException($"Source not found: {sourceIdentifier}");
        await Save(targetIdentifier, bytes);
        await Delete(sourceIdentifier);
    }
    public async Task<string> Save(string identifier, byte[] bytes, string? contentType = null)
    {
        var (path, branch, address, key) = ResolveWrite(identifier);
        var uri = WriteUri(address);
        var content = Convert.ToBase64String(bytes);

        for (var attempt = 0; ; attempt++)
        {
            var sha = _shaCache.TryGetValue(key, out var cached) ? cached : await GetFileSha(address, branch);

            var body = new Dictionary<string, object?>
            {
                ["message"] = communicator.CommitMessage ?? $"update {path}",
                ["content"] = content,
                ["branch"] = branch
            };
            if (sha != null)
                body["sha"] = sha;

            var json = serializer.Serialize(body);
            var response = await communicator.PutAsync(uri, new StringContent(json, Encoding.UTF8, "application/json"));

            // The sha we sent is wrong: GitHub answers 409 (a cached sha outlived an external write) or
            // 422 (a required sha was missing because the read-back raced the previous write). Drop the
            // cache entry and retry once with a freshly fetched sha before surfacing the failure.
            if (IsShaConflict(response.StatusCode) && attempt == 0)
            {
                _shaCache.TryRemove(key, out _);
                continue;
            }

            // Any other failure (or a second conflict) is terminal — evict first so a stale sha can't
            // poison every later write to this path, then surface the error.
            if (!response.IsSuccessStatusCode)
            {
                _shaCache.TryRemove(key, out _);
                response.EnsureSuccessStatusCode();
            }

            var responseJson = await response.Content.ReadAsStringAsync();
            var newSha = serializer.Deserialize<GitHubWriteResponse>(responseJson)?.Content?.Sha;
            if (newSha != null)
                Cache(key, newSha);
            else
                _shaCache.TryRemove(key, out _); // response carried no sha — drop rather than keep a stale one

            return identifier;
        }
    }
    public async Task<string> Save(string identifier, Stream stream, string? contentType = null)
    {
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return await Save(identifier, ms.ToArray(), contentType);
    }
    public async Task Delete(string identifier)
    {
        var (path, branch, address, key) = ResolveWrite(identifier);
        var uri = WriteUri(address);

        for (var attempt = 0; ; attempt++)
        {
            var sha = _shaCache.TryGetValue(key, out var cached) ? cached : await GetFileSha(address, branch);
            if (sha == null)
            {
                _shaCache.TryRemove(key, out _);
                return; // nothing to delete — stays idempotent
            }

            var body = new Dictionary<string, string>
            {
                ["message"] = communicator.CommitMessage ?? $"delete {path}",
                ["sha"] = sha,
                ["branch"] = branch
            };

            var json = serializer.Serialize(body);
            using var request = new HttpRequestMessage(HttpMethod.Delete, uri)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            var response = await communicator.SendAsync(request);

            // A stale cached sha makes GitHub reject the delete with 409 (sha mismatch) or 422 (missing
            // sha). Drop the cache and retry once with a freshly fetched sha — mirroring Save. On the retry
            // a genuinely absent file yields a null sha and we no-op, so Delete stays idempotent.
            if (IsShaConflict(response.StatusCode) && attempt == 0)
            {
                _shaCache.TryRemove(key, out _);
                continue;
            }

            // The file is already gone (deleted out from under our cache): treat as success, not an error,
            // so a double-delete or an externally-deleted file doesn't throw — preserving Delete's no-op contract.
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _shaCache.TryRemove(key, out _);
                return;
            }

            response.EnsureSuccessStatusCode();
            _shaCache.TryRemove(key, out _);
            return;
        }
    }

    // read from the branch the write goes to, so the sha is the one that write replaces
    private async Task<string?> GetFileSha(Uri address, string branch)
    {
        var uri = ReadUri(address, branch);
        var response = await communicator.GetAsync(uri);
        if (!response.IsSuccessStatusCode)
            return null;
        var content = await response.Content.ReadAsStringAsync();
        return serializer.Deserialize<GitHubItem>(content)?.Sha;
    }
    // the git blobs API serves a blob up to 100 MB raw, from the repository's own host, with the same Contents read permission;
    // a file's download_url is on another host, so the token would leave the configured one
    private async Task<byte[]?> GetBlob(string? sha)
    {
        // the sha comes from the answer: only a hash goes into the address
        if (string.IsNullOrEmpty(sha) || !sha.All(char.IsAsciiHexDigit))
            return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, communicator.BlobsRoot + sha);
        request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
        using var response = await communicator.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            return null;
        return await response.Content.ReadAsByteArrayAsync();
    }
    // a write goes to this instance's ref or the configured branch, never to one an identifier names; the cache key is
    // the branch and the address the path resolves to, so two spellings of one file share their sha
    // the sha is read from, and the write sent to, the one address the path resolves to
    private (string Path, string Branch, Uri Address, string CacheKey) ResolveWrite(string identifier)
    {
        var (path, _) = ParseIdentifier(identifier, write: true);
        var branch = _ref ?? communicator.Branch;
        var address = PathUri(path);
        return (path, branch, address, $"{branch}\n{address.AbsolutePath}");
    }

    // GitHub rejects a write whose sha no longer matches the current blob with 409 Conflict, and a write
    // that omits a required sha with 422 Unprocessable Entity. Both mean "our sha is wrong — refetch it".
    private static bool IsShaConflict(HttpStatusCode status) =>
        status is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity;

    // Upper bound so a long-lived service that writes many distinct paths can't grow the cache without
    // limit. Evicted entries only cost one extra read-back on their next write, so clearing is safe.
    private const int MaxCacheEntries = 10_000;
    private void Cache(string key, string sha)
    {
        if (_shaCache.Count >= MaxCacheEntries && !_shaCache.ContainsKey(key))
            _shaCache.Clear();
        _shaCache[key] = sha;
    }

    // Shape of the PUT/DELETE contents response, where the blob metadata (and its SHA)
    // lives under "content" rather than at the top level like a GET returns.
    private class GitHubWriteResponse
    {
        public GitHubItem? Content { get; set; }
    }
}
