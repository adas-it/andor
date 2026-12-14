namespace Andor.Identity.RestApi.Controllers;

/// <summary>The consent screen of an MCP client: who asks, the texts in the person's language and the request to post back.</summary>
public sealed record McpConsentViewModel(string ClientName, McpConsentTexts Texts, IReadOnlyList<KeyValuePair<string, string>> Parameters)
{
    public static McpConsentTexts TextsFor(string? acceptLanguage, bool canWrite)
    {
        var tag = (acceptLanguage ?? string.Empty).Split(',')[0].Trim().ToLowerInvariant();
        if (tag.StartsWith("en", StringComparison.Ordinal))
            return new("en", "Connect {0} to Lareo",
                "{0} will be able to read the accounts you are a member of: movements, categories, cards and bills, balance and budget. "
                + (canWrite
                    ? "Where you can edit, it can also change movements: category, date, value, name and description. It cannot create or delete them."
                    : "It cannot change anything."),
                "In a shared account this includes what the other members entered. The data goes to {0} only when you ask it something.",
                "You can end the connection at any time in the app, under Connections.",
                "Allow", "Cancel");
        if (tag.StartsWith("es", StringComparison.Ordinal))
            return new("es", "Conectar {0} a Lareo",
                "{0} podrá leer las cuentas de las que eres miembro: movimientos, categorías, tarjetas y facturas, saldo y presupuesto. "
                + (canWrite
                    ? "Donde puedas editar, también podrá cambiar movimientos: categoría, fecha, valor, nombre y descripción. No puede crearlos ni borrarlos."
                    : "No puede cambiar nada."),
                "En una cuenta compartida esto incluye lo que registraron los demás miembros. Los datos van a {0} solo cuando le preguntas algo.",
                "Puedes terminar la conexión cuando quieras en la app, en Conexiones.",
                "Permitir", "Cancelar");
        return new("pt-BR", "Conectar {0} ao Lareo",
            "{0} vai poder ler as contas de que você participa: movimentos, categorias, cartões e faturas, saldo e orçamento. "
            + (canWrite
                ? "Onde você pode editar, também vai poder alterar movimentos: categoria, data, valor, nome e descrição. Não pode criar nem apagar."
                : "Não pode alterar nada."),
            "Numa conta compartilhada isso inclui o que os outros membros lançaram. Os dados vão para o {0} só quando você pergunta algo.",
            "Você pode encerrar a conexão quando quiser no app, em Conexões.",
            "Permitir", "Cancelar");
    }
}

public sealed record McpConsentTexts(string Language, string Title, string Reads, string Shared, string Revoke, string Allow, string Cancel);
