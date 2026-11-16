const storageKey = "andor.language";

export function restoreLanguage() {
    const stored = localStorage.getItem(storageKey);
    const language = ["pt-BR", "de"].includes(stored) ? stored : "en";
    document.documentElement.lang = language;
    return language;
}

export function saveLanguage(language) {
    if (!["en", "pt-BR", "de"].includes(language)) {
        throw new RangeError("Unsupported language");
    }

    localStorage.setItem(storageKey, language);
    document.documentElement.lang = language;
}

export function resetDocumentLanguage() {
    restoreLanguage();
}

export function focusSignInError() {
    document.getElementById("sign-in-error")?.focus();
}
