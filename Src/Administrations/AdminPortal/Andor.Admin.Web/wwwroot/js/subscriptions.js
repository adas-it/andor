// Browser side of the Plans and Account roles screens. All calls go to the portal's own /api/plans and
// /api/account-roles endpoints, which forward to the Subscriptions and Accounts APIs with the signed-in admin's token.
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

// Error codes come as a number or as { value: number } depending on the service.
function code(error) {
    const value = error.code ?? error.Code;
    const plain = value !== null && typeof value === "object" ? (value.value ?? value.Value) : value;
    return plain === undefined || plain === null ? "" : String(plain);
}

function messages(error) {
    const own = error.message ?? error.Message ?? "";
    const inner = (error.innerErrors ?? error.InnerErrors ?? []).map(i => i.message ?? i.Message ?? "");
    return [own, ...inner].filter(m => m);
}

async function send(path, method, payload, token) {
    const headers = { Accept: "application/json" };
    const init = { method, credentials: "same-origin", headers };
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
        errors: errors.map(code).filter(c => c),
        messages: errors.flatMap(messages)
    };
}
