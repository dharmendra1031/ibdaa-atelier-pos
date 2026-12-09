(() => {
 const form=document.getElementById('fresh-payment');if(!form)return;
 const amount=document.getElementById('amount'),half=document.getElementById('pay-half'),full=document.getElementById('pay-full'),change=document.getElementById('cash-change');
 const method=document.getElementById('method'),cash=document.getElementById('tendered'),ref=document.getElementById('reference'),btn=document.getElementById('collect-submit'),result=document.getElementById('payment-result');
 let payload=null,busy=false;
 const fils=v=>Math.round(Number(v)*1000);
 function cashChange(){const a=fils(amount.value),c=fils(cash.value);change.textContent=Number.isFinite(a)&&Number.isFinite(c)&&a>0&&c>=a?((c-a)/1000).toFixed(3)+' KWD':'—';}
 amount.addEventListener('input',()=>{if(!payload){cash.value=amount.value;cashChange();}});cash.addEventListener('input',cashChange);
 function preset(n){if(payload||busy)return;amount.value=(n/1000).toFixed(3);cash.value=amount.value;cashChange();}
 half.onclick=()=>preset(Math.max(1,Math.round(fils(amount.max)/2)));full.onclick=()=>preset(fils(amount.max));
 function sync(){const isCash=method.value==='1';cash.disabled=!isCash;cash.required=isCash;ref.disabled=isCash;ref.required=!isCash;document.getElementById('cash-input').hidden=!isCash;document.getElementById('reference-input').hidden=isCash;}
 method.onchange=sync;sync();cashChange();
 form.onsubmit=async e=>{e.preventDefault();if(busy)return;busy=true;btn.disabled=true;
 if(!payload)payload=new FormData(form);half.disabled=full.disabled=true;result.textContent=document.documentElement.lang.startsWith('ar')?'جار تسجيل الدفعة…':'Recording payment…';
 for(const input of form.querySelectorAll('input:not([type=hidden]),select'))input.disabled=true;
 try{const response=await fetch(form.action,{method:'POST',body:payload,credentials:'same-origin'});
 if(!response.ok){result.textContent=await response.text();if(response.status===409||response.status===403){const reload=document.createElement('button');reload.type='button';reload.className='btn btn-outline-primary btn-sm ms-2';reload.textContent=document.documentElement.lang.startsWith('ar')?'مراجعة الطلب':'Review order';reload.onclick=()=>location.reload();result.append(reload);}if(response.status===400){payload=null;half.disabled=full.disabled=false;for(const input of form.querySelectorAll('input:not([type=hidden]),select'))input.disabled=false;sync();}return;}
 if(!response.headers.get('content-type')?.includes('application/json'))throw Error('unknown result');
 const payment=await response.json();if(!payment.transactionId)throw Error('unknown result');
 result.textContent='Payment recorded / تم تسجيل الدفعة: '+payment.transactionId;location.replace(location.href);
 }catch{result.textContent='Result unknown. Retry the same payment / أعد محاولة نفس الدفعة';}
 finally{busy=false;btn.disabled=false;}};
})();

(() => {
 const dialog=document.getElementById('refund-dialog'),form=document.getElementById('refund-form');
 if(!dialog||!form)return;
 const busy=()=>form.querySelector('button[type="submit"]').disabled;
 document.querySelectorAll('[data-refund-open]').forEach(button=>button.addEventListener('click',()=>{
   form.reset();form.querySelector('[data-form-feedback]')?.remove();
   form.elements.originalPaymentId.value=button.dataset.paymentId;
   form.elements.amount.max=button.dataset.amount;form.elements.amount.value=button.dataset.amount;
   document.getElementById('refund-available').textContent=button.dataset.amount+' KWD';
   const reverse=button.dataset.reverse==='true',noReference=reverse||button.dataset.method==='1';
   const ar=document.documentElement.lang.startsWith('ar'),t=(en,arabic)=>ar?arabic:en;
   form.elements.reverse.value=String(reverse);form.elements.amount.readOnly=reverse;
   form.elements.reference.disabled=noReference;form.elements.reference.required=!noReference;
   document.getElementById('refund-reference').classList.toggle('d-none',noReference);
   document.getElementById('refund-title').textContent=reverse?t('Reverse payment','عكس الدفعة'):t('Refund payment','استرداد الدفعة');
   document.getElementById('refund-available-label').textContent=reverse?t('Original payment','الدفعة الأصلية'):t('Available to refund','المبلغ المتاح للاسترداد');
   document.getElementById('refund-amount-label').textContent=reverse?t('Reversal amount','مبلغ العكس'):t('Refund amount','مبلغ الاسترداد');
   document.getElementById('refund-confirm-label').textContent=reverse?t('I confirm this payment was recorded incorrectly.','أؤكد أن هذه الدفعة سجلت بالخطأ.'):t('I confirm the money has been returned to the customer.','أؤكد رد المبلغ للعميل بالفعل.');
   document.getElementById('refund-help').textContent=reverse?t('Corrects the original entry. No money is sent or returned.','يصحح القيد الأصلي. لا يتم إرسال أو رد أموال.'):t('This records a completed refund; it does not send money electronically.','يسجل هذا الإجراء الاسترداد فقط، ولا يرسل الأموال إلكترونياً.');
   document.getElementById('refund-submit').textContent=reverse?t('Confirm reversal','تأكيد العكس'):t('Confirm refund','تأكيد الاسترداد');
   dialog.showModal();form.elements.amount.focus();
 }));
 document.getElementById('refund-back').onclick=()=>{if(!busy())dialog.close();};
 dialog.addEventListener('cancel',e=>{if(busy())e.preventDefault();});
})();
