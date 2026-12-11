using PhoneNumbers;
using Regira.Normalizing.Abstractions;
using System.Globalization;

namespace Regira.Globalization.LibPhoneNumber;

public class PhoneNumberFormatter(CultureInfo? culture = null) : INormalizer, IFormatter
{
    protected CultureInfo Culture { get; } = culture ?? CultureInfo.CurrentCulture;
    protected PhoneNumberUtil PhoneNumberUtil { get; } = PhoneNumberUtil.GetInstance();


    public string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return input;
        }

        var phoneNumber = ParseInput(input);
        return phoneNumber != null
            ? PhoneNumberUtil.Format(phoneNumber, PhoneNumberFormat.E164)
            : null;
    }
    public string? Format(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return input;
        }

        var phoneNumber = ParseInput(input);
        return phoneNumber != null
            ? PhoneNumberUtil.Format(phoneNumber, PhoneNumberFormat.INTERNATIONAL)
            : null;
    }

    /// <summary>
    /// Whether <paramref name="input"/> is a valid phone number: parsed as <see cref="Normalize"/> parses it, with the
    /// formatter's culture as the region of a number without a country prefix, and valid for its region (length and
    /// prefixes), not only shaped like a number. False for <c>null</c>, whitespace and input that is no phone number at
    /// all; it never throws.
    /// </summary>
    public bool IsValid(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        try
        {
            var phoneNumber = ParseInput(input);
            return phoneNumber != null && PhoneNumberUtil.IsValidNumber(phoneNumber);
        }
        catch (NumberParseException)
        {
            return false;
        }
    }

    /// <summary>
    /// Parses <paramref name="input"/> with the formatter's culture as the region of a number without a country prefix.
    /// Throws <see cref="NumberParseException"/> for input that is no phone number.
    /// </summary>
    protected PhoneNumber? ParseInput(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        return PhoneNumberUtil.Parse(input, RegionOf(Culture));
    }

    // The culture's region, read off its name: a culture without a Windows LCID (4096, as en-BE and every ICU-only
    // culture) still has one. A neutral or the invariant culture has none, so only a number with a country prefix parses.
    private static string? RegionOf(CultureInfo culture)
    {
        if (culture.IsNeutralCulture || string.IsNullOrEmpty(culture.Name))
        {
            return null;
        }

        try
        {
            return new RegionInfo(culture.Name).TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}