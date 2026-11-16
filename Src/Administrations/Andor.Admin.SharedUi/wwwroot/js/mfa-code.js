export function initialize(container) {
    const code = container.querySelector('input[name="code"]');
    const group = container.querySelector("[data-otp-digits]");
    const digits = Array.from(group.querySelectorAll("[data-otp-digit]"));
    const shouldFocus = !document.querySelector('[role="alert"]');
    const sync = () => { code.value = digits.map(input => input.value).join(""); };
    const focus = index => {
        digits[index].focus();
        digits[index].select();
    };
    const distribute = (text, index) => {
        const value = text.replace(/[^0-9]/g, "").slice(0, digits.length - index);
        if (!value) {
            digits[index].value = "";
            sync();
            return;
        }
        for (let offset = 0; offset < value.length; offset++)
            digits[index + offset].value = value[offset];
        sync();
        focus(Math.min(index + value.length, digits.length - 1));
    };

    digits.forEach((input, index) => {
        input.addEventListener("focus", () => input.select());
        input.addEventListener("input", () => {
            if (input.value.length > 1)
                distribute(input.value, input.value.replace(/[^0-9]/g, "").length >= 6 ? 0 : index);
            else {
                input.value = input.value.replace(/[^0-9]/g, "");
                sync();
                if (input.value && index < digits.length - 1)
                    focus(index + 1);
            }
        });
        input.addEventListener("paste", event => {
            event.preventDefault();
            const text = event.clipboardData.getData("text");
            distribute(text, text.replace(/[^0-9]/g, "").length >= 6 ? 0 : index);
        });
        input.addEventListener("keydown", event => {
            if (event.key === "Backspace" && !input.value && index > 0) {
                event.preventDefault();
                digits[index - 1].value = "";
                sync();
                focus(index - 1);
            } else if (event.key === "ArrowLeft" && index > 0) {
                event.preventDefault();
                focus(index - 1);
            } else if (event.key === "ArrowRight" && index < digits.length - 1) {
                event.preventDefault();
                focus(index + 1);
            }
        });
    });

    distribute(code.value, 0);
    code.type = "hidden";
    code.required = false;
    group.hidden = false;
    if (shouldFocus)
        focus(0);
}
