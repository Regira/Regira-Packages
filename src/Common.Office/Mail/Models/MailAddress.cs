using Regira.Office.Mail.Abstractions;
using Regira.Office.Mail.Exceptions;
using Regira.Utilities;

namespace Regira.Office.Mail.Models;

public record MailAddress : IMailAddress
{
    private string _email = null!;

    public string? DisplayName { get; set; }
    public string Email
    {
        get => _email;
        set
        {
            if (!RegexUtility.IsValidEmail(value))
            {
                throw new EmailFormatException(value);
            }
            _email = value;
        }
    }


    public static implicit operator string(MailAddress mailAddress)
    {
        return mailAddress.Email;
    }
    /// <summary>
    /// Reads a bare address (<c>no-reply@example.com</c>) or one with a display name
    /// (<c>My App &lt;no-reply@example.com&gt;</c>, the name optionally in double quotes).
    /// </summary>
    /// <exception cref="EmailFormatException">The input holds no valid e-mail address.</exception>
    public static implicit operator MailAddress(string email)
    {
        var trimmed = email?.Trim();
        if (trimmed != null && trimmed.EndsWith('>'))
        {
            var open = trimmed.LastIndexOf('<');
            if (open >= 0)
            {
                var address = trimmed[(open + 1)..^1].Trim();
                if (!RegexUtility.IsValidEmail(address))
                {
                    throw new EmailFormatException(email);
                }
                var name = trimmed[..open].Trim();
                if (name.Length >= 2 && name[0] == '"' && name[^1] == '"')
                {
                    name = name[1..^1].Trim();
                }
                return new() { Email = address, DisplayName = name.Length > 0 ? name : null };
            }
        }
        return new() { Email = email! };
    }

    public override string ToString()
    {
        if (!string.IsNullOrEmpty(DisplayName))
        {
            return $"{DisplayName} <{Email}>";
        }
        return Email;
    }
}