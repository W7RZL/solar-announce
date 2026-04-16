using System.Net.Sockets;
using MailKit.Security;
using Xunit;
using MimeKit;
using SolarAnnounce.Models;
using SolarAnnounce.Options;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class EmailReporterTests
{
    private static readonly SmtpOptions TestSmtp = new(
        Host: "smtp.test",
        Port: 587,
        User: "u",
        Password: "p",
        FromAddress: "solar@example.com",
        Recipients: new[] { "user1@example.com", "user2@example.com" });

    /// <summary>
    /// The chart is embedded as an inline (LinkedResource) image inside the HTML body,
    /// not as a MIME attachment. MimeKit exposes the inline image via BodyParts, not
    /// via Attachments. This helper walks BodyParts and returns true if any part is
    /// a PNG image.
    /// </summary>
    private static bool HasInlinePngImage(MimeMessage message) =>
        message.BodyParts
            .OfType<MimePart>()
            .Any(p => p.ContentType.IsMimeType("image", "png"));

    [Fact]
    public void BuildMessage_WithChart_EmbedsInlinePng()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("12.5kWh", new DateOnly(2026, 2, 17), png);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Equal("solar@example.com", message.From.Mailboxes.First().Address);
        Assert.Equal(2, message.To.Mailboxes.Count());
        Assert.Contains("12.5kWh", message.TextBody);
        Assert.Contains("12.5kWh", message.HtmlBody);
        Assert.Contains("February", message.Subject);
        Assert.True(HasInlinePngImage(message), "Expected inline PNG body part");
        // The chart should be referenced via a CID in the HTML body so clients render
        // it between the solar line and the low-carbon line.
        Assert.Contains("cid:", message.HtmlBody);
    }

    [Fact]
    public void BuildMessage_ZeroProductionWithChart_StillEmbedsPng()
    {
        // No HasProduction gating. Chart embeds whenever ChartPng is non-null,
        // even on a zero-production day. Empty-bar charts still carry grid-import info.
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), png);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Contains("0.00kWh", message.TextBody);
        Assert.True(HasInlinePngImage(message), "Chart should embed on zero-production days too");
    }

    [Fact]
    public void BuildMessage_NullChart_NoInlineImage()
    {
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), null);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.False(HasInlinePngImage(message), "No inline image when ChartPng is null");
        // HTML body should still render the text without a cid: reference.
        Assert.DoesNotContain("cid:", message.HtmlBody);
    }

    [Fact]
    public void BuildMessage_SubjectContainsDateAndDay()
    {
        var report = new SolarReport("8.00kWh", new DateOnly(2026, 2, 17), new byte[] { 1 });

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Contains("Tuesday", message.Subject);
        Assert.Contains("February 17", message.Subject);
    }

    [Fact]
    public void BuildMessage_WithLowCarbon_IncludesLowCarbonLine()
    {
        var report = new SolarReport(
            DailyEnergy: "28.51kWh",
            ReportDate: new DateOnly(2026, 4, 10),
            ChartPng: new byte[] { 1 },
            LowCarbonEnergy: "10.30kWh");

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        // Plain-text fallback
        Assert.Contains("Solar Production: 28.51kWh", message.TextBody);
        Assert.Contains("Low-carbon grid energy consumed: 10.30kWh", message.TextBody);
        // HTML body carries the same labels
        Assert.Contains("Solar Production: 28.51kWh", message.HtmlBody);
        Assert.Contains("Low-carbon grid energy consumed: 10.30kWh", message.HtmlBody);
    }

    [Fact]
    public void BuildMessage_NullLowCarbon_NoLowCarbonLine()
    {
        var report = new SolarReport(
            DailyEnergy: "28.51kWh",
            ReportDate: new DateOnly(2026, 4, 10),
            ChartPng: new byte[] { 1 },
            LowCarbonEnergy: null);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Contains("Solar Production: 28.51kWh", message.TextBody);
        Assert.DoesNotContain("Low-carbon", message.TextBody);
        Assert.DoesNotContain("Low-carbon", message.HtmlBody);
    }

    [Fact]
    public void BuildMessage_HtmlBody_OrdersSolarAboveImageAboveLowCarbon()
    {
        var report = new SolarReport(
            DailyEnergy: "28.51kWh",
            ReportDate: new DateOnly(2026, 4, 10),
            ChartPng: new byte[] { 1 },
            LowCarbonEnergy: "14.60kWh");

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.NotNull(message.HtmlBody);
        var html = message.HtmlBody;
        var solarIdx = html.IndexOf("Solar Production", StringComparison.Ordinal);
        var imgIdx = html.IndexOf("<img", StringComparison.Ordinal);
        var lowCarbonIdx = html.IndexOf("Low-carbon", StringComparison.Ordinal);

        Assert.True(solarIdx >= 0, "HTML must contain 'Solar Production'");
        Assert.True(imgIdx >= 0, "HTML must contain an <img> tag");
        Assert.True(lowCarbonIdx >= 0, "HTML must contain 'Low-carbon'");
        Assert.True(solarIdx < imgIdx, "Solar Production line must be above the image");
        Assert.True(imgIdx < lowCarbonIdx, "Low-carbon line must be below the image");
    }
}

