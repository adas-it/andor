// Browser side of the Communications screens. All calls go to the portal's own /api/communications/*
// endpoints, which forward to the Communications API with the signed-in admin's token.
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
    const contentType = response.headers.get("content-type") ?? "";
    const body = contentType.includes("json") ? await response.json() : null;
    return {
        ok: response.ok,
        status: response.status,
        data: body?.data ?? null,
        errors: (body?.errors ?? []).map(error => error.code ?? error.Code ?? "").filter(code => code),
        messages: (body?.errors ?? []).map(error => error.message ?? error.Message ?? "").filter(m => m)
    };
}

// The bell remembers the newest message the user has already opened (per browser, light convenience only).
const lastSeenKey = "andor.admin.inbox.lastSeen";

export function getLastSeen() {
    try {
        return localStorage.getItem(lastSeenKey);
    } catch {
        return null;
    }
}

export function setLastSeen(value) {
    try {
        localStorage.setItem(lastSeenKey, value);
    } catch {
        // storage can be unavailable (private mode); the bell then just shows its dot again.
    }
}
