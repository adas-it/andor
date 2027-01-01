namespace Andor.Identity.RestApi.Controllers;

/// <summary>The consent screen of an MCP client: who asks, the texts in the person's language and the request to post back.</summary>
public sealed record McpConsentViewModel(string ClientName, McpConsentTexts Texts, IReadOnlyList<KeyValuePair<string, string>> Parameters)
{
    public static McpConsentTexts TextsFor(string? acceptLanguage, bool canWrite, bool planning)
    {
        var tag = (acceptLanguage ?? string.Empty).Split(',')[0].Trim().ToLowerInvariant();
        if (tag.StartsWith("en", StringComparison.Ordinal))
            return new("en", "Connect {0} to Lemven",
                "{0} will be able to read the accounts you are a member of: movements, categories, cards and bills, balance and budget. "
                + (planning ? "Also tasks, assets, projects, investments and the summary for the IRS. " : string.Empty)
                + (canWrite
                    ? "Where you can edit, it can also change movements (category, date, value, name and description), create the ones of a document you give it, and keep the rules about documents that every member shares. It cannot delete movements."
                      + (planning ? " It can also create and complete tasks (paying one records its movement), create assets and projects, update what an asset or investment is worth, change how a movement repeats (which removes or replaces the planned ones that follow) and change the budget." : string.Empty)
                    : "It cannot change anything."),
                "In a shared account this includes what the other members entered. The data goes to {0} only when you ask it something.",
                "You can end the connection at any time in the app, under Connections.",
                "Allow", "Cancel");
        if (tag.StartsWith("es", StringComparison.Ordinal))
            return new("es", "Conectar {0} a Lemven",
                "{0} podrá leer las cuentas de las que eres miembro: movimientos, categorías, tarjetas y facturas, saldo y presupuesto. "
                + (planning ? "También tareas, bienes, proyectos, inversiones y el resumen para el IRS. " : string.Empty)
                + (canWrite
                    ? "Donde puedas editar, también podrá cambiar movimientos (categoría, fecha, valor, nombre y descripción), crear los de un documento que le des y guardar las reglas sobre documentos que comparten todos los miembros. No puede borrar movimientos."
                      + (planning ? " También podrá crear y completar tareas (pagar una registra su movimiento), crear bienes y proyectos, actualizar cuánto vale un bien o una inversión, cambiar cómo se repite un movimiento (lo que quita o sustituye los previstos siguientes) y cambiar el presupuesto." : string.Empty)
                    : "No puede cambiar nada."),
                "En una cuenta compartida esto incluye lo que registraron los demás miembros. Los datos van a {0} solo cuando le preguntas algo.",
                "Puedes terminar la conexión cuando quieras en la app, en Conexiones.",
                "Permitir", "Cancelar");
        return new("pt-BR", "Conectar {0} ao Lemven",
            "{0} vai poder ler as contas de que você participa: movimentos, categorias, cartões e faturas, saldo e orçamento. "
            + (planning ? "Também tarefas, bens, projetos, investimentos e o resumo para o IRS. " : string.Empty)
            + (canWrite
                ? "Onde você pode editar, também vai poder alterar movimentos (categoria, data, valor, nome e descrição), criar os de um documento que você der a ele e guardar as regras sobre documentos que todos os membros compartilham. Não pode apagar movimentos."
                  + (planning ? " Também vai poder criar e concluir tarefas (pagar uma lança o movimento dela), criar bens e projetos, atualizar quanto vale um bem ou investimento, mudar como um movimento se repete (o que tira ou substitui os previstos seguintes) e mudar o orçamento." : string.Empty)
                : "Não pode alterar nada."),
            "Numa conta compartilhada isso inclui o que os outros membros lançaram. Os dados vão para o {0} só quando você pergunta algo.",
            "Você pode encerrar a conexão quando quiser no app, em Conexões.",
            "Permitir", "Cancelar");
    }
}

public sealed record McpConsentTexts(string Language, string Title, string Reads, string Shared, string Revoke, string Allow, string Cancel);
