function FindProxyForURL(url, host) {
    host = host.toLowerCase().replace(/\.$/, "");
    const domains = [
        "youtube.com", "youtu.be", "youtube-nocookie.com", "googlevideo.com",
        "ytimg.com", "youtubei.googleapis.com", "youtube.googleapis.com"
    ];
    const isYoutube = host === "yt3.ggpht.com" ||
        domains.some(domain => host === domain || host.endsWith("." + domain));
    return isYoutube ? "PROXY 127.0.0.1:18791; DIRECT" : "DIRECT";
}

const settings = chrome.proxy.settings;
const scope = "regular_only";

async function showStatus(text, title) {
    await chrome.action.setBadgeText({ text });
    await chrome.action.setBadgeBackgroundColor({ color: text === "ON" ? "#167945" : "#596579" });
    await chrome.action.setTitle({ title });
}

chrome.runtime.onInstalled.addListener(async () => {
    const effective = await settings.get({ incognito: false });
    const active = effective.levelOfControl === "controlled_by_this_extension";
    await showStatus(active ? "ON" : "OFF", active
        ? "YouTube для ProFix включён. Нажми, чтобы выключить."
        : "Запусти канал YouTube в ProFix и нажми здесь, чтобы включить.");
});

chrome.action.onClicked.addListener(async () => {
    try {
        const effective = await settings.get({ incognito: false });
        if (effective.levelOfControl === "controlled_by_this_extension") {
            await settings.clear({ scope });
            await showStatus("OFF", "YouTube для ProFix выключен. Нажми, чтобы включить.");
            return;
        }
        if (effective.levelOfControl !== "controllable_by_this_extension" ||
            !["system", "direct"].includes(effective.value.mode)) {
            await showStatus("!", "Прокси браузера уже задан. Проверь другие прокси-расширения.");
            return;
        }
        await settings.set({
            scope,
            value: {
                mode: "pac_script",
                pacScript: { data: FindProxyForURL.toString(), mandatory: false }
            }
        });
        await showStatus("ON", "YouTube для ProFix включён. Нажми, чтобы выключить.");
    } catch (error) {
        console.error("Не удалось переключить прокси YouTube", error);
        await showStatus("!", "Edge или Chrome отклонил правило прокси. Проверь настройки расширений.");
    }
});
