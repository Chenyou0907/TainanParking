const prefix="TainanParking-carry-", version=prefix+"6.1.0-1";
const files=["./","./index.html","./trip.js","./app.webmanifest","./parking-192.png","./parking-512.png"];
const allowed=new Set(files.map(s=>new URL(s,self.registration.scope).href));
self.addEventListener("install",e=>e.waitUntil((async()=>{
    const cache=await caches.open(version);
    await cache.addAll(files.map(s=>new Request(s,{cache:"reload"})));
    await self.skipWaiting();
})()));
self.addEventListener("activate",e=>e.waitUntil((async()=>{
    for(const id of await caches.keys())if(id.startsWith(prefix)&&id!==version)await caches.delete(id);
    await self.clients.claim();
})()));
self.addEventListener("fetch",e=>{
    const url=new URL(e.request.url);url.hash="";
    if(e.request.method!=="GET" || !allowed.has(url.href))return;
    e.respondWith(caches.open(version).then(async cache=>(await cache.match(url.href))||fetch(e.request)));
});
