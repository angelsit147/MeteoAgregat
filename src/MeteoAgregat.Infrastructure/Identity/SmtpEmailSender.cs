using MailKit.Net.Smtp;
using MailKit.Security;
using MeteoAgregat.Core.Accounts;
using Microsoft.Extensions.Options;
using MimeKit;

namespace MeteoAgregat.Infrastructure.Identity;

// SMTP-відправник передає лист відновлення через TLS з обмеженим часом операції.
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, TimeProvider clock) : IEmailSender
{
    public async Task SendResetAsync(string recipient, Uri resetLink, CancellationToken token)
    {
        var o = options.Value;
        if (!o.Enabled)
            throw new EmailDeliveryException();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(o.TimeoutSeconds), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(o.Sender));
            message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = "MeteoAgregat — відновлення пароля";
            message.Body = new TextPart("plain")
            {
                Text =
                    "Для відновлення пароля відкрийте посилання:\n"
                    + resetLink.AbsoluteUri
                    + "\nПосилання одноразове й чинне не довше 30 хвилин. Якщо ви не надсилали запит, проігноруйте лист.",
            };
            using var smtp = new SmtpClient { Timeout = o.TimeoutSeconds * 1000 };
            await smtp.ConnectAsync(
                o.Host,
                o.Port,
                o.TlsMode == "StartTls" ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect,
                linked.Token
            );
            if (o.UseAuthentication)
                await smtp.AuthenticateAsync(
                    o.Username ?? throw new EmailDeliveryException(),
                    o.Password ?? throw new EmailDeliveryException(),
                    linked.Token
                );
            await smtp.SendAsync(message, linked.Token);
            await smtp.DisconnectAsync(true, linked.Token);
        }
        // Вичерпання власного строку надсилання відрізняється від скасування викликачем.
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new EmailDeliveryException();
        }
        catch (Exception e)
            when (e
                    is MailKit.ProtocolException
                        or MailKit.CommandException
                        or IOException
                        or System.Net.Sockets.SocketException
                        or AuthenticationException
                        or SslHandshakeException
                        or System.Security.Authentication.AuthenticationException
                        or NotSupportedException
                        or MailKit.ServiceNotConnectedException
                        or MailKit.ServiceNotAuthenticatedException
            )
        {
            throw new EmailDeliveryException();
        }
    }
}
