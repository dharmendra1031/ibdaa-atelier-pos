(() => {
 const form=document.getElementById('fresh-payment');if(!form)return;
 const amount=document.getElementById('amount'),half=document.getElementById('pay-half'),full=document.getElementById('pay-full'),change=document.getElementById('cash-change');
 const method=document.getElementById('method'),cash=document.getElementById('tendered'),ref=document.getElementById('reference'),btn=document.getElementById('collect-submit'),result=document.getElementById('payment-result');
 const ar=document.documentElement.lang.startsWith('ar'),t=(en,a)=>ar?a:en;
 let payload=null,busy=false;
 const fils=v=>Math.round(Number(v)*1000);
 function cashChange(){const a=fils(amount.value),c=fils(cash.value);change.textContent=Number.isFinite(a)&&Number.isFinite(c)&&a>0&&c>=a?((c-a)/1000).toFixed(3)+' KWD':'—';}
 amount.addEventListener('input',()=>{if(!payload){cash.value=amount.value;cashChange();}});cash.addEventListener('input',cashChange);
 function preset(n){if(payload||busy)return;amount.value=(n/1000).toFixed(3);cash.value=amount.value;cashChange();}
 half.onclick=()=>preset(Math.max(1,Math.round(fils(amount.max)/2)));full.onclick=()=>preset(fils(amount.max));
 function sync(){const isCash=method.value==='1';cash.disabled=!isCash;cash.required=isCash;ref.disabled=isCash;ref.required=!isCash;document.getElementById('cash-input').hidden=!isCash;document.getElementById('reference-input').hidden=isCash;}
 method.onchange=sync;sync();cashChange();
 form.onsubmit=async e=>{
 e.preventDefault();if(busy)return;
 const retry=payload!==null;if(!payload)payload=new FormData(form);
 const key=String(payload.get('requestKey'));
 busy=true;btn.disabled=true;
 if(!window.atelierRecovery||!await window.atelierRecovery.begin(2,key)){busy=false;btn.disabled=false;if(!retry)payload=null;result.textContent=t('Check the previous transaction before recording another payment.','تحقق من العملية السابقة قبل تسجيل دفعة أخرى.');return;}
 half.disabled=full.disabled=true;result.textContent=t('Recording payment…','جار تسجيل الدفعة…');
 for(const input of form.querySelectorAll('input:not([type=hidden]),select'))input.disabled=true;
 const controller=new AbortController(),timeout=setTimeout(()=>controller.abort(),60000);
 try{
  const response=await fetch(form.action,{method:'POST',body:payload,credentials:'same-origin',signal:controller.signal});
  if(response.redirected||response.status===401||response.status===403){window.atelierRecovery?.unknown(2,key);result.textContent=t('Sign in again with the same account and check the saved payment.','سجل الدخول بالحساب نفسه وتحقق من الدفعة المحفوظة.');return;}
  if(!response.ok){
   if(!retry&&response.status===400&&response.headers.get('content-type')?.includes('text/plain')){
    const detail=(await response.text()).trim();
    result.textContent=detail==='Invalid payment.'?t('Check the payment amount and method.','تحقق من مبلغ الدفعة وطريقتها.'):detail;
    await window.atelierRecovery?.complete(2,key);
    payload=null;half.disabled=full.disabled=false;for(const input of form.querySelectorAll('input:not([type=hidden]),select'))input.disabled=false;sync();
   }else{window.atelierRecovery?.unknown(2,key);result.textContent=t('Payment result unknown. Retry the same payment or check the saved result. Do not take money again.','نتيجة الدفعة غير مؤكدة. أعد محاولة الدفعة نفسها أو تحقق من الحفظ. لا تستلم المبلغ مجدداً.');}
   return;
  }
  if(!response.headers.get('content-type')?.includes('application/json'))throw Error('unknown result');
  const payment=await response.json();if(!payment.transactionId)throw Error('unknown result');
  await window.atelierRecovery?.complete(2,key);payload=null;
  result.textContent=t('Payment recorded: ','تم تسجيل الدفعة: ')+payment.transactionId;location.replace(location.href);
 }catch{window.atelierRecovery?.unknown(2,key);result.textContent=t('Connection interrupted. Retry the same payment. Do not take money again.','انقطع الاتصال. أعد محاولة الدفعة نفسها. لا تستلم المبلغ مجدداً.');}
 finally{clearTimeout(timeout);busy=false;btn.disabled=false;}
 };
 window.addEventListener('beforeunload',e=>{if(payload){e.preventDefault();e.returnValue='';}});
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
