namespace Andor.Identity.RestApi.Controllers;

/// <summary>The texts of the Lemven sign-in page (the one Claude's connection goes through), in the browser's language.</summary>
public sealed record LemvenLoginTexts(string Language, string Title, string Intro, string Username, string Password,
    string ForgotPassword, string Submit, string Provider, string InvalidCredentials, string ExternalFailed)
{
    public static LemvenLoginTexts For(string? acceptLanguage)
    {
        var tag = (acceptLanguage ?? string.Empty).Split(',')[0].Trim().ToLowerInvariant();
        if (tag.StartsWith("en", StringComparison.Ordinal))
            return new("en", "Sign in", "Sign in to your Lemven account to connect it.", "User", "Password", "Forgot password?",
                "Sign in", "Continue with {0}", "Wrong user or password.", "It was not possible to sign in with that provider.");
        if (tag.StartsWith("es", StringComparison.Ordinal))
            return new("es", "Entrar", "Entra en tu cuenta de Lemven para conectarla.", "Usuario", "Contraseña",
                "¿Olvidaste la contraseña?", "Entrar", "Continuar con {0}", "Usuario o contraseña incorrectos.",
                "No fue posible entrar con ese proveedor.");
        return new("pt-BR", "Entrar", "Entre na sua conta Lemven para fazer a conexão.", "Usuário", "Senha", "Esqueci a senha",
            "Entrar", "Continuar com {0}", "Usuário ou senha incorretos.", "Não foi possível entrar com esse provedor.");
    }
}
