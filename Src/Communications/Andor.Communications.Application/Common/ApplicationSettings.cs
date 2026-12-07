namespace Andor.Application.Common;

public class ApplicationSettings
{
    public SmtpConfig? SmtpConfig { get; set; }

    /// <summary>Inbox of the "Contact us" messages. Without it they go to the SMTP account itself.</summary>
    public string? ContactEmail { get; set; }
}

public class SmtpConfig
{
    public string? Smtp { get; set; }
    public int? Port { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? DisplayName { get; set; }
    public string? EmailTest { get; set; }
}
