export async function fetchUsers(path) {
    const url = new URL(path, document.baseURI);
    const response = await fetch(url, {
        credentials: "same-origin",
        headers: { Accept: "application/json" }
    });

    return {
        status: response.status,
        payload: await response.text()
    };
}

export function createUser(path, payload) {
    return sendWithAntiforgery(path, "POST", payload);
}

export function sendUserCommand(path, payload) {
    return sendWithAntiforgery(path, "PATCH", payload);
}

// PUT adds the user to a group, DELETE removes them. PUT sends an empty JSON object because the portal only forwards
// JSON bodies on PUT; Identity ignores it.
export function sendGroupMembership(path, method) {
    return sendWithAntiforgery(path, method, method === "PUT" ? {} : null);
}

async function sendWithAntiforgery(path, method, payload) {
    const antiforgeryResponse = await fetch(new URL("api/antiforgery", document.baseURI), {
        credentials: "same-origin",
        headers: { Accept: "application/json" }
    });
    if (!antiforgeryResponse.ok) {
        return { status: antiforgeryResponse.status, payload: "" };
    }

    const { token } = await antiforgeryResponse.json();
    const headers = {
        Accept: "application/json",
        "RequestVerificationToken": token
    };
    const init = { method, credentials: "same-origin", headers };
    if (payload !== null && payload !== undefined) {
        headers["Content-Type"] = "application/json";
        init.body = JSON.stringify(payload);
    }

    const response = await fetch(new URL(path, document.baseURI), init);
    return {
        status: response.status,
        payload: await response.text()
    };
}

export function generateTemporaryPassword(minimumLength) {
    const alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%&*";
    const length = Math.max(24, minimumLength || 0);
    const random = new Uint32Array(length);
    crypto.getRandomValues(random);
    return [...random].map(value => alphabet[value % alphabet.length]).join("") + "aA1!";
}
