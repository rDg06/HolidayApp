// O Triply deixou de funcionar sem internet, porque o Blazor Server precisa de ligação ao servidor.
// Este service worker substitui o antigo do HolidayApp: apaga as caches que ficaram nos
// dispositivos e remove-se a si próprio.
self.addEventListener("install", () => self.skipWaiting());

self.addEventListener("activate", (event) => {
    event.waitUntil((async () => {
        for (const name of await caches.keys()) await caches.delete(name);
        await self.registration.unregister();
        for (const client of await self.clients.matchAll({ type: "window" })) client.navigate(client.url);
    })());
});
