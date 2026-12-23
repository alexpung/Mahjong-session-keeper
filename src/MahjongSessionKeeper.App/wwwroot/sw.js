// Shows a notification when a table at a tournament calls a judge, also while the phone is locked.
// It does nothing else: pages are fetched as if it weren't there. The message is made in Api/Tournaments/TournamentService.cs.
const words = {
    English: {
        call: n => `Table ${n} calls a judge`,
        on: "Alerts are on",
        works: "You'll see one like this when a table calls a judge.",
    },
    Chinese: {
        call: n => `第 ${n} 桌叫裁判`,
        on: "已開啟通知",
        works: "有牌桌叫裁判時，你會收到這樣的通知。",
    },
    Japanese: {
        call: n => `${n}卓が審判を呼んでいます`,
        on: "通知をオンにしました",
        works: "卓が審判を呼ぶと、このように通知されます。",
    },
};
words.Both = {
    call: n => `${words.Chinese.call(n)} ${words.English.call(n)}`,
    on: `${words.Chinese.on} ${words.English.on}`,
    works: `${words.Chinese.works} ${words.English.works}`,
};

self.addEventListener("install", () => self.skipWaiting());
self.addEventListener("activate", e => e.waitUntil(self.clients.claim()));

self.addEventListener("push", event => {
    const m = event.data.json();
    const say = words[m.language] ?? words.English;
    event.waitUntil(self.registration.showNotification(m.table ? say.call(m.table) : say.on, {
        body: m.table ? `${m.caller} · ${m.tournament}` : say.works,
        icon: "icon-192.png",
        // Called again: it replaces the first one, and rings again.
        tag: `judge-${m.page}-${m.table}`,
        renotify: true,
        requireInteraction: m.table > 0,
        vibrate: [300, 150, 300, 150, 300],
        data: m.page,
    }));
});

self.addEventListener("notificationclick", event => {
    event.notification.close();
    const page = new URL(event.notification.data, self.registration.scope).href;
    event.waitUntil((async () => {
        const open = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
        const there = open.find(c => c.url.split(/[?#]/)[0].startsWith(page));
        if (there) await there.focus();
        else await self.clients.openWindow(page);
    })());
});
