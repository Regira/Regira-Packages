using Regira.Utilities;

namespace Common.Testing.Utilities;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class StringUtilityTests
{
    [TestCase("camelCase", "camel_Case")]
    [TestCase("hello world", "hello_world")]
    [TestCase("some-mixed_string With spaces_underscores-and-hyphens", "some_mixed_string_With_spaces_underscores_and_hyphens")]
    public void Test_SnakeCase(string input, string expected)
    {
        var output = input.ToSnakeCase();
        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("camelCase", "CamelCase")]
    [TestCase("hello world", "HelloWorld")]
    [TestCase("some-mixed_string With spaces_underscores-and-hyphens", "SomeMixedStringWithSpacesUnderscoresAndHyphens")]
    public void Test_PascalCase(string input, string expected)
    {
        var output = input.ToPascalCase();
        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("camelCase", "camelCase")]
    [TestCase("hello world", "helloWorld")]
    [TestCase("some-mixed_string With spaces_underscores-and-hyphens", "someMixedStringWithSpacesUnderscoresAndHyphens")]
    public void Test_CamelCase(string input, string expected)
    {
        var output = input.ToCamelCase();
        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("camelCase", "camel-Case")]
    [TestCase("hello world", "hello-world")]
    [TestCase("some-mixed_string With spaces_underscores-and-hyphens", "some-mixed-string-With-spaces-underscores-and-hyphens")]
    public void Test_KebabCase(string input, string expected)
    {
        var output = input.ToKebabCase();
        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("camelCase", "Camel Case")]
    [TestCase("hello world", "Hello World")]
    [TestCase("some-mixed_string With spaces_underscores-and-hyphens", "Some Mixed String With Spaces Underscores And Hyphens")]
    public void Test_ProperCase(string input, string expected)
    {
        var output = input.ToProperCase();
        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("Cœur", "Coeur")]
    [TestCase("Crème brûlée", "Creme brulee")]
    [TestCase("Você está numa situação lamentável", "Voce esta numa situacao lamentavel")]
    public void Test_RemoveDiacritics(string input, string expected)
    {
        var output = input.RemoveDiacritics();
        Assert.That(output, Is.EqualTo(expected));
    }

    [Test]
    public void Inject_Fills_Keys_And_Formats()
    {
        var output = "{name} owes {amount:0.00}".Inject(new Dictionary<string, object?> { ["name"] = "Ann", ["amount"] = 12.5m }, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(output, Is.EqualTo("Ann owes 12.50"));
    }
    [Test]
    public void Inject_Matches_A_Key_Literally()
    {
        var values = new Dictionary<string, object?> { ["Customer.Name"] = "Ann", ["Total (incl.)"] = "10", ["Items[0]"] = "pen" };
        var output = "{Customer.Name} / {CustomerXName} / {Total (incl.)} / {Items[0]}".Inject(values);
        Assert.That(output, Is.EqualTo("Ann / {CustomerXName} / 10 / pen"));
    }

    [Test]
    public void Inject_Never_Reads_A_Value_For_Placeholders()
    {
        var output = "{A}|{B}|{C}".Inject(new { A = "{B}", B = "x{A}", C = "{A:D9}" });
        Assert.That(output, Is.EqualTo("{B}|x{A}|{A:D9}"));
    }

    [Test]
    public void Inject_Formats_And_Leaves_Unknown_Keys()
    {
        var output = "{N:D5}|{N:0.0}|{S:X}|{M}|{Q}".Inject(new { N = 7, S = "str", M = (object?)null }, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(output, Is.EqualTo("00007|7.0|str||{Q}"));
    }

    // the format applies to a value that can be formatted only: a string or null is written as it is, unchecked, as the
    // HTML template parser does
    [Test]
    public void Inject_Writes_A_String_Or_Null_As_It_Is_Whatever_Its_Format()
    {
        var output = "{S:D60}|{M:D999999999}|{N:D2}".Inject(new { S = "str", M = (object?)null, N = 7 });
        Assert.That(output, Is.EqualTo("str||07"));
    }

    [TestCase("{N:D51}", "51")]
    [TestCase("{N:D999999999}", "999999999")]
    [TestCase("{N:F99999999999}", "99999999999")]
    public void Inject_Refuses_A_Precision_Over_The_Bound(string placeholder, string precision)
    {
        var ex = Assert.Throws<FormatException>(() => placeholder.Inject(new { N = 7 }));
        Assert.That(ex!.Message, Does.Contain(placeholder).And.Contain(precision));
    }

    [Test]
    public void Inject_Keeps_Formats_Within_The_Bound()
    {
        var output = "{N:D50}|{N:0000}|{D:yyyy-MM-dd}|{N:N2}".Inject(new { N = 7, D = new DateTime(2026, 12, 18) }, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(output, Is.EqualTo(new string('0', 49) + "7|0007|2026-12-18|7.00"));
    }

    [Test]
    public void Inject_Reads_A_Colon_As_The_Start_Of_A_Format_And_Leaves_An_Empty_Key()
    {
        var output = "{a:b}|{}".Inject(new Dictionary<string, object> { ["a:b"] = "AB", ["a"] = "A", [""] = "E" });
        Assert.That(output, Is.EqualTo("A|{}"));
    }
}
