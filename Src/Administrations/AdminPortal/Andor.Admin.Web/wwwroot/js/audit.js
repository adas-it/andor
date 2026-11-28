export function getJson(path) {
    return send(path, "GET", null);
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
        errors: (body?.errors ?? []).map(error => error.code ?? error.Code ?? "").filter(code => code)
    };
}
