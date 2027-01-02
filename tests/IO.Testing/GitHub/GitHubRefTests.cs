using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using IO.Testing.Helpers;
using Regira.IO.Storage;
using Regira.IO.Storage.Abstractions;
using Regira.IO.Storage.GitHub;
using Regira.Serializing.Newtonsoft.Json;

namespace IO.Testing.GitHub;

/// <summary>
/// Which ref every request goes to, and what an identifier may say about it, read off a local server that stands in for
/// the API: the request line and the branch a write names in its body.
/// </summary>
[TestFixture]
public class GitHubRefTests
{
    private const string ContentPath = "/repos/owner/repo/contents/files/";
    private const string Sha = "3d21ec53a331a6f037a91c368710b99387d012c1";
    private RecordingHttpServer _server = null!;

    [SetUp]
    public void SetUp() => _server = new RecordingHttpServer(Answer);
    [TearDown]
    public async Task TearDown() => await _server.DisposeAsync();

    // a folder (no extension) lists one file and one folder, whose urls name the ref GitHub answered for, as GitHub's do
    private (string, byte[])? Answer(RecordingHttpServer.RecordedRequest r)
    {
        var path = r.Target.Split('?')[0];
        var answeredRef = r.Target.Contains("?ref=") ? r.Target.Split("?ref=")[1] : "main";
        var json = r.Method switch
        {
            "GET" when path.EndsWith("/sub") => $$"""[{"type":"file","name":"b.txt","url":"{{Contents}}sub/b.txt?ref={{answeredRef}}"}]""",
            "GET" when !path.Split('/').Last().Contains('.') => $$"""
                [{"type":"file","name":"a.txt","url":"{{Contents}}a.txt?ref={{answeredRef}}"},
                 {"type":"dir","name":"sub","url":"{{Contents}}sub?ref={{answeredRef}}"}]
                """,
            "GET" => $$"""{"type":"file","name":"a.txt","sha":"{{Sha}}","size":1,"content":"QQ=="}""",
            "PUT" => "{\"content\":{\"sha\":\"" + Sha + "\"}}",
            _ => "{}"
        };
        return ("application/json", Encoding.UTF8.GetBytes(json));
    }
    private string Contents => new Uri(_server.BaseUri, ContentPath).ToString();

    private GitHubService CreateService(bool allowRefInIdentifier = false) => new(new GitHubCommunicator(new GitHubOptions
    {
        Uri = new Uri(_server.BaseUri, "repos/owner/repo").ToString(),
        Key = "test-token",
        ContentPath = "files",
        Branch = "release",
        AllowRefInIdentifier = allowRefInIdentifier
    }), new JsonSerializer());

    // each request as "METHOD target", with the branch a write names in its body
    private string[] Requests() => _server.Requests.Select(r =>
    {
        // the content path itself, listed, is requested without its trailing /
        var target = r.Target.Replace(ContentPath, "~").Replace(ContentPath.TrimEnd('/'), "~");
        var branch = System.Text.RegularExpressions.Regex.Match(r.Body, "\"branch\":\"([^\"]*)\"").Groups[1].Value;
        return branch.Length > 0 ? $"{r.Method} {target} branch={branch}" : $"{r.Method} {target}";
    }).ToArray();

    private static IEnumerable<Func<GitHubService, Task>> EveryMethod(string identifier) =>
    [
        s => s.Exists(identifier),
        s => s.GetBytes(identifier),
        s => s.GetStream(identifier),
        s => s.GetInfo(identifier),
        s => s.List(new FileSearchObject { FolderUri = identifier }),
        s => s.List(new FileSearchObject { FolderUri = identifier, Recursive = true }),
        s => s.Save(identifier, [1]),
        s => s.Save(identifier, new MemoryStream([1])),
        s => s.Delete(identifier),
        s => s.Move(identifier, "b.txt"),
        s => s.Move("b.txt", identifier),
        s => Task.FromResult(s.GetAbsoluteUri(identifier))
    ];

