namespace Andor.Admin.SharedUi.SignIn;

public sealed class SignInOptions
{
    public const string SectionName = "SignIn";

    public string ServerName { get; set; } = "localhost";
    public string[] IdentityProviders { get; set; } = [];
}
