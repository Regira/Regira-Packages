using System.Text.Json;
using Regira.IO.Models;
using Regira.Office.Csv.CsvHelper;

namespace Office.Csv.Testing;

// A file bound from a request body (System.Text.Json, ASP.NET Core's default) never names a file on the server
[TestFixture]
public class CsvBoundFileTests
{
    [Test]
    public async Task A_Path_In_A_Request_Body_Is_Not_Read()
    {
        var serverFile = Path.Combine(Directory.CreateTempSubdirectory("csv-bound-").FullName, "server-only.csv");
        await File.WriteAllTextAsync(serverFile, "Secret\nserver-only-value");
        try
        {
            var body = JsonSerializer.Serialize(new { fileName = "import.csv", path = serverFile });
            var bound = JsonSerializer.Deserialize<BinaryFileItem>(body, JsonSerializerOptions.Web)!;

            Assert.That(bound.Path, Is.Null);
            Assert.That(() => new CsvManager().Read(bound), Throws.Exception);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(serverFile)!, true);
        }
    }

    [Test]
    public void A_Path_Is_Not_Written_Into_A_Response()
    {
        var json = JsonSerializer.Serialize(new BinaryFileItem { FileName = "a.csv", Path = "C:/data/a.csv" }, JsonSerializerOptions.Web);

        Assert.That(json, Does.Not.Contain("data/a.csv"));
    }

    // a value typed as the interface is written by the interface's contract, which leaves Path out too
    [Test]
    public void A_Path_Is_Not_Written_For_An_Interface_Typed_Value()
    {
        var item = new BinaryFileItem { FileName = "a.csv", Path = "C:/data/a.csv" };
        var text = new TextFileItem { FileName = "b.csv", Path = "C:/data/b.csv" };

        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.Serialize<Regira.IO.Abstractions.IBinaryFile>(item, JsonSerializerOptions.Web), Does.Not.Contain("data/a.csv"), "IBinaryFile");
            Assert.That(JsonSerializer.Serialize(new List<Regira.IO.Abstractions.IBinaryFile> { item, text }, JsonSerializerOptions.Web), Does.Not.Contain("data/"), "List<IBinaryFile>");
            Assert.That(JsonSerializer.Serialize<Regira.IO.Abstractions.ITextFile>(text, JsonSerializerOptions.Web), Does.Not.Contain("data/b.csv"), "ITextFile");
        });
    }
}
