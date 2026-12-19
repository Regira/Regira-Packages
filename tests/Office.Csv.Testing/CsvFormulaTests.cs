using System.Text;
using Regira.IO.Extensions;
using Regira.Office.Csv.CsvHelper;

namespace Office.Csv.Testing;

// A cell a spreadsheet would run as a formula is written as text; a number is written as it is
[TestFixture]
public class CsvFormulaTests
{
    public class Row
    {
        public string? Name { get; set; }
        public int Amount { get; set; }
    }

    private static async Task<string> Write(CsvManager manager, params string[] values)
    {
        var items = values.Select(v => (IDictionary<string, object>)new Dictionary<string, object> { ["Value"] = v }).ToList();
        var file = await manager.WriteFile(items);
        return Encoding.UTF8.GetString(file.GetBytes()!);
    }

    [TestCase("=HYPERLINK(\"http://x\")", "'=HYPERLINK")]
    [TestCase("+cmd|' /C calc'!A0", "'+cmd")]
    [TestCase("-2+3", "'-2+3")]
    [TestCase("@SUM(A1:A2)", "'@SUM")]
    [TestCase("\tTAB", "'\tTAB")]
    public async Task A_Formula_Is_Written_As_Text(string value, string expectedStart)
    {
        // whitespace kept, or the leading tab is trimmed away before it is written
        var csv = await Write(new CsvManager(new CsvHelperOptions { PreserveWhitespace = true }), value);

        Assert.That(csv.Split('\n')[1].TrimStart('"'), Does.StartWith(expectedStart));
    }

    [TestCase("-5")]
    [TestCase("-1234.5")]
    [TestCase("+3")]
    [TestCase("plain")]
    public async Task A_Number_Or_Text_Is_Written_As_It_Is(string value)
    {
        var csv = await Write(new CsvManager(), value);

        Assert.That(csv.Split('\n')[1].TrimEnd('\r'), Is.EqualTo(value));
    }

    [Test]
    public async Task A_Typed_Number_Is_Written_As_It_Is()
    {
        var file = await new CsvManager<Row>().WriteFile([new Row { Name = "=1+1", Amount = -5 }]);
        var csv = Encoding.UTF8.GetString(file.GetBytes()!);

        Assert.That(csv.Split('\n')[1].TrimEnd('\r'), Is.EqualTo("\"'=1+1\",-5"));
    }

    [Test]
    public async Task The_Escape_Can_Be_Turned_Off()
    {
        var csv = await Write(new CsvManager(new CsvHelperOptions { EscapeFormulas = false }), "=1+1");

        Assert.That(csv.Split('\n')[1].TrimEnd('\r'), Is.EqualTo("=1+1"));
    }

    public class Typed
    {
        public string? Name { get; set; }
        public TimeSpan Span { get; set; }
        public decimal Amount { get; set; }
        public DateTimeOffset At { get; set; }
    }

    // a field that is not text carries no formula: written as it is, so the manager reads its own export back
    [Test]
    public async Task A_Typed_Export_Reads_Back()
    {
        var manager = new CsvManager<Typed>();
        var written = new Typed { Name = "-abc", Span = TimeSpan.FromHours(-1), Amount = -5.5m, At = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5)) };

        var csv = await manager.Write([written]);
        var read = (await manager.Read(csv)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(read.Name, Is.EqualTo("'-abc"), "a text cell stays escaped");
            Assert.That(read.Span, Is.EqualTo(written.Span));
            Assert.That(read.Amount, Is.EqualTo(written.Amount));
            Assert.That(read.At, Is.EqualTo(written.At));
        });
    }

    // a strongly-typed id: a struct whose text is the caller's
    public readonly record struct CustomerName(string Value)
    {
        public override string ToString() => Value;
    }

    // only types whose text cannot carry the caller's (numbers, bool, dates and times, Guid, enums) go unescaped
    [Test]
    public async Task A_Struct_Holding_Text_Is_Escaped()
    {
        var items = new List<IDictionary<string, object>>
        {
            new Dictionary<string, object> { ["Name"] = new CustomerName("=cmd"), ["Amount"] = -5m, ["When"] = new DateTime(2026, 1, 2), ["Id"] = Guid.Empty, ["Ok"] = true },
        };
        var file = await new CsvManager().WriteFile(items);
        var row = Encoding.UTF8.GetString(file.GetBytes()!).Split('\n')[1];

        Assert.That(row, Does.StartWith("'=cmd").Or.StartWith("\"'=cmd"));
        Assert.That(row, Does.Contain(",-5,"));
    }
}
