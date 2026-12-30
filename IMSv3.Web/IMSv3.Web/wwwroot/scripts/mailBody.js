export function createDocument(html, style) {
    const TEMPLATE = document.createElement("template");
    TEMPLATE.innerHTML = html ?? "";
    for (const ELEMENT of TEMPLATE.content.querySelectorAll("script,iframe,frame,frameset,object,embed,form,input,button,textarea,select,meta,base,link,svg,math,template")) {
        ELEMENT.remove();
    }
    for (const ELEMENT of TEMPLATE.content.querySelectorAll("*")) {
        for (const ATTRIBUTE of [...ELEMENT.attributes]) {
            const NAME = ATTRIBUTE.name.toLowerCase();
            if (NAME.startsWith("on") || ["href", "xlink:href", "target", "action", "formaction", "srcdoc", "srcset", "ping", "background", "autofocus", "contenteditable"].includes(NAME)) {
                ELEMENT.removeAttribute(ATTRIBUTE.name);
            }
            if (NAME === "src" && (ELEMENT.tagName !== "IMG" || !/^data:image\/(png|jpeg|gif|webp);base64,[a-z0-9+/=\s]+$/i.test(ATTRIBUTE.value))) {
                ELEMENT.removeAttribute(ATTRIBUTE.name);
            }
        }
    }
    const CONTENT = document.createElement("div");
    if (style) {
        CONTENT.style.fontFamily = style.fontFamily;
        CONTENT.style.fontSize = style.fontSize;
        CONTENT.style.lineHeight = style.lineHeight;
        CONTENT.style.color = style.color;
    }
    CONTENT.append(TEMPLATE.content);
    const POLICY = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; font-src 'none'; form-action 'none'; base-uri 'none'; frame-src 'none'; object-src 'none'";
    return `<!doctype html><html><head><meta http-equiv="Content-Security-Policy" content="${POLICY}"><meta name="referrer" content="no-referrer"></head><body>${CONTENT.outerHTML}</body></html>`;
}

export function render(frame, html) {
    if (!frame?.isConnected) return;
    frame.srcdoc = createDocument(html, getComputedStyle(frame));

    const HISTORY = frame.closest(".ims-mail__history");
    if (!HISTORY || HISTORY.dataset.positioned)
        return;

    const LATEST = HISTORY.querySelector(".ims-mail__message:last-child");
    if (!LATEST?.contains(frame))
        return;

    HISTORY.dataset.positioned = "true";
    if (HISTORY.hasAttribute("data-after-reply")) {
        HISTORY.scrollTop = HISTORY.scrollHeight;
        return;
    }
    const OFFSET = parseFloat(getComputedStyle(HISTORY).scrollPaddingTop);
    HISTORY.scrollTop += LATEST.getBoundingClientRect().top - HISTORY.getBoundingClientRect().top - OFFSET;
}
