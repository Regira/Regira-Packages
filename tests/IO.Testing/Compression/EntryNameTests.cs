using System.IO.Compression;
using Regira.IO.Extensions;
using Regira.IO.Models;
using Regira.IO.Storage.Compression;
using Regira.IO.Utilities;

namespace IO.Testing.Compression;

/// <summary>Names from outside, made safe to use below a folder: archive entries and single file names.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class EntryNameTests
{
    [TestCase("a.txt", "a.txt")]
    [TestCase("dir\\file.txt", "dir/file.txt")]
    [TestCase("/rooted/file.txt", "rooted/file.txt")]
    [TestCase("./dir//file.txt", "dir/file.txt")]
    [TestCase("docs/", "docs/")]
    public void A_Relative_Path_Is_Normalised(string name, string expected)
        => Assert.That(SafeFileNames.ToRelativePath(name), Is.EqualTo(expected));

    [TestCase("../evil.txt")]
    [TestCase("dir/../../evil.txt")]
    [TestCase("..\\evil.txt")]
    [TestCase("C:/Windows/evil.dll")]
    [TestCase("C:evil.txt")]
    [TestCase("file.txt:stream")]
    [TestCase("bad\u0001name.txt")]
    [TestCase("")]
    [TestCase("/")]
    public void A_Relative_Path_That_Leaves_Its_Folder_Is_Refused(string name)
        => Assert.Throws<ArgumentException>(() => SafeFileNames.ToRelativePath(name));

    [TestCase("invoice.pdf", "invoice.pdf")]
    [TestCase("../../evil.exe", "evil.exe")]
    [TestCase("C:\\temp\\x.pdf", "x.pdf")]
    [TestCase("a<b>c|d?.pdf", "a_b_c_d_.pdf")]
    [TestCase("line\nbreak.txt", "line_break.txt")]
    [TestCase("..", "file")]
    [TestCase(" . ", "file")]
    [TestCase(null, "file")]
    [TestCase("CON", "_CON")]
    [TestCase("nul.txt", "_nul.txt")]
    [TestCase("com1.tar.gz", "_com1.tar.gz")]
    [TestCase("Lpt9", "_Lpt9")]
    [TestCase("console.txt", "console.txt")]
    [TestCase("invoice\u202Efdp.exe", "invoice_fdp.exe")]
    [TestCase("a\u2066b\u200Fc.pdf", "a_b_c.pdf")]
    public void A_File_Name_Keeps_Its_Last_Segment(string? name, string expected)
        => Assert.That(SafeFileNames.ToFileName(name), Is.EqualTo(expected));

    // an archive made by the library never holds an entry that climbs out of the folder it is unzipped into
    [TestCase("../evil.txt")]
    [TestCase("C:/Windows/evil.dll")]
    public void Zip_Refuses_An_Entry_Name_That_Leaves_Its_Folder(string identifier)
        => Assert.Throws<ArgumentException>(() => ZipUtility.Zip([new BinaryFileItem { Identifier = identifier, Bytes = [1] }]));

    [Test]
    public void Zip_Writes_Folders_With_Slashes()
    {
        var zip = ZipUtility.Zip([new BinaryFileItem { Identifier = "dir\\file.txt", Bytes = [1] }]);
        using var archive = new ZipArchive(new MemoryStream(zip.GetBytes()!), ZipArchiveMode.Read);
        Assert.That(archive.Entries.Select(x => x.FullName), Is.EqualTo(new[] { "dir/file.txt" }));
    }

    // one spelling of a name names one entry, whichever member is given it: the name AddFile writes is the one
    // Save returns and Find, GetBytes, Exists, Delete and Move look up
    [TestCase("./a.txt", "a.txt")]
    [TestCase("dir//a.txt", "dir/a.txt")]
    [TestCase("dir/./a.txt", "dir/a.txt")]
    [TestCase(".\\dir\\a.txt", "dir/a.txt")]
    public async Task ZipFileService_Names_An_Entry_As_AddFile_Writes_It(string spelled, string written)
    {
        using var zip = new MemoryStream();
        using (new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
        }
        using var service = new ZipFileService(new ZipFileCommunicator { SourceFile = zip.ToMemoryFile() });

        var saved = await service.Save(spelled, [1, 2, 3]);

        Assert.Multiple(async () =>
        {
            Assert.That(saved, Is.EqualTo(written));
            Assert.That(await service.List(new Regira.IO.Storage.FileSearchObject { Recursive = true, Type = Regira.IO.Storage.Abstractions.FileEntryTypes.Files }), Is.EqualTo(new[] { written }));
            Assert.That(await service.Exists(spelled), Is.True);
            Assert.That(await service.GetBytes(spelled), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(await service.GetInfo(spelled), Is.Not.Null);
        });

        // a move to another spelling of the same name leaves the entry where it is
        await service.Move(written, spelled);
        Assert.That(await service.GetBytes(written), Is.EqualTo(new byte[] { 1, 2, 3 }));

        await service.Delete(spelled);
        Assert.That(await service.Exists(written), Is.False);
    }

    // a file added again under another spelling of its name replaces the entry, as AddFile does for the same spelling
    [Test]
    public void AddFile_Replaces_An_Entry_Named_Another_Way()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Update, true))
        {
            archive.AddFile(new BinaryFileItem { Identifier = "dir/a.txt", Bytes = [1] });
        }
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Update, true))
        {
            archive.AddFile(new BinaryFileItem { Identifier = "./dir//a.txt", Bytes = [2] });
            Assert.That(archive.Find("dir/./a.txt"), Is.Not.Null);
        }
        using var read = new ZipArchive(new MemoryStream(zip.ToArray()), ZipArchiveMode.Read);
        Assert.That(read.Entries.Select(e => e.FullName), Is.EqualTo(new[] { "dir/a.txt" }));
    }

    // an archive from elsewhere may hold two entries whose names normalise to one: the name as given is found first,
    // then the first normalised match, and a write replaces both
    private static MemoryStream TwoSpellings()
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            foreach (var (name, content) in new[] { ("a/b.txt", (byte)1), ("a//b.txt", (byte)2), ("./c.txt", (byte)3), ("c.txt", (byte)4) })
            {
                using var stream = archive.CreateEntry(name).Open();
                stream.WriteByte(content);
            }
        }
        zip.Position = 0;
        return zip;
    }

    [Test]
    public async Task ZipFileService_Reads_An_Archive_With_Two_Spellings_Of_One_Name()
    {
        using var service = new ZipFileService(new ZipFileCommunicator { SourceFile = TwoSpellings().ToMemoryFile() });

        Assert.Multiple(async () =>
        {
            Assert.That(await service.Exists("a/b.txt"), Is.True);
            Assert.That(await service.GetBytes("a/b.txt"), Is.EqualTo(new byte[] { 1 }), "the name as given");
            Assert.That(await service.GetBytes("a//b.txt"), Is.EqualTo(new byte[] { 2 }), "the name as given");
            Assert.That(await service.GetBytes("./c.txt"), Is.EqualTo(new byte[] { 3 }), "the name as given");
            Assert.That(await service.GetBytes("c.txt"), Is.EqualTo(new byte[] { 4 }), "the name as given");
            Assert.That(await service.GetBytes("a/./b.txt"), Is.EqualTo(new byte[] { 1 }), "the first normalised match");
        });

        await service.Move("./c.txt", "d.txt");
        Assert.That(await service.GetBytes("d.txt"), Is.EqualTo(new byte[] { 3 }));
        Assert.That(await service.GetBytes("c.txt"), Is.EqualTo(new byte[] { 4 }));

        await service.Delete("a//b.txt");
        Assert.That(await service.GetBytes("a/b.txt"), Is.EqualTo(new byte[] { 1 }));

        await service.Save("c.txt", [9]);
        await service.Save("./a//b.txt", [8]);
        Assert.That(await service.List(new Regira.IO.Storage.FileSearchObject { Recursive = true, Type = Regira.IO.Storage.Abstractions.FileEntryTypes.Files }),
            Is.EqualTo(new[] { "a/b.txt", "c.txt", "d.txt" }));
        Assert.That(await service.GetBytes("c.txt"), Is.EqualTo(new byte[] { 9 }));
    }

    [Test]
    public void AddFile_Replaces_Every_Spelling_Of_Its_Name()
    {
        var zip = TwoSpellings();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Update, true))
        {
            archive.AddFile(new BinaryFileItem { Identifier = "a/b.txt", Bytes = [7] });
        }
        zip.Position = 0;
        using var read = new ZipArchive(zip, ZipArchiveMode.Read);
        Assert.That(read.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "./c.txt", "c.txt", "a/b.txt" }));
    }
}
