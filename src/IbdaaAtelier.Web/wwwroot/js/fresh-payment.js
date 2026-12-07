(() => {
 const form=document.getElementById('fresh-payment');if(!form)return;
 const method=document.getElementById('method'),cash=document.getElementById('tendered'),ref=document.getElementById('reference'),btn=document.getElementById('collect-submit'),result=document.getElementById('payment-result');
 let payload=null,busy=false;
 function sync(){const isCash=method.value==='1';cash.disabled=!isCash;cash.required=isCash;ref.disabled=isCash;ref.required=!isCash;document.getElementById('cash-input').hidden=!isCash;document.getElementById('reference-input').hidden=isCash;}
 method.onchange=sync;sync();
 form.onsubmit=async e=>{e.preventDefault();if(busy)return;busy=true;btn.disabled=true;
 if(!payload)payload=new FormData(form);
 for(const input of form.querySelectorAll('input:not([type=hidden]),select'))input.disabled=true;
 try{const response=await fetch(form.action,{method:'POST',body:payload,credentials:'same-origin'});
 if(!response.ok){result.textContent=await response.text();if(response.status===409||response.status===403){const reload=document.createElement('button');reload.type='button';reload.className='btn btn-outline-primary btn-sm ms-2';reload.textContent=document.documentElement.lang.startsWith('ar')?'مراجعة الطلب':'Review order';reload.onclick=()=>location.reload();result.append(reload);}if(response.status===400){payload=null;for(const input of form.querySelectorAll('input:not([type=hidden]),select'))input.disabled=false;sync();}return;}
 if(!response.headers.get('content-type')?.includes('application/json'))throw Error('unknown result');
 const payment=await response.json();if(!payment.transactionId)throw Error('unknown result');
 result.textContent='Payment recorded / تم تسجيل الدفعة: '+payment.transactionId;location.replace(location.href);
 }catch{result.textContent='Result unknown. Retry the same payment / أعد محاولة نفس الدفعة';}
 finally{busy=false;btn.disabled=false;}};
})();
