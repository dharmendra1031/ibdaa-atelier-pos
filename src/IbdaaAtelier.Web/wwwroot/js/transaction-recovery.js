(() => {
 "use strict";
 const panel=document.querySelector("[data-transaction-recovery]");if(!panel)return;
 const ar=document.documentElement.lang.startsWith("ar"),t=(en,a)=>ar?a:en;
 const storageKey="ibdaa:pending:v1:"+panel.dataset.actor;
 const message=panel.querySelector("[data-recovery-message]"),check=panel.querySelector("[data-recovery-check]"),open=panel.querySelector("[data-recovery-open]"),dismiss=panel.querySelector("[data-recovery-dismiss]");
 let pending=null,destination=null,checking=false;
 const valid=x=>x&&[1,2].includes(x.kind)&&typeof x.key==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(x.key);
 const same=(kind,key)=>pending?.kind===kind&&pending?.key===key;
 function read(){
  const raw=sessionStorage.getItem(storageKey);
  if(raw===null)return null;
  const stored=JSON.parse(raw);
  if(!valid(stored))throw Error("Invalid recovery marker");
  return {kind:stored.kind,key:stored.key};
 }
 function storageProblem(){
  panel.hidden=false;open.hidden=dismiss.hidden=true;check.hidden=!pending;destination=null;
  message.textContent=t("Recovery storage is unavailable. Do not start another order or take money again. Ask the manager to check the previous transaction and restore browser storage.","تخزين الاستعادة غير متاح. لا تبدأ طلباً آخر ولا تستلم المال مجدداً. اطلب من المسؤول مراجعة العملية السابقة وإعادة تفعيل تخزين المتصفح.");
 }
 function store(next){
  try{
   if(next){
    sessionStorage.setItem(storageKey,JSON.stringify(next));
    const saved=read();
    return saved?.kind===next.kind&&saved?.key===next.key;
   }
   sessionStorage.removeItem(storageKey);return sessionStorage.getItem(storageKey)===null;
  }catch{return false;}
 }
 function show(){
  if(!pending)return;
  panel.hidden=false;open.hidden=dismiss.hidden=true;check.hidden=false;destination=null;
  message.textContent=pending.kind===1?t("The last order result is unknown. Check it before making another order.","نتيجة الطلب السابق غير مؤكدة. تحقق منها قبل إنشاء طلب آخر."):t("The last payment result is unknown. Check it before taking or recording money again.","نتيجة الدفعة السابقة غير مؤكدة. تحقق منها قبل استلام أو تسجيل المبلغ مرة أخرى.");
 }
 function clear(){
  if(!store(null)){storageProblem();return false;}
  pending=null;destination=null;panel.hidden=true;return true;
 }
 window.atelierRecovery={
  begin(kind,key){
   if(!valid({kind,key}))return false;
   try{
    const saved=read();
    if(saved){
     if(pending&&!same(saved.kind,saved.key)){storageProblem();return false;}
     pending=saved;
    }
   }catch{storageProblem();return false;}
   if(pending&&!same(kind,key)){show();return false;}
   const next={kind,key};
   // Never transmit a new financial request without a recoverable marker.
   if(!store(next)){storageProblem();return false;}
   pending=next;panel.hidden=true;return true;
  },
  complete(kind,key){if(same(kind,key))clear();},
  unknown(kind,key){if(same(kind,key))show();}
 };
 check.onclick=async()=>{
  if(!pending||checking)return;checking=true;check.disabled=true;open.hidden=dismiss.hidden=true;
  const snapshot=pending;
  const controller=new AbortController(),timeout=setTimeout(()=>controller.abort(),15000);
  try{
   const target=new URL(panel.dataset.url,location.href);target.searchParams.set("key",snapshot.key);target.searchParams.set("kind",String(snapshot.kind));
   const response=await fetch(target,{credentials:"same-origin",cache:"no-store",signal:controller.signal});
   if(response.redirected||response.status===401||response.status===403){message.textContent=t("Sign in again with the same account to check this transaction.","سجل الدخول مجدداً بالحساب نفسه للتحقق من العملية.");return;}
   if(!response.ok||!response.headers.get("content-type")?.includes("application/json"))throw Error();
   const data=await response.json();if(!same(snapshot.kind,snapshot.key))return;
   if(data.committed===true&&typeof data.invoice==="string"){
    if(data.url){const url=new URL(data.url,location.href);if(url.origin===location.origin)destination=url.href;}
    message.textContent=(snapshot.kind===1?t("Order saved: ","تم حفظ الطلب: "):t("Payment recorded for: ","تم تسجيل الدفعة للطلب: "))+data.invoice;
    open.hidden=false;
   }else if(data.committed===false){
    message.textContent=t("No saved result found yet. Do not take money again. Check the order and ask the manager before starting over.","لم يتم العثور على نتيجة محفوظة بعد. لا تستلم المبلغ مجدداً. راجع الطلب مع المسؤول قبل البدء من جديد.");
    dismiss.hidden=false;
   }else throw Error();
  }catch{message.textContent=t("Unable to check. Try again when the connection is available.","تعذر التحقق. حاول مجدداً عند توفر الاتصال.");}
  finally{clearTimeout(timeout);checking=false;check.disabled=false;}
 };
 open.onclick=()=>{const target=destination||location.href;if(clear())location.assign(target);};
 dismiss.onclick=()=>{if(clear())location.reload();};
 try{pending=read();if(pending)show();}catch{storageProblem();}
})();
