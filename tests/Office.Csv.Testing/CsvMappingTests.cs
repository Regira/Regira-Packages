using System.Globalization;
using CsvHelper;
using Office.Csv.Testing.Infrastructure;
using Regira.Office.Csv.CsvHelper;
using Regira.Office.Csv.Models;

namespace Office.Csv.Testing;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class CsvMappingTests
{
    [Test]
    public void Only_The_Record_Type_Has_A_Generated_Mapper()
    {
        Assert.That(CsvRecordWriter.IsRegistered<GeneratedProduct>(), Is.True);
        Assert.That(CsvRecordWriter.IsRegistered<Product>(), Is.False);
    }

    [Test]
    public async Task Generated_Record_Round_Trips_With_Its_Attributes()
    {
        var csvMgr = new CsvManager<GeneratedProduct>();
        var csv = await csvMgr.Write([new GeneratedProduct { Title = "Chair", Price = 12.5m, Notes = "skip" }]);

        Assert.That(csv, Does.StartWith("Product Name,Price"));
        Assert.That(csv, Does.Not.Contain("skip"));

        var products = await csvMgr.Read(csv);
        Assert.That(products, Has.Count.EqualTo(1));
        Assert.That(products[0].Title, Is.EqualTo("Chair"));
        Assert.That(products[0].Price, Is.EqualTo(12.5m));
    }

    [Test]
    public async Task Plain_Class_Honours_Column_Ignore_And_Format_Attributes()
    {
        var csvMgr = new CsvManager<Product>();
        var released = new DateTime(2026, 11, 10);
        var csv = await csvMgr.Write([new Product { Title = "Chair", Price = 12.5m, Stock = 3, Released = released, Notes = "skip" }]);

        Assert.That(csv, Does.StartWith("Product Name,Price,Stock,Released"));
        Assert.That(csv, Does.Contain("Chair,12.5,3,2026-11-10"));
        Assert.That(csv, Does.Not.Contain("skip"));

        var products = await csvMgr.Read(csv);
        Assert.That(products[0].Title, Is.EqualTo("Chair"));
        Assert.That(products[0].Price, Is.EqualTo(12.5m));
        Assert.That(products[0].Stock, Is.EqualTo(3));
        Assert.That(products[0].Released, Is.EqualTo(released));
    }

    [Test]
    public async Task Plain_Class_Reads_An_Alternate_Name_And_Skips_An_Optional_Column()
    {
        var products = await new CsvManager<Product>().Read("name,price,Released\nTable,99.95,2026-01-31");

        Assert.That(products[0].Title, Is.EqualTo("Table"));
        Assert.That(products[0].Price, Is.EqualTo(99.95m));
        Assert.That(products[0].Stock, Is.Null);
    }

    [Test]
    public async Task Plain_Class_Throws_For_A_Missing_Required_Column()
    {
        var ex = await Assert.ThrowsAsync<KeyNotFoundException>(() => new CsvManager<Product>().Read("Product Name\nTable"));
        Assert.That(ex!.Message, Does.Contain("'Price'").And.Contain("'Released'"));
    }

    [Test]
    public async Task Plain_Class_Throws_For_A_Missing_Required_Column_In_A_Header_Without_Rows()
    {
        var ex = await Assert.ThrowsAsync<KeyNotFoundException>(() => new CsvManager<Product>().Read("Product Name"));
        Assert.That(ex!.Message, Does.Contain("'Price'").And.Contain("'Released'"));
    }

    [Test]
    public async Task Plain_Class_Reads_No_Rows_From_A_Complete_Header_Or_An_Empty_Text()
    {
        Assert.That(await new CsvManager<Product>().Read("Product Name,Price,Released"), Is.Empty);
        Assert.That(await new CsvManager<Product>().Read(""), Is.Empty);
    }

