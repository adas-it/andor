export function getJson(path) {
    return send(path, "GET", null);
}

export async function sendJson(path, method, payload) {
    const antiforgeryResponse = await fetch(new URL("api/antiforgery", document.baseURI), {
        credentials: "same-origin",
        headers: { Accept: "application/json" }
    });
    if (!antiforgeryResponse.ok) {
        return { ok: false, status: antiforgeryResponse.status, data: null, errors: [] };
    }

    const { token } = await antiforgeryResponse.json();
    return send(path, method, payload, token);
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
    if (response.status === 401) {
        // The portal session ended: go back to the sign-in screen instead of staying on a dead page.
        window.location.assign(new URL("authentication/login", document.baseURI));
    }
    const contentType = response.headers.get("content-type") ?? "";
    const body = contentType.includes("json") ? await response.json() : null;
    return {
        ok: response.ok,
        status: response.status,
        data: body?.data ?? null,
        errors: (body?.errors ?? []).map(error => error.code ?? error.Code ?? "").filter(code => code)
    };
}
