// Browser side of the ConfigVault screen. Every call goes to the portal's own /api/vault/* endpoints, which forward
// to the vault's management API with the signed-in administrator's token. Secret values are only ever sent, never read.
export function getJson(path) {
    return send(path, "GET", null);
}

export async function sendJson(path, method, payload) {
    const antiforgeryResponse = await fetch(new URL("api/antiforgery", document.baseURI), {
        credentials: "same-origin",
        headers: { Accept: "application/json" }
    });
    if (!antiforgeryResponse.ok) {
        return { ok: false, status: antiforgeryResponse.status, data: null, errors: [], messages: [] };
    }

    const { token } = await antiforgeryResponse.json();
    return send(path, method, payload, token);
}

export async function copyText(value) {
    if (!navigator.clipboard?.writeText)
        throw new Error("Clipboard access is not available.");

    await navigator.clipboard.writeText(value);
}

async function send(path, method, payload, token) {
    const headers = { Accept: "application/json" };
    const init = { method, credentials: "same-origin", headers, cache: "no-store" };
    if (token) {
        headers["RequestVerificationToken"] = token;
    }
    if (payload !== null && payload !== undefined) {
        headers["Content-Type"] = "application/json";
        init.body = JSON.stringify(payload);
    }

    const response = await fetch(new URL(path, document.baseURI), init);
    const contentType = response.headers.get("content-type") ?? "";
    const body = contentType.includes("json") ? await response.json() : null;
    const errors = body?.errors ?? [];
    return {
        ok: response.ok,
        status: response.status,
        data: body?.data ?? null,
        errors: errors.map(e => String(e.code?.value ?? e.code ?? e.Code ?? "")).filter(c => c),
        messages: errors.map(e => e.message ?? e.Message ?? "").filter(m => m)
    };
}