    [Test]
    public async Task Without_A_Query_Reads_Take_The_Default_Branch_And_Writes_The_Configured_One()
    {
        var service = CreateService();

        await service.Exists("a.txt");
        await service.GetBytes("a.txt");
        await service.GetInfo("a.txt");
        await service.Save("a.txt", [1]);
        await service.Delete("a.txt");

        Assert.That(Requests(), Is.EqualTo(new[]
        {
            "GET ~a.txt",
            "GET ~a.txt",
            "GET ~a.txt",
            "GET ~a.txt?ref=release",
            "PUT ~a.txt branch=release",
            // the sha the write returned is reused
            "DELETE ~a.txt branch=release"
        }));
    }

    // by default an identifier is a path: any query is refused on every method, before a request is sent
    [TestCase("a.txt?ref=other")]
    [TestCase("a.txt?ref=" + Sha)]
    [TestCase("a.txt?ref=v1.0")]
    [TestCase("a.txt?REF=other")]
    [TestCase("a.txt?x=1&ref=other")]
    [TestCase("a.txt?ref=one&ref=two")]
    [TestCase("a.txt?ref=one?ref=two")]
    [TestCase("a.txt?ref=")]
    [TestCase("a.txt?")]
    [TestCase("a.txt?per_page=1")]
    [TestCase("a.txt#x?ref=other")]
    [TestCase("/a.txt?ref=other")]
    [TestCase(@"sub\a.txt?ref=other")]
    [TestCase("../a.txt?ref=other")]
    [TestCase("a.txt?/../../x")]
    public async Task A_Query_Is_Refused_On_Every_Method(string identifier)
    {
        var service = CreateService();

        using (Assert.EnterMultipleScope())
        {
            foreach (var call in EveryMethod(identifier))
            {
                var ex = await Assert.CatchAsync(() => call(service));
                Assert.That(ex, Is.TypeOf<UnauthorizedAccessException>());
                Assert.That(ex!.Message, Does.Contain(nameof(GitHubOptions.AllowRefInIdentifier)).Or.Contain("escapes"));
            }
            Assert.That(Requests(), Is.Empty);
        }
    }

    // an escaped ? and a # are characters of the file's name, sent escaped, and the ref stays the configured one
    [TestCase("a.txt%3Fref%3Dother", "a.txt%3Fref%3Dother")]
    [TestCase("a.txt#ref=other", "a.txt%23ref=other")]
    public async Task An_Escaped_Query_Or_A_Hash_Is_Part_Of_The_Name(string identifier, string expected)
    {
        var service = CreateService();

        await service.GetBytes(identifier);
        await service.Save(identifier, [1]);

        Assert.That(Requests(), Is.EqualTo(new[] { $"GET ~{expected}", $"GET ~{expected}?ref=release", $"PUT ~{expected} branch=release" }));
    }

