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

    [Fact]
    public void BuildMessage_WithChart_AttachesPng()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("12.5kWh", new DateOnly(2026, 2, 17), png);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Equal("solar@example.com", message.From.Mailboxes.First().Address);
        Assert.Equal(2, message.To.Mailboxes.Count());
        Assert.Contains("12.5kWh", message.TextBody);
        Assert.Contains("February", message.Subject);
        Assert.True(message.Attachments.Any(), "Expected chart attachment");
    }

    [Fact]
    public void BuildMessage_ZeroProductionWithChart_StillAttaches()
    {
        // New behavior: no HasProduction gating. Chart attaches whenever ChartPng is non-null,
        // even on a zero-production day. Empty-bar charts still carry grid-import info.
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), png);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.Contains("0.00kWh", message.TextBody);
        Assert.True(message.Attachments.Any(), "Chart should attach on zero-production days too");
    }

    [Fact]
    public void BuildMessage_NullChart_NoAttachment()
    {
        var report = new SolarReport("0.00kWh", new DateOnly(2026, 2, 17), null);

        var message = EmailReporter.BuildMessage(report, TestSmtp);

        Assert.False(message.Attachments.Any(), "No attachment when ChartPng is null");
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

        Assert.Contains("Solar Production: 28.51kWh", message.TextBody);
        Assert.Contains("Low-carbon: 10.30kWh", message.TextBody);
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
    }
}
