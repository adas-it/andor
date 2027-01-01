namespace Andor.Identity.RestApi.Controllers;

/// <summary>The texts of the Lemven "forgot password" and "new password" pages, in the browser's language.</summary>
public sealed record LemvenPasswordTexts(
    string Language,
    string ForgotTitle,
    string ForgotIntro,
    string Username,
    string SendLink,
    string Sent,
    string BackToSignIn,
    string ResetTitle,
    string ResetIntro,
    string NewPassword,
    string ConfirmPassword,
    string Save,
    string Done,
    string GoToLemven,
    string Mismatch,
    string Policy,
    string Reused,
    string InvalidLink,
    string Locked,
    string Failed)
{
    public static LemvenPasswordTexts For(string? acceptLanguage)
    {
        var tag = (acceptLanguage ?? string.Empty).Split(',')[0].Trim().ToLowerInvariant();
        if (tag.StartsWith("en", StringComparison.Ordinal))
            return new("en", "Forgot your password?", "Tell us your user and, if it exists, we send a link to reset the password to its e-mail.",
                "User or e-mail", "Send the link", "If the account exists, the link is on its way. Check your e-mail.", "Back to sign in",
                "Choose a new password", "Use a password you do not use anywhere else.", "New password", "Confirm the new password", "Save the password",
                "Done! Your password was changed.", "Go to Lemven", "The passwords do not match.",
                "The password is too weak. Use at least {0} characters, with upper and lower case letters, a number and a symbol.",
                "That password was used before. Choose another one.", "This link is not valid or has expired. Ask for a new one.",
                "The account is locked for a while. Try again later.", "It was not possible to change the password. Try again.");
        if (tag.StartsWith("es", StringComparison.Ordinal))
            return new("es", "¿Olvidaste la contraseña?", "Dinos tu usuario y, si existe, enviamos a su correo un enlace para crear otra contraseña.",
                "Usuario o correo", "Enviar el enlace", "Si la cuenta existe, el enlace está en camino. Revisa tu correo.", "Volver a entrar",
                "Elige una nueva contraseña", "Usa una contraseña que no uses en ningún otro sitio.", "Nueva contraseña", "Confirma la nueva contraseña",
                "Guardar la contraseña", "¡Listo! Tu contraseña fue cambiada.", "Ir a Lemven", "Las contraseñas no coinciden.",
                "La contraseña es débil. Usa al menos {0} caracteres, con mayúsculas, minúsculas, un número y un símbolo.",
                "Esa contraseña ya fue usada. Elige otra.", "Este enlace no es válido o expiró. Pide uno nuevo.",
                "La cuenta está bloqueada por un tiempo. Inténtalo más tarde.", "No fue posible cambiar la contraseña. Inténtalo de nuevo.");
        return new("pt-BR", "Esqueceu a senha?", "Informe seu usuário e, se ele existir, enviamos para o e-mail dele um link para criar outra senha.",
            "Usuário ou e-mail", "Enviar o link", "Se a conta existir, o link está a caminho. Confira seu e-mail.", "Voltar para entrar",
            "Escolha uma nova senha", "Use uma senha que você não usa em nenhum outro lugar.", "Nova senha", "Confirme a nova senha", "Salvar a senha",
            "Pronto! Sua senha foi alterada.", "Ir para o Lemven", "As senhas não conferem.",
            "A senha é fraca. Use pelo menos {0} caracteres, com maiúsculas, minúsculas, um número e um símbolo.",
            "Essa senha já foi usada. Escolha outra.", "Este link não é válido ou expirou. Peça um novo.",
            "A conta está bloqueada por um tempo. Tente de novo mais tarde.", "Não foi possível alterar a senha. Tente de novo.");
    }

    /// <summary>The text of an error code of the change-password screen.</summary>
    public string ErrorText(string? code, int minimumLength) => code switch
    {
        null or "" => string.Empty,
        ChangePasswordErrors.PasswordMismatch => Mismatch,
        ChangePasswordErrors.Policy or ChangePasswordErrors.PasswordRequired => string.Format(Policy, minimumLength),
        ChangePasswordErrors.PasswordReused => Reused,
        ChangePasswordErrors.InvalidLink => InvalidLink,
        ChangePasswordErrors.AccountLocked => Locked,
        _ => Failed,
    };
}
