namespace Regira.Office.Mail.Abstractions;

public interface IMailResponse
{
    /// <summary>
    /// True whenever a sending backend's <c>Send</c> returns: SendGrid, Mailgun and MailKit throw
    /// <see cref="Regira.Office.Mail.Exceptions.MailException"/> on a refusal instead, so check for that exception rather
    /// than for <c>false</c>. <c>DummyMailer</c> returns <c>false</c> (office.mail.instructions → Exceptions).
    /// </summary>
    bool Success { get; }
    string? Status { get; set; }
    string? Content { get; set; }
    Exception? Exception { get; set; }
}