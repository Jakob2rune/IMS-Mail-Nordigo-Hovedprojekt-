const RECIPIENT_HOVER_DELAY_MS = 1500;

window.ndgRecipientInfo = {
    openOnHover(source) {
        const CARD = source.closest(".recipient-info")?.lastElementChild;
        if (!CARD || CARD.matches(":popover-open")) {
            return;
        }

        const LISTENERS = new AbortController();
        const TIMER = setTimeout(() => {
            LISTENERS.abort();
            if (source.isConnected && source.matches(":hover") && CARD.isConnected) {
                CARD.showPopover({ source });
            }
        }, RECIPIENT_HOVER_DELAY_MS);

        function cancel() {
            clearTimeout(TIMER);
            LISTENERS.abort();
        }

        source.addEventListener("mouseleave", cancel, { signal: LISTENERS.signal });
        CARD.addEventListener("beforetoggle", cancel, { signal: LISTENERS.signal });
    }
};