public class EmailReporterRetryTests
{
    private static readonly SmtpOptions TestSmtp = new(
        Host: "smtp.test",
        Port: 587,
        User: "u",
        Password: "p",
        FromAddress: "solar@example.com",
        Recipients: new[] { "user@example.com" });

    private static readonly SolarReport TestReport =
        new("12.5kWh", new DateOnly(2026, 4, 15), new byte[] { 1 });

    /// <summary>
    /// Subclass that replaces SMTP transport and delay with fakes.
    /// Queue exceptions to throw on successive attempts; once the queue
    /// is empty the send succeeds.
    /// </summary>
    private sealed class FakeEmailReporter : EmailReporter
    {
        private readonly Queue<Exception> _failures;

        public int SendAttempts { get; private set; }
        public List<TimeSpan> DelaysObserved { get; } = new();

        public FakeEmailReporter(params Exception[] failures) : base(TestSmtp)
        {
            _failures = new Queue<Exception>(failures);
        }

        protected override Task SendMessageViaSmtpAsync(MimeMessage message, CancellationToken cancellationToken)
        {
            SendAttempts++;
            return _failures.Count > 0 ? Task.FromException(_failures.Dequeue()) : Task.CompletedTask;
        }

        protected override Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            DelaysObserved.Add(delay);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SendDailyReport_SucceedsFirstAttempt_NoRetry()
    {
        var reporter = new FakeEmailReporter();

        await reporter.SendDailyReportAsync(TestReport);

        Assert.Equal(1, reporter.SendAttempts);
        Assert.Empty(reporter.DelaysObserved);
    }

    [Fact]
    public async Task SendDailyReport_TransientThenSuccess_Retries()
    {
        var reporter = new FakeEmailReporter(
            new SocketException(11));

        await reporter.SendDailyReportAsync(TestReport);

        Assert.Equal(2, reporter.SendAttempts);
        Assert.Single(reporter.DelaysObserved);
        Assert.Equal(TimeSpan.FromSeconds(2), reporter.DelaysObserved[0]);
    }

    [Fact]
    public async Task SendDailyReport_MultipleTransientThenSuccess_RetriesWithBackoff()
    {
        var reporter = new FakeEmailReporter(
            new SocketException(11),
            new IOException("connection reset"),
            new SslHandshakeException("handshake failed"));

        await reporter.SendDailyReportAsync(TestReport);

        Assert.Equal(4, reporter.SendAttempts);
        Assert.Equal(3, reporter.DelaysObserved.Count);
        Assert.Equal(TimeSpan.FromSeconds(2), reporter.DelaysObserved[0]);
        Assert.Equal(TimeSpan.FromSeconds(4), reporter.DelaysObserved[1]);
        Assert.Equal(TimeSpan.FromSeconds(8), reporter.DelaysObserved[2]);
    }

    [Fact]
    public async Task SendDailyReport_AllAttemptsTransient_ThrowsAfterExhaustingRetries()
    {
        var reporter = new FakeEmailReporter(
            new SocketException(11),
            new SocketException(11),
            new SocketException(11),
            new SocketException(11));

        await Assert.ThrowsAsync<SocketException>(
            () => reporter.SendDailyReportAsync(TestReport));

        Assert.Equal(4, reporter.SendAttempts);
        Assert.Equal(3, reporter.DelaysObserved.Count);
    }

    [Fact]
    public async Task SendDailyReport_NonTransientError_ThrowsImmediately()
    {
        var reporter = new FakeEmailReporter(
            new AuthenticationException("bad credentials"));

        await Assert.ThrowsAsync<AuthenticationException>(
            () => reporter.SendDailyReportAsync(TestReport));

        Assert.Equal(1, reporter.SendAttempts);
        Assert.Empty(reporter.DelaysObserved);
    }
}