    [Test]
    public async Task Plain_Class_Reads_A_Short_Row_As_Empty_Fields()
    {
        // a missing string field reads "", a missing nullable one null; a missing required value does not parse
        var products = await new CsvManager<Product>().Read("Product Name,Price,Released,Stock\nTable,5,2026-01-31");
        Assert.That(products[0].Stock, Is.Null);

        var titles = await new CsvManager<Product>().Read("Price,Released,Product Name\n5,2026-01-31");
        Assert.That(titles[0].Title, Is.EqualTo(""));

        var ex = await Assert.ThrowsAsync<CsvFormatException>(() => new CsvManager<Product>().Read("Product Name,Price,Released\nTable"));
        Assert.That(ex!.Member, Is.EqualTo(nameof(Product.Price)));
    }

    [Test]
    public async Task Plain_Class_Skips_A_Property_Of_A_Class_Type()
    {
        var csvMgr = new CsvManager<Delivery>();
        var csv = await csvMgr.Write([new Delivery { Code = "A1", Address = new Address { Street = "Main" } }]);
        Assert.That(csv, Does.StartWith("Code").And.Not.Contain("Main"));

        var deliveries = await csvMgr.Read("Code,Street\nA1,Main");
        Assert.That(deliveries[0].Address, Is.Null);
    }

    [Test]
    public async Task Plain_Class_Throws_A_Format_Exception_For_A_Value_That_Does_Not_Parse()
    {
        var ex = await Assert.ThrowsAsync<CsvFormatException>(() => new CsvManager<Product>().Read("Product Name,Price,Released\nTable,cheap,2026-01-31"));
        Assert.That(ex!.Member, Is.EqualTo(nameof(Product.Price)));
    }

    [Test]
    public async Task Culture_And_Delimiter_Apply_To_Both_Directions()
    {
        var options = new CsvOptions { Culture = CultureInfo.GetCultureInfo("nl-BE"), Delimiter = ";" };
        var csvMgr = new CsvManager<Product>();
        var csv = await csvMgr.Write([new Product { Title = "Stoel", Price = 12.5m, Released = new DateTime(2026, 11, 10) }], options);

        Assert.That(csv, Does.Contain("Stoel;12,5;;2026-11-10"));

        var products = await csvMgr.Read(csv, options);
        Assert.That(products[0].Price, Is.EqualTo(12.5m));
    }

    [Test]
    public async Task Bad_Data_Throws_Unless_Ignored()
    {
        const string input = "Id,Name\n1,a \"quoted\" b\n2,two";

        await Assert.ThrowsAsync<CsvFormatException>(() => new CsvManager().Read(input));
    }

    [Test]
    public async Task Bad_Data_Is_Read_When_Ignored()
    {
        const string input = "Id,Name\n1,a \"quoted\" b\n2,two";

        var rows = await new CsvManager(new CsvHelperOptions { IgnoreBadData = true }).Read(input);

        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[1]["Name"], Is.EqualTo("two"));
    }

    [Test]
    public async Task Whitespace_Is_Trimmed_Unless_Preserved()
    {
        const string input = "Id,Name\n1,  padded  ";

        var trimmed = await new CsvManager().Read(input);
        var preserved = await new CsvManager(new CsvHelperOptions { PreserveWhitespace = true }).Read(input);

        Assert.That(trimmed[0]["Name"], Is.EqualTo("padded"));
        Assert.That(preserved[0]["Name"], Is.EqualTo("  padded  "));
    }

    [Test]
    public async Task Dictionary_Rows_Round_Trip_Through_The_Typed_Service()
    {
        var csvMgr = new CsvManager<IDictionary<string, object>>();
        var csv = await csvMgr.Write([new Dictionary<string, object> { ["Id"] = 1, ["Name"] = "one" }]);
        var rows = await csvMgr.Read(csv);

        Assert.That(rows[0]["Id"], Is.EqualTo("1"));
        Assert.That(rows[0]["Name"], Is.EqualTo("one"));
    }
}
