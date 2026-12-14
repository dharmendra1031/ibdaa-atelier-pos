document.getElementById('print-job-card')?.addEventListener('click',()=>window.print());

const qc=document.querySelector('form[data-qc]');
if(qc){
 const reason=qc.querySelector('#qc-reason'),minutes=qc.querySelector('#qc-rework-minutes'),status=qc.querySelector('#qc-guidance'),ar=document.documentElement.lang.startsWith('ar');
 reason.addEventListener('input',()=>status.textContent='');
 minutes.addEventListener('input',()=>status.textContent='');
 qc.addEventListener('submit',event=>{
  if(event.submitter?.value==='false'&&!reason.value.trim()){
   event.preventDefault();
   status.textContent=ar?'أدخل سبب التعديل قبل إعادة العمل للخياط.':'Enter the alteration reason before returning the job to the tailor.';
   reason.focus();
  }else if(event.submitter?.value==='false'&&(!Number.isInteger(Number(minutes.value))||Number(minutes.value)<1||Number(minutes.value)>1440)){
   event.preventDefault();status.textContent=ar?'أدخل مدة إعادة العمل من ١ إلى ١٤٤٠ دقيقة.':'Enter rework minutes between 1 and 1440.';minutes.focus();
  }else if(event.submitter?.value==='true'){minutes.value='';}
 });
}

const photo=document.querySelector('[data-job-photo-image]');
if(photo){
 const missing=()=>{const figure=photo.closest('[data-job-photo]');figure.querySelector('[data-job-photo-link]').hidden=true;figure.querySelector('[data-job-photo-missing]').hidden=false;};
 photo.addEventListener('error',missing);
 if(photo.complete&&photo.naturalWidth===0)missing();
}
