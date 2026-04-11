using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Serilog;
using SolarAnnounce.Models;
using SolarAnnounce.Options;

namespace SolarAnnounce.Services;

public class EmailReporter : IEmailReporter
{
    private readonly SmtpOptions _options;

    public EmailReporter(SmtpOptions options)
    {
        _options = options;
    }

    public static MimeMessage BuildMessage(SolarReport report, SmtpOptions options)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(options.FromAddress));
        foreach (var recipient in options.Recipients)
            message.To.Add(MailboxAddress.Parse(recipient));

        message.Subject = $"Solar Production for {report.ReportDate:dddd MMMM dd}";

        var textLines = new List<string>
        {
            $"Solar Production: {report.DailyEnergy}",
        };
        if (report.LowCarbonEnergy is not null)
        {
            textLines.Add($"Low-carbon: {report.LowCarbonEnergy}");
        }
        var builder = new BodyBuilder
        {
            TextBody = string.Join("\n", textLines),
        };

        if (report.ChartPng is not null)
        {
            builder.Attachments.Add("solarchart.png", report.ChartPng,
                new ContentType("image", "png"));
        }

        message.Body = builder.ToMessageBody();
        return message;
    }

    public async Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(report, _options);

        using var client = new SmtpClient();
        await client.ConnectAsync(_options.Host, _options.Port, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_options.User, _options.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        Log.Information("Email sent to {Recipients}: {Subject}", _options.Recipients, message.Subject);
    }
}
