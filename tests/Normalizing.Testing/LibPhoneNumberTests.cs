using System.Globalization;
using Regira.Globalization.LibPhoneNumber;

namespace Normalizing.Testing;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class LibPhoneNumberTests
{
    private readonly PhoneNumberFormatter _formatter = new(new CultureInfo("nl-BE"));

    [TestCase("+32 486 99 99 99", "+32486999999")]
    [TestCase("0486999999", "+32486999999")]
    [TestCase("0486 99 99 99", "+32486999999")]
    [TestCase("0486/99.99.99", "+32486999999")]
    [TestCase("033843044", "+3233843044")]
    [TestCase("03 384 30 44", "+3233843044")]
    [TestCase("03/384.30.44", "+3233843044")]
    [TestCase("0800 10 000", "+3280010000")]
    [TestCase("070 10 10 10", "+3270101010")]
    public void TestParse(string input, string expected)
    {
        var output = _formatter.Normalize(input);

        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("+32 486 99 99 99", "+32 486 99 99 99")]
    [TestCase("0486 99 99 99", "+32 486 99 99 99")]
    [TestCase("0486/99.99.99", "+32 486 99 99 99")]
    [TestCase("033843044", "+32 3 384 30 44")]
    [TestCase("03 384 30 44", "+32 3 384 30 44")]
    [TestCase("03/384.30.44", "+32 3 384 30 44")]
    public void TestFormat(string input, string expected)
    {
        var output = _formatter.Format(input);

        Assert.That(output, Is.EqualTo(expected));
    }

    [TestCase("+32 486 99 99 99")]
    [TestCase("0486 99 99 99")]
    [TestCase("03 384 30 44")]
    public void IsValid_AValidNumber_IsTrue(string input)
        => Assert.That(_formatter.IsValid(input), Is.True);

    // the shape of a number, but too short for a Belgian mobile and with no such region prefix
    [TestCase("0486 99 99")]
    [TestCase("+32 999 99 99 99")]
    public void IsValid_AWellShapedInvalidNumber_IsFalse(string input)
        => Assert.That(_formatter.IsValid(input), Is.False);

    [TestCase("not a phone number")]
    [TestCase("+")]
    public void IsValid_UnparseableInput_IsFalse_AndDoesNotThrow(string input)
        => Assert.That(() => _formatter.IsValid(input), Is.False);

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void IsValid_NullOrWhitespace_IsFalse(string? input)
        => Assert.That(_formatter.IsValid(input), Is.False);

    // a culture without a Windows LCID (4096) still has a region; a neutral one has none, so only a prefixed number parses
    [Test]
    public void IsValid_ReadsTheRegionOffTheCultureName()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new PhoneNumberFormatter(new CultureInfo("en-BE")).IsValid("0486 99 99 99"), Is.True);
            Assert.That(new PhoneNumberFormatter(new CultureInfo("en-BE")).Normalize("0486 99 99 99"), Is.EqualTo("+32486999999"));
            Assert.That(new PhoneNumberFormatter(new CultureInfo("nl")).IsValid("0486 99 99 99"), Is.False);
            Assert.That(new PhoneNumberFormatter(CultureInfo.InvariantCulture).IsValid("+32 486 99 99 99"), Is.True);
        });
    }

    [Test]
    public void IsValid_ACountryPrefix_WinsOverTheCulture()
    {
        var dutch = new PhoneNumberFormatter(new CultureInfo("nl-NL"));
        Assert.Multiple(() =>
        {
            Assert.That(dutch.IsValid("+32 3 384 30 44"), Is.True);
            // without the prefix, the Belgian landline is read as a Dutch number, a digit short of one
            Assert.That(dutch.IsValid("03 384 30 44"), Is.False);
        });
    }
}