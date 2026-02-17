using Xunit;
using MimeKit;
using SolarAnnounce.Models;
using SolarAnnounce.Services;

namespace SolarAnnounce.Tests.Services;

public class EmailReporterTests
{
    private const string From = "solar@example.com";
    private static readonly string[] Recipients = ["user1@example.com", "user2@example.com"];

    [Fact]
    public void BuildMessage_WithProduction_AttachesChart()
    {
        var screenshot = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("12.5kWh", new DateTime(2026, 2, 17, 18, 0, 0), screenshot);

        var message = EmailReporter.BuildMessage(report, From, Recipients);

        Assert.Equal(From, message.From.Mailboxes.First().Address);
        Assert.Equal(2, message.To.Mailboxes.Count());
        Assert.Contains("12.5kWh", message.TextBody);
        Assert.Contains("February", message.Subject);
        // Should have attachment
        Assert.True(message.Attachments.Any(), "Expected chart attachment");
    }

    [Fact]
    public void BuildMessage_ZeroProduction_NoAttachment()
    {
        var report = new SolarReport("0kWh", new DateTime(2026, 2, 17, 18, 0, 0), null);

        var message = EmailReporter.BuildMessage(report, From, Recipients);

        Assert.Contains("0kWh", message.TextBody);
        Assert.False(message.Attachments.Any(), "Expected no attachment for zero production");
    }

    [Fact]
    public void BuildMessage_SubjectContainsDateAndDay()
    {
        var report = new SolarReport("8kWh", new DateTime(2026, 2, 17, 18, 0, 0), new byte[] { 1 });

        var message = EmailReporter.BuildMessage(report, From, Recipients);

        Assert.Contains("Tuesday", message.Subject);
        Assert.Contains("February 17", message.Subject);
    }
}
