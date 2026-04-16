using System.Net.Sockets;
using System.Text;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.Utils;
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

        var builder = new BodyBuilder();

        // Plain-text fallback for clients that don't render HTML. Uses the
        // same labels so it's identical semantically to the HTML version.
        var textLines = new List<string>
        {
            $"Solar Production: {report.DailyEnergy}",
        };
        if (report.LowCarbonEnergy is not null)
        {
            textLines.Add($"Low-carbon grid energy consumed: {report.LowCarbonEnergy}");
        }
        builder.TextBody = string.Join("\n", textLines);

        // HTML body. Layout:
        //   Solar Production: XX.XXkWh
        //   [inline chart image]
        //   Low-carbon grid energy consumed: XX.XXkWh
        // The chart is attached as a linked (inline) resource via a CID reference
        // rather than as a downloadable attachment, so it renders inside the body.
        var html = new StringBuilder();
        html.Append("<html><body style=\"font-family: -apple-system, system-ui, sans-serif; font-size: 15px;\">");
        html.Append($"<p>Solar Production: {report.DailyEnergy}</p>");

        if (report.ChartPng is not null)
        {
            var imagePart = builder.LinkedResources.Add("solarchart.png", report.ChartPng);
            imagePart.ContentId = MimeUtils.GenerateMessageId();
            imagePart.ContentType.MediaType = "image";
            imagePart.ContentType.MediaSubtype = "png";
            html.Append($"<p><img src=\"cid:{imagePart.ContentId}\" alt=\"Solar production chart\" style=\"max-width: 100%; height: auto;\"></p>");
        }

        if (report.LowCarbonEnergy is not null)
        {
            html.Append($"<p>Low-carbon grid energy consumed: {report.LowCarbonEnergy}</p>");
        }

        html.Append("</body></html>");
        builder.HtmlBody = html.ToString();

        message.Body = builder.ToMessageBody();
        return message;
    }

    private static readonly TimeSpan[] RetryDelays =
    {
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
    };

    private static bool IsTransient(Exception ex) =>
        ex is SocketException or IOException or SslHandshakeException;

    public async Task SendDailyReportAsync(SolarReport report, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(report, _options);

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await SendMessageViaSmtpAsync(message, cancellationToken);
                break;
            }
            catch (Exception ex) when (attempt < RetryDelays.Length && IsTransient(ex))
            {
                Log.Warning(ex, "Email send attempt {Attempt} failed, retrying in {Delay}s",
                    attempt + 1, RetryDelays[attempt].TotalSeconds);
                await DelayAsync(RetryDelays[attempt], cancellationToken);
            }
        }

        Log.Information("Email sent to {Recipients}: {Subject}", _options.Recipients, message.Subject);
    }

    protected virtual async Task SendMessageViaSmtpAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient();
        await client.ConnectAsync(_options.Host, _options.Port, SecureSocketOptions.StartTls, cancellationToken);
        await client.AuthenticateAsync(_options.User, _options.Password, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    protected virtual Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, cancellationToken);
}
