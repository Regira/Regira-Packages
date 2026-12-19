using System.Text;
using IO.Testing.Helpers;
using Regira.IO.Storage;
using Regira.IO.Storage.Abstractions;
using Regira.IO.Storage.GitHub;
using Regira.Serializing.Newtonsoft.Json;

namespace IO.Testing.GitHub;

/// <summary>
/// Names that come back from the API, and identifiers that end in whitespace, against a local server that models a
/// repository: files per ref, each named as stored, listed with the raw <c>name</c> and a <c>url</c> whose path segments
/// are percent-encoded, as GitHub's are. It reads a request's path decoded once, and its <c>?ref=</c>.
/// </summary>
[TestFixture]
public class GitHubRepositoryNamesTests
{
    private const string ContentPath = "/repos/owner/repo/contents/files";
    private RecordingHttpServer _server = null!;
    // ref -> path below the content path, as stored -> sha
    private readonly Dictionary<string, Dictionary<string, string>> _refs = new();
    private int _shas;

    [SetUp]
    public void SetUp()
    {
        _refs.Clear();
        _refs["main"] = new Dictionary<string, string>(StringComparer.Ordinal);
        _server = new RecordingHttpServer(Answer);
    }
    [TearDown]
    public async Task TearDown() => await _server.DisposeAsync();

