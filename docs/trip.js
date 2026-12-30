"use strict";
const $ = id => document.getElementById(id);
const key = "TainanParking.trip.v1";
const fields = ["floor","area","bay","memo"];
let trip = {}, revision = "", calendar, requestedPosition = 0, photoRequest = 0;
const say = msg => $("message").textContent = msg;
const coords = (lat,lon) => Number.isFinite(lat) && Number.isFinite(lon)
    && lat>=21.5 && lat<=26.5 && lon>=117.9 && lon<=122.2;
function readLink(source=location.hash.slice(1)){
    const p = new URLSearchParams(source);
    const lat=Number(p.get("lat")), lon=Number(p.get("lon")), name=p.get("n")?.trim();
    if(p.get("v")!=="1" || !coords(lat,lon) || !name || [...name].length>40
        || /[\u0000-\u001f\u202a-\u202e\u2066-\u2069]/.test(name))return null;
    return {name,lat,lon};
}
function restore(){
    try{
        const raw = localStorage.getItem(key);
        const value = raw ? JSON.parse(raw) : {};
        if(!value || typeof value!=="object" || (raw && (!value.rev || typeof value.name!=="string"
           || (value.lat!=null&&!coords(value.lat,value.lon)) ||
           (value.start && (!Number.isSafeInteger(value.start)||!Number.isSafeInteger(value.minutes)
              || value.minutes<1 || value.minutes>1440))))) throw Error();
        trip=value;
        revision=trip.rev||"";
        return true;
    }catch{
        say("讀不到先前紀錄，已暫停寫入。請檢查瀏覽器的網站儲存權限。");
        return false;
    }
}
function save(value){
    try{
        const current=JSON.parse(localStorage.getItem(key)||"{}");
        if((current.rev||"")!==revision){
            restore();render();say("另一個分頁已更新紀錄，請確認後重試。");
            return false;
        }
        if(value){
            const rev=Date.now()+"-"+Math.random();
            localStorage.setItem(key,JSON.stringify({...value,rev}));
            revision=rev;
        }else{
            localStorage.removeItem(key);revision="";
        }
        trip=value||{};
        say("");
        return true;
    }catch{
        say("未能儲存，請確認瀏覽器允許網站儲存且仍有空間。");
        return false;
    }
}
function incoming(){
    if(!location.hash)return;
    const dest=readLink();
    if(!dest)say("目的地格式有誤，請重新掃碼。原有紀錄已保留。");
    else if(trip.start)say("停車計時中，保留原車位。要換場請先結束停車後再掃碼。");
    else if(!save(dest))return;
    history.replaceState(null,"",location.pathname);
}
const pretty = ms => new Date(ms).toLocaleTimeString("zh-TW",{hour12:false,hour:"2-digit",minute:"2-digit"});
const stamp = ms => new Date(ms).toISOString().replace(/[-:]/g,"").split(".")[0]+"Z";
const pad = n => String(n).padStart(2,"0");
const due = () => trip.start+trip.minutes*60000;
function tick(){
    if(!trip.start)return;
    const time=due()-Date.now(), seconds=Math.ceil(Math.abs(time)/1000);
    $("clockLabel").textContent=time>0?"剩餘時間":"已超過預計時間";
    $("timer").textContent=[Math.floor(seconds/3600),Math.floor(seconds/60)%60,seconds%60].map(pad).join(":");
    $("timer").style.color=time>0?"var(--teal)":"#ffb780";
    $("calendar").hidden=time<=0;
}
function slot(){
    $("slot").textContent=fields.slice(0,3).map(k=>trip[k]?.trim()).filter(Boolean).join("  /  ");
}
function render(){
    const active=!!trip.start, pin=trip.pin, dest=pin||trip;
    $("state").textContent=active?"停車中":"目的地";
    $("name").textContent=trip.name||"記下停車位置";
    $("before").hidden=active;
    $("custom").hidden=!!trip.name;
    $("clear").hidden=active||!trip.name||location.protocol==="file:";
    $("active").hidden=!active;
    $("ending").hidden=true;
    $("target").textContent=pin?"步行至記錄的定位點":coords(dest.lat,dest.lon)?
        (active?"步行至停車場座標，車格請對照備註":"導航至停車場，空位請依現場為準"):"可直接填寫，停好車再記錄定位。";
    const route=$("route");
    route.hidden=!coords(dest.lat,dest.lon);
    route.textContent=active?"步行尋車":"開啟 Google 地圖導航";
    if(!route.hidden)route.href="https://www.google.com/maps/dir/?api=1&destination="+
        dest.lat+","+dest.lon+"&travelmode="+(active?"walking":"driving");
    else route.removeAttribute("href");
    slot();
    if(calendar){URL.revokeObjectURL(calendar);calendar=null;}
    $("preview").removeAttribute("src");
    if(!active)return;
    $("arrival").textContent=pretty(trip.start)+" 開始";
    $("deadline").textContent="預計離場 "+new Date(due()).toLocaleDateString("zh-TW",{month:"numeric",day:"numeric"})+
        " "+pretty(due())+"　共 "+trip.minutes+" 分鐘";
    tick();
    const event=["BEGIN:VCALENDAR","VERSION:2.0","PRODID:-//TainanParking//Parking//ZH",
        "BEGIN:VEVENT","UID:parking-"+trip.start+"@tainanparking","DTSTAMP:"+stamp(trip.start),
        "DTSTART:"+stamp(due()),"DTEND:"+stamp(due()+300000),"SUMMARY:停車時間到了",
        "BEGIN:VALARM","ACTION:DISPLAY","DESCRIPTION:停車時間到了","TRIGGER:PT0S",
        "END:VALARM","END:VEVENT","END:VCALENDAR",""].join("\r\n");
    calendar=URL.createObjectURL(new Blob([event],{type:"text/calendar;charset=utf-8"}));
    $("calendar").href=calendar;
    for(const id of fields)$(id).value=trip[id]||"";
    $("saved").textContent="已存於手機";
    $("preview").hidden=$("remove").hidden=!trip.photo;
    if(trip.photo)$("preview").src=trip.photo;
    $("photoLabel").textContent=trip.photo?"更換照片":"加入車位照片";
    $("locate").textContent=pin?"重新定位":"記下手機目前位置";
    $("forget").hidden=!pin;
    $("forget").textContent=trip.lat?"改用停車場座標":"移除定位點";
    $("accuracy").textContent=pin?"手機回報的定位精度約 "+pin.accuracy+" 公尺。地下室請對照樓層及車格。":
        "地下室可能無法定位，請優先記下車格。";
}
$("start").onclick=()=>{
    const minutes=Number($("minutes").value);
    if(!Number.isInteger(minutes)||minutes<1||minutes>1440){say("請填 1 到 1440 的整數分鐘。");return;}
    const name=trip.name||$("nickname").value.trim()||"我的停車位置";
    if(save({...trip,name,start:Date.now(),minutes})){render();window.scrollTo(0,0);}
};
for(const id of fields)$(id).oninput=()=>{
    if(!trip.start)return;
    $("saved").textContent=save({...trip,[id]:$(id).value})?"已存於手機":"未儲存";
    slot();
};
$("locate").onclick=()=>{
    if(!navigator.geolocation){say("目前瀏覽器不支援定位。請改用車格備註。");return;}
    const n=++requestedPosition;
    say("正在取得位置…");
    navigator.geolocation.getCurrentPosition(({coords:pos})=>{
        if(n!==requestedPosition||!trip.start)return;
        const lat=pos.latitude,lon=pos.longitude,accuracy=Math.ceil(pos.accuracy);
        if(!coords(lat,lon)||!Number.isFinite(accuracy)||accuracy>100){
            say("定位範圍超出臺灣或誤差超過 100 公尺，保留原位置。");return;
        }
        if(save({...trip,pin:{lat,lon,accuracy}}))render();
    },()=>{if(n===requestedPosition)say("無法定位，請確認權限或用樓層和車格尋車。");},
    {enableHighAccuracy:true,timeout:12000,maximumAge:0});
};
$("forget").onclick=()=>{requestedPosition++;if(save({...trip,pin:null}))render();};
$("photo").onchange=async()=>{
    const file=$("photo").files[0],n=++photoRequest;
    if(!file)return;
    let url;
    try{
        if(!file.type.startsWith("image/")||file.size>25000000)throw Error();
        url=URL.createObjectURL(file);
        const img=new Image();img.src=url;await img.decode();
        const canvas=document.createElement("canvas"),scale=Math.min(1,1280/Math.max(img.width,img.height));
        canvas.width=Math.max(1,Math.round(img.width*scale));canvas.height=Math.max(1,Math.round(img.height*scale));
        canvas.getContext("2d").drawImage(img,0,0,canvas.width,canvas.height);
        const photo=canvas.toDataURL("image/jpeg",.78);
        if(!photo.startsWith("data:image/jpeg;base64,"))throw Error();
        if(n===photoRequest&&trip.start&&save({...trip,photo}))render();
    }catch{if(n===photoRequest)say("無法讀取照片，請選用小於 25 MB 的 JPEG 或 PNG。");}
    finally{if(url)URL.revokeObjectURL(url);$("photo").value="";}
};
$("remove").onclick=()=>{photoRequest++;if(save({...trip,photo:null}))render();};
$("finish").onclick=()=>{$("ending").hidden=false;$("ending").scrollIntoView({block:"nearest"});};
$("cancel").onclick=()=>{$("ending").hidden=true;};
function clearTrip(){
    requestedPosition++;photoRequest++;
    if(save(null)){$("nickname").value="";refresh();window.scrollTo(0,0);say("已清除本次紀錄。");}
}
$("confirm").onclick=$("clear").onclick=clearTrip;
function refresh(){
    requestedPosition++;photoRequest++;
    if(!restore())return;
    if(location.protocol==="file:"&&!trip.name){
        const destination=document.querySelector('meta[name="destination"]')?.content;
        if(destination){
            const dest=readLink(destination);
            if(dest)trip=dest;
        }
    }
    incoming();render();
}
window.addEventListener("hashchange",refresh);
window.addEventListener("pageshow",e=>{if(e.persisted)refresh();});
window.addEventListener("storage",e=>{if(!e.key||e.key===key)refresh();});
document.addEventListener("visibilitychange",tick);
refresh();
setInterval(tick,1000);
if(location.protocol==="file:"){
    $("cache").textContent="單檔版";
    $("hint").textContent="請用同一瀏覽器開啟原檔。檔案內的目的地會一直保留。";
}else if("serviceWorker" in navigator){
    navigator.serviceWorker.register("./sw.js").then(()=>navigator.serviceWorker.ready).then(()=>{
        $("cache").textContent="離線可用";$("cache").className="ready";
    }).catch(()=>{$("cache").textContent="重新開啟需要網路";});
}
