const idleTimeout = 30 * 60 * 1000;
const activityWindow = 10 * 60 * 1000;
const logoutForm = document.getElementById("session-logout-form");
if (logoutForm) {
    let lastActivity = Date.now();
    let logoutStarted = false;

    const logout = () => {
        if (logoutStarted) return;
        logoutStarted = true;
        logoutForm.requestSubmit();
    };

    const checkIdle = () => {
        if (Date.now() - lastActivity >= idleTimeout) logout();
    };

    const markActivity = () => {
        if (Date.now() - lastActivity >= idleTimeout) {
            logout();
            return;
        }
        lastActivity = Date.now();
    };

    for (const eventName of ["pointerdown", "keydown", "scroll", "touchstart"]) {
        document.addEventListener(eventName, markActivity, { passive: true });
    }
    document.addEventListener("visibilitychange", checkIdle);

    window.setInterval(async () => {
        checkIdle();
        if (logoutStarted || Date.now() - lastActivity > activityWindow) return;

        try {
            const response = await fetch("/authentication/keepalive", {
                credentials: "same-origin",
                cache: "no-store"
            });
            if (response.status === 401 || response.status === 403) {
                window.location.assign("/authentication/login");
            }
        } catch (error) {
            console.error("Session keepalive failed.", error);
        }
    }, 5 * 60 * 1000);
}
