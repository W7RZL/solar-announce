namespace SolarAnnounce.Options;

/// <summary>
/// SMTP configuration for the email reporter. Extracted from Program.cs locals
/// so EmailReporter can take a single options parameter instead of six.
/// </summary>
public record SmtpOptions(
    string Host,
    int Port,
    string User,
    string Password,
    string FromAddress,
    string[] Recipients);
