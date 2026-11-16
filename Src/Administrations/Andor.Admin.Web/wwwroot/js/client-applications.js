export async function copyText(value) {
    if (!navigator.clipboard?.writeText)
        throw new Error("Clipboard access is not available.");

    await navigator.clipboard.writeText(value);
}

export async function getClientApplications() {
    const response = await fetch("/api/client-applications", {
        credentials: "same-origin",
        headers: { Accept: "application/json" }
    });
    const contentType = response.headers.get("content-type") ?? "";
    const payload = contentType.includes("application/json")
        ? await response.json()
        : null;

    return { ok: response.ok, status: response.status, data: payload?.data ?? null };
}
