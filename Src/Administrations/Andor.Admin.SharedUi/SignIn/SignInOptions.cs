namespace Andor.Admin.SharedUi.SignIn;

public sealed class SignInOptions
{
    public const string SectionName = "SignIn";

    public string ServerName { get; set; } = "localhost";
    public string[] IdentityProviders { get; set; } = [];
}

/// <summary>An enabled external identity provider offered on the sign-in form.</summary>
public sealed class SignInProvider
{
    public string Key { get; set; } = "";

    public string Name { get; set; } = "";
}