    [TestCase("other")]
    [TestCase(Sha)]
    [TestCase("v1.0")]
    [TestCase("feature/x")]
    public async Task Opted_In_A_Read_Takes_The_Ref_The_Identifier_Names(string gitRef)
    {
        var service = CreateService(allowRefInIdentifier: true);
        var identifier = $"a.txt?ref={gitRef}";
        var escaped = Uri.EscapeDataString(gitRef);

        await service.Exists(identifier);
        await service.GetBytes(identifier);
        await service.GetStream(identifier);
        await service.GetInfo(identifier);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(service.GetAbsoluteUri(identifier), Does.EndWith($"/files/a.txt?ref={escaped}"));
            Assert.That(Requests(), Is.EqualTo(Enumerable.Repeat($"GET ~a.txt?ref={escaped}", 4)));
        }
    }

    // a listing under a ref hands out identifiers that read from the same ref; without one, identifiers are paths
    [Test]
    public async Task List_Hands_Out_Paths_That_Read_From_The_Listed_Ref()
    {
        var service = CreateService(allowRefInIdentifier: true);

        var plain = await service.List(new FileSearchObject { Type = FileEntryTypes.Files, Recursive = true });
        var onRef = await service.List(new FileSearchObject { FolderUri = "?ref=archive", Type = FileEntryTypes.Files, Recursive = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plain, Is.EqualTo(new[] { "a.txt", "sub/b.txt" }));
            Assert.That(onRef, Is.EqualTo(new[] { "a.txt?ref=archive", "sub/b.txt?ref=archive" }));
            Assert.That(Requests(), Is.EqualTo(new[] { "GET ~", "GET ~sub", "GET ~?ref=archive", "GET ~sub?ref=archive" }));
        }
    }

    [Test]
    public async Task By_Default_List_Hands_Out_Paths_Without_The_Ref_The_API_Names()
    {
        var service = CreateService();

        var files = await service.List(new FileSearchObject { Type = FileEntryTypes.Files, Recursive = true });

        Assert.That(files, Is.EqualTo(new[] { "a.txt", "sub/b.txt" }));
    }

    // opted in, only one ?ref= with a valid ref name is read; anything else is refused before a request
    [TestCase("a.txt?REF=other")]
    [TestCase("a.txt?x=1&ref=other")]
    [TestCase("a.txt?ref=other&x=1")]
    [TestCase("a.txt?ref=one&ref=two")]
    [TestCase("a.txt?ref=one?ref=two")]
    [TestCase("a.txt?ref=a=b")]
    [TestCase("a.txt?ref=")]
    [TestCase("a.txt?")]
    [TestCase("a.txt?per_page=1")]
    [TestCase("a.txt?ref=../../x")]
    [TestCase("a.txt?ref=other/../../x")]
    [TestCase("a.txt?ref=.hidden")]
    [TestCase("a.txt?ref=x.lock")]
    [TestCase("a.txt?ref=x/")]
    [TestCase("a.txt?ref=%2e%2e")]
    [TestCase("a.txt?ref=x#y")]
    [TestCase("a.txt?ref=x y")]
    [TestCase("a.txt?ref=x\\y")]
    public async Task Opted_In_Any_Other_Query_Is_Refused(string identifier)
    {
        var service = CreateService(allowRefInIdentifier: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<UnauthorizedAccessException>(() => service.GetAbsoluteUri(identifier));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Exists(identifier));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetBytes(identifier));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.List(new FileSearchObject { FolderUri = identifier }));
            Assert.That(Requests(), Is.Empty);
        }
    }

    // a file name never chooses the branch a commit goes to, nor the file a move deletes
    [Test]
    public async Task Opted_In_A_Write_Naming_A_Ref_Is_Refused()
    {
        var service = CreateService(allowRefInIdentifier: true);
        const string identifier = "a.txt?ref=other";

        using (Assert.EnterMultipleScope())
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Save(identifier, [1]));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Save(identifier, new MemoryStream([1])));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Delete(identifier));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Move(identifier, "b.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.Move("b.txt", identifier));
            Assert.That(Requests(), Is.Empty);
        }
    }

    // containment looks at the path the query is parsed off, not at the raw identifier
    [TestCase("../a.txt?ref=other")]
    [TestCase("..%2Fa.txt?ref=other")]
    [TestCase("x/../../a.txt?ref=other")]
    public void Opted_In_The_Path_Is_Still_Contained(string identifier)
    {
        var service = CreateService(allowRefInIdentifier: true);

        var ex = Assert.Throws<UnauthorizedAccessException>(() => service.GetAbsoluteUri(identifier));
        Assert.That(ex!.Message, Does.Contain("escapes"));
    }

    [Test]
    public async Task WithRef_Reads_And_Writes_That_Ref()
    {
        var service = CreateService().WithRef("archive");

        await service.Exists("a.txt");
        await service.GetBytes("a.txt");
        await service.GetInfo("a.txt");
        var listed = await service.List(new FileSearchObject { Type = FileEntryTypes.Files });
        await service.Save("a.txt", [1]);
        await service.Delete("a.txt");
        await service.Move("a.txt", "c.txt");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(listed, Is.EqualTo(new[] { "a.txt" }));
            Assert.That(Requests(), Is.EqualTo(new[]
            {
                "GET ~a.txt?ref=archive",
                "GET ~a.txt?ref=archive",
                "GET ~a.txt?ref=archive",
                "GET ~?ref=archive",
                "GET ~a.txt?ref=archive",
                "PUT ~a.txt branch=archive",
                "DELETE ~a.txt branch=archive",
                "GET ~a.txt?ref=archive",
                "GET ~c.txt?ref=archive",
                "PUT ~c.txt branch=archive",
                "GET ~a.txt?ref=archive",
                "DELETE ~a.txt branch=archive"
            }));
        }
    }

    // WithRef is the typed way to another ref; it does not open identifiers to one
    [Test]
    public async Task WithRef_Still_Refuses_A_Query()
        => await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CreateService().WithRef("archive").GetBytes("a.txt?ref=main"));

    [TestCase("")]
    [TestCase("../main")]
    [TestCase("main?x=1")]
    [TestCase("a b")]
    [TestCase("x.lock")]
    public void WithRef_Refuses_An_Invalid_Ref_Name(string gitRef)
        => Assert.Throws<ArgumentException>(() => CreateService().WithRef(gitRef));

    // the sha cache is keyed on the branch and the address the path resolves to, so spellings of one file share it
    [Test]
    public async Task Spellings_Of_One_File_Share_Their_Cached_Sha()
    {
        var service = CreateService();

        await service.Save("a.txt", [1]);
        await service.Save("./a.txt", [1]);
        await service.Save(@"sub\..\a.txt", [1]);

        Assert.That(Requests(), Is.EqualTo(new[] { "GET ~a.txt?ref=release", "PUT ~a.txt branch=release", "PUT ~a.txt branch=release", "PUT ~a.txt branch=release" }));
    }

    // a long-lived service that writes many distinct paths starts its sha cache over at 10,000 entries
    [Test]
    public async Task The_Sha_Cache_Is_Bounded()
    {
        var service = CreateService();
        await service.Save("a.txt", [1]);
        var cache = (ConcurrentDictionary<string, string>)typeof(GitHubService)
            .GetField("_shaCache", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        for (var i = cache.Count; i < 10_000; i++)
            cache[$"filler-{i}"] = Sha;

        await service.Save("a.txt", [1]); // cached already: nothing to make room for
        Assert.That(cache, Has.Count.EqualTo(10_000));

        await service.Save("b.txt", [1]);
        Assert.That(cache, Has.Count.EqualTo(1));

        await service.Save("a.txt", [1]); // a dropped entry only costs another read
        Assert.That(Requests().Count(r => r == "GET ~a.txt?ref=release"), Is.EqualTo(2));
    }

    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=dev", "https://raw.githubusercontent.com/o/r/dev/files/a.txt")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt", "https://raw.githubusercontent.com/o/r/main/files/a.txt")]
    public void ToDownloadUri_Takes_The_Ref_Of_The_Url(string url, string expected)
        => Assert.That(url.ToDownloadUri(defaultBranch: "main"), Is.EqualTo(expected));

    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=..")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=.")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=a%20b")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=x~1")]
    [TestCase("https://api.github.com/repos/o/r/contents/files/a.txt?ref=x/.y")]
    public void ToDownloadUri_Refuses_A_Ref_That_Is_Not_A_Ref_Name(string url)
        => Assert.Throws<ArgumentException>(() => url.ToDownloadUri(defaultBranch: "main"));
}
