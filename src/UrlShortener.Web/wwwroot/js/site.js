(() => {
    const KEY = "shorty.recent";
    const MAX = 8;

    const load = () => {
        try { return JSON.parse(localStorage.getItem(KEY)) || []; } catch { return []; }
    };
    const save = (items) => {
        try { localStorage.setItem(KEY, JSON.stringify(items)); } catch { /* storage unavailable */ }
    };

    // Remember a link that was just created.
    const created = document.getElementById("created-link");
    if (created) {
        const link = JSON.parse(created.textContent);
        save([link, ...load().filter(l => l.code !== link.code)].slice(0, MAX));
    }

    // The async Clipboard API only exists on HTTPS/localhost, so fall back to the legacy copy command elsewhere.
    async function copyText(text) {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch { /* unavailable or denied: try the fallback */ }

        const area = document.createElement("textarea");
        area.value = text;
        area.setAttribute("readonly", "");
        area.style.position = "fixed";
        area.style.opacity = "0";
        document.body.append(area);
        area.select();
        try { return document.execCommand("copy"); } catch { return false; } finally { area.remove(); }
    }

    // Copy button.
    document.querySelectorAll("[data-copy]").forEach(btn => {
        btn.addEventListener("click", async () => {
            if (await copyText(btn.dataset.copy)) {
                btn.textContent = "Copied!";
            } else {
                btn.textContent = "Press Ctrl+C";
                const link = document.getElementById("short-url");
                if (link) getSelection().selectAllChildren(link);
            }
            setTimeout(() => (btn.textContent = "Copy"), 1800);
        });
    });

    // Forms that ask for confirmation before submitting (kept out of inline handlers for the CSP).
    document.querySelectorAll("form[data-confirm]").forEach(form => {
        form.addEventListener("submit", e => {
            if (!confirm(form.dataset.confirm)) e.preventDefault();
        });
    });

    // Recent links, with live click counts from the API.
    const items = load();
    const section = document.getElementById("recent");
    const list = document.getElementById("recent-list");
    if (!section || !list || items.length === 0) return;

    section.hidden = false;
    for (const item of items) {
        const li = document.createElement("li");

        const info = document.createElement("div");
        info.className = "info";
        const a = document.createElement("a");
        a.href = item.shortUrl;
        a.target = "_blank";
        a.rel = "noopener";
        a.textContent = item.shortUrl;
        const target = document.createElement("span");
        target.className = "truncate";
        target.textContent = item.url;
        info.append(a, target);

        const clicks = document.createElement("span");
        clicks.className = "clicks";
        clicks.textContent = "…";

        if (item.manageUrl) {
            const stats = document.createElement("a");
            stats.href = item.manageUrl;
            stats.textContent = "Stats";
            stats.className = "stats-link";
            li.append(info, stats, clicks);
        } else {
            li.append(info, clicks);
        }
        list.append(li);

        fetch(`/api/links/${encodeURIComponent(item.code)}`)
            .then(r => (r.ok ? r.json() : null))
            .then(d => {
                clicks.textContent = d ? `${d.clickCount} click${d.clickCount === 1 ? "" : "s"}` : "expired";
            })
            .catch(() => (clicks.textContent = ""));
    }
})();
