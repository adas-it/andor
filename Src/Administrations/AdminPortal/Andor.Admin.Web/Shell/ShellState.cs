namespace Andor.Admin.Web.Shell;

/// <summary>UI state of the application shell, scoped to the Blazor circuit.</summary>
public sealed class ShellState
{
    public bool SidebarCollapsed { get; private set; }

    public event Action? Changed;

    public void ToggleSidebar()
    {
        SidebarCollapsed = !SidebarCollapsed;
        Changed?.Invoke();
    }
}

/// <summary>Who is signed in and to which server. Placeholder until authentication (BFF) is implemented.</summary>
public sealed record ShellUser(string DisplayName, string Initials, string Server);

public sealed class ShellOptions
{
    public const string SectionName = "Shell";

    /// <summary>Address of the Andor management server shown under the user name.</summary>
    public string ServerAddress { get; set; } = "localhost";
}