    private void Store(string gitRef, string path)
    {
        if (!_refs.TryGetValue(gitRef, out var files))
        {
            _refs[gitRef] = files = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        files[path] = (++_shas).ToString("x40");
    }
    private bool Stored(string gitRef, string path) => _refs.TryGetValue(gitRef, out var files) && files.ContainsKey(path);

    private static string Encode(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
    private string Url(string path, string gitRef) => new Uri(_server.BaseUri, ContentPath).ToString() + "/" + Encode(path) + "?ref=" + Uri.EscapeDataString(gitRef);
    private static string Json(object value) => System.Text.Json.JsonSerializer.Serialize(value);

    private (string, byte[])? Answer(RecordingHttpServer.RecordedRequest r)
    {
        var target = r.Target.Split('?', 2);
        if (!target[0].StartsWith(ContentPath, StringComparison.Ordinal))
        {
            return null;
        }
        var path = Uri.UnescapeDataString(target[0][ContentPath.Length..].Trim('/'));
        var gitRef = target.Length > 1 && target[1].StartsWith("ref=") ? Uri.UnescapeDataString(target[1]["ref=".Length..]) : "main";
        var branch = System.Text.RegularExpressions.Regex.Match(r.Body, "\"branch\":\"([^\"]*)\"").Groups[1].Value;
        string? json;
        switch (r.Method)
        {
            case "GET":
                if (!_refs.TryGetValue(gitRef, out var files))
                {
                    return null;
                }
                if (files.TryGetValue(path, out var sha))
                {
                    json = Json(new { type = "file", name = path.Split('/').Last(), path, sha, size = 1, content = "QQ==", url = Url(path, gitRef) });
                    break;
                }
                var prefix = path.Length == 0 ? "" : path + "/";
                var children = files.Keys.Where(p => p.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(p => p[prefix.Length..].Split('/'))
                    .Select(s => (Name: s[0], Dir: s.Length > 1))
                    .Distinct()
                    .OrderBy(c => c.Name, StringComparer.Ordinal)
                    .Select(c => new { type = c.Dir ? "dir" : "file", name = c.Name, path = prefix + c.Name, url = Url(prefix + c.Name, gitRef) })
                    .ToArray();
                if (children.Length == 0)
                {
                    return null;
                }
                json = Json(children);
                break;
            case "PUT":
                Store(branch, path);
                json = Json(new { content = new { sha = _refs[branch][path] } });
                break;
            case "DELETE":
                if (!_refs.TryGetValue(branch, out var target2) || !target2.Remove(path))
                {
                    return null;
                }
                json = "{}";
                break;
            default:
                return null;
        }
        return ("application/json", Encoding.UTF8.GetBytes(json));
    }

    private GitHubService CreateService(bool allowRefInIdentifier = false) => new(new GitHubCommunicator(new GitHubOptions
    {
        Uri = new Uri(_server.BaseUri, "repos/owner/repo").ToString(),
        Key = "test-token",
        ContentPath = "files",
        Branch = "main",
        AllowRefInIdentifier = allowRefInIdentifier
    }), new JsonSerializer());

    private string[] Targets() => _server.Requests.Select(r => $"{r.Method} {r.Target.Replace(ContentPath + "/", "~").Replace(ContentPath, "~")}").ToArray();

    // a folder named like a query, created through the service itself, is listed as a folder of the default branch:
    // the recursion asks for it escaped, never for another ref
    [Test]
    public async Task A_Folder_Named_Like_A_Query_Is_Listed_From_The_Same_Ref()
    {
        Store("main", "a.txt");
        Store("secret", "x/leak-name.txt");
        var service = CreateService();
        await service.Save("x%3Fref=secret/y.txt", [1]);

        var files = await service.List(new FileSearchObject { Recursive = true, Type = FileEntryTypes.Files });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Stored("main", "x?ref=secret/y.txt"), Is.True);
            Assert.That(files, Is.EqualTo(new[] { "a.txt", "x%3Fref=secret/y.txt" }));
            Assert.That(Targets(), Has.None.Contains("?ref=secret"));
            Assert.That(Targets(), Does.Contain("GET ~x%3Fref=secret"));
        }
    }

    // a folder named like an escaped dot segment is a folder: listing it neither throws nor leaves the content path
    [Test]
    public async Task A_Folder_Named_Like_An_Escaped_Dot_Segment_Is_Listed()
    {
        Store("main", "a.txt");
        var service = CreateService();
        await service.Save("%252e%252e/z.txt", [1]);

        var files = await service.List(new FileSearchObject { Recursive = true, Type = FileEntryTypes.Files });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Stored("main", "%2e%2e/z.txt"), Is.True);
            Assert.That(files, Is.EqualTo(new[] { "%252e%252e/z.txt", "a.txt" }));
        }
    }

    // git stores no entry named . or .. or nothing: an answer listing one has it left out, and nothing is asked for it
    [Test]
    public async Task An_Entry_Git_Cannot_Store_Is_Left_Out()
    {
        Store("main", "a.txt");
        Store("main", "../x.txt");
        Store("main", "./y.txt");
        var service = CreateService();

        var all = await service.List(new FileSearchObject { Recursive = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all, Is.EqualTo(new[] { "a.txt" }));
            Assert.That(Targets(), Is.EqualTo(new[] { "GET ~" }));
        }
    }

    // every name a repository can hold is addressable: what List hands out reads, and deletes, that entry
    [TestCase("x?ref=secret", "y.txt")]
    [TestCase("q#r", "h#y.txt")]
    [TestCase("%2e%2e", "%2e%2e.txt")]
    [TestCase("%3F", "a%3Fb.txt")]
    [TestCase("a b", "a b.txt")]
    [TestCase("ä", "ü (1).txt")]
    [TestCase(@"back\slash", @"x\y.txt")]
    [TestCase("semi;colon", "amp&eq=.txt")]
    [TestCase("..x", "x..txt")]
    public async Task What_List_Hands_Out_Reads_And_Deletes_That_Entry(string folder, string file)
    {
        var path = $"{folder}/{file}";
        Store("main", path);
        Store("main", "keep.txt");
        var service = CreateService();

        var files = (await service.List(new FileSearchObject { Recursive = true, Type = FileEntryTypes.Files })).ToArray();
        var folders = (await service.List(new FileSearchObject { Type = FileEntryTypes.Directories })).ToArray();
        var identifier = files.Single(f => f != "keep.txt");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(folders, Has.Length.EqualTo(1));
            Assert.That(await service.List(new FileSearchObject { FolderUri = folders[0], Type = FileEntryTypes.Files }), Is.EqualTo(new[] { identifier }));
            Assert.That(await service.Exists(identifier), Is.True);
            Assert.That(await service.GetBytes(identifier), Is.EqualTo(new byte[] { 0x41 }));
            Assert.That(await service.GetInfo(identifier), Is.Not.Null);
            Assert.That(service.GetRelativeFolder(identifier), Is.EqualTo(identifier[..identifier.LastIndexOf('/')]));
        }

        await service.Delete(identifier);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Stored("main", path), Is.False);
            Assert.That(Stored("main", "keep.txt"), Is.True);
        }
    }

    // trailing whitespace is not part of an address: the sha read, the write and every read name the same file
    [TestCase("a.txt ")]
    [TestCase("a.txt\t")]
    [TestCase("a.txt\n")]
    public async Task Trailing_Whitespace_Addresses_The_Same_File_On_Every_Call(string identifier)
    {
        Store("main", "a.txt");
        var service = CreateService();

        await service.Save(identifier, [1]);
        var exists = await service.Exists(identifier);
        var onRef = await service.WithRef("main").GetBytes(identifier);
        await service.Delete(identifier);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exists, Is.True);
            Assert.That(onRef, Is.Not.Null);
            Assert.That(Stored("main", "a.txt"), Is.False);
            Assert.That(Targets(), Is.EqualTo(new[]
            {
                "GET ~a.txt?ref=main",
                "PUT ~a.txt",
                "GET ~a.txt",
                "GET ~a.txt?ref=main",
                "DELETE ~a.txt"
            }));
            Assert.That(_server.Requests.Single(r => r.Method == "PUT").Body, Does.Contain("\"sha\""));
        }
    }

    // opted in, a listing on a ref with a slash hands out identifiers the path helpers read as the path they are
    [Test]
    public async Task Opted_In_Identifiers_Listed_On_A_Slashed_Ref_Keep_Their_Folder_And_Name()
    {
        Store("feature/x", "sub/b.txt");
        var service = CreateService(allowRefInIdentifier: true);

        var files = (await service.List(new FileSearchObject { FolderUri = "?ref=feature/x", Recursive = true, Type = FileEntryTypes.Files })).ToArray();
        var folders = (await service.List(new FileSearchObject { FolderUri = "?ref=feature/x", Type = FileEntryTypes.Directories })).ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(files, Is.EqualTo(new[] { "sub/b.txt?ref=feature%2Fx" }));
            Assert.That(service.GetRelativeFolder(files[0]), Is.EqualTo("sub"));
            Assert.That(FileNameUtility.GetCleanFileName(files[0]), Does.StartWith("b.txt"));
            Assert.That(await service.GetBytes(files[0]), Is.Not.Null);
            // a folder listed on a ref lists that ref
            Assert.That(folders.Single(), Does.EndWith("/sub/?ref=feature%2Fx"));
            Assert.That(await service.List(new FileSearchObject { FolderUri = folders.Single(), Type = FileEntryTypes.Files }), Is.EqualTo(files));
        }
    }

    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=user@x", "https://raw.githubusercontent.com/o/r/user%40x/files/a.txt")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=feature/x", "https://raw.githubusercontent.com/o/r/feature/x/files/a.txt")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=feature%2Fx", "https://raw.githubusercontent.com/o/r/feature/x/files/a.txt")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=a+b", "https://raw.githubusercontent.com/o/r/a%2Bb/files/a.txt")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=x%23y", "https://raw.githubusercontent.com/o/r/x%23y/files/a.txt")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=caf%C3%A9", "https://raw.githubusercontent.com/o/r/caf%C3%A9/files/a.txt")]
    public void ToDownloadUri_Takes_Any_Ref_Name(string url, string expected)
        => Assert.That(url.ToDownloadUri(), Is.EqualTo(expected));

    [Test]
    public void ToDownloadUri_Without_A_Ref_Says_So()
    {
        var ex = Assert.Throws<ArgumentException>(() => "https://api.github.com/repos/o/r/contents/files/a.txt".ToDownloadUri());
        Assert.That(ex!.Message, Does.Contain("names no ref"));
    }
}
