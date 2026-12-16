using Regira.IO.Abstractions;

namespace Regira.Office.Mail.Abstractions;

/// <summary>
/// Sends mail through the registered backend. SendGrid, Mailgun and MailKit throw
/// <see cref="Regira.Office.Mail.Exceptions.MailException"/> when the provider or SMTP server refuses a message, so a
/// returned <see cref="IMailResponse"/> has <c>Success</c> true; <c>DummyMailer</c> returns <c>false</c> and sends nothing.
/// </summary>
public interface IMailService
{
    /// <exception cref="Regira.Office.Mail.Exceptions.MailException">The provider or SMTP server refused the message, or an attachment has no file name or no content.</exception>
    Task<IMailResponse> Send(IMailAddress sender, IEnumerable<IMailRecipient> recipients, string? subject, string? message, bool isHtml = true, IEnumerable<INamedFile>? attachments = null, CancellationToken cancellationToken = default);
    /// <exception cref="Regira.Office.Mail.Exceptions.MailException">The provider or SMTP server refused the message, or an attachment has no file name or no content.</exception>
    Task<IMailResponse> Send(IMessageObject message, CancellationToken cancellationToken = default);
}