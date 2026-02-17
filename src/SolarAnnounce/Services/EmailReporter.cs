using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Serilog;
using SolarAnnounce.Models;

namespace SolarAnnounce.Services;

public class EmailReporter : IEmailReporter
{
    private readonly string _smtpHost;
    private readonly int _smtpPort;
    private readonly string _smtpUser;
    private readonly string _smtpPassword;
    private readonly string _fromAddress;
    private readonly string[] _recipients;

    public EmailReporter(
        string smtpHost, int smtpPort, string smtpUser, string smtpPassword,
        string fromAddress, string[] recipients)
    {
        _smtpHost = smtpHost;
        _smtpPort = smtpPort;
        _smtpUser = smtpUser;
        _smtpPassword = smtpPassword;
        _fromAddress = fromAddress;
        _recipients = recipients;
    }

    public static MimeMessage BuildMessage(SolarReport report, string from, string[] recipients)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(from));
        foreach (var recipient in recipients)
            message.To.Add(MailboxAddress.Parse(recipient));

        message.Subject = $"Solar Production for {report.ReportDate:dddd MMMM dd}";

        var builder = new BodyBuilder
        {
            TextBody = $"Solar Production: {report.DailyEnergy}"
        };

        if (report.HasProduction && report.ChartScreenshot is not null)
        {
            builder.Attachments.Add("solarchart.png", report.ChartScreenshot,
                new ContentType("image", "png"));
        }

        message.Body = builder.ToMessageBody();
        return message;
    }

    public async Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(report, _fromAddress, _recipients);

        using var client = new SmtpClient();
        await client.ConnectAsync(_smtpHost, _smtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_smtpUser, _smtpPassword, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        Log.Information("Email sent to {Recipients}: {Subject}", _recipients, message.Subject);
    }
}
