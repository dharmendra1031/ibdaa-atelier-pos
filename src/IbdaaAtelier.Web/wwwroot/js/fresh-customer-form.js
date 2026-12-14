(() => {
 for(const root of document.querySelectorAll('[data-customer-fields]')){
 const ar=root.dataset.ar==='true',t=(en,a)=>ar?a:en, field=id=>root.querySelector('#'+id);
 const country=field('CountryCode'),dial={KW:['+965',8],SA:['+966',9],AE:['+971',9],BH:['+973',8],QA:['+974',8],OM:['+968',8]};
 const digits=v=>v.replace(/[٠-٩۰-۹]/g,x=>String(x.charCodeAt(0)-(x.charCodeAt(0)>=1776?1776:1632)));
 function phone(input){
  input.setCustomValidity('');
  if(!input.value.trim())return;
  const [prefix,len]=dial[country.value]||dial.KW;
  let value=digits(input.value.trim()).replace(/[ ()-]/g,'');
  if(value.startsWith('00'))value='+'+value.slice(2);
  if(!value.startsWith('+')){
   if(len===9&&value.length===10&&value.startsWith('0'))value=value.slice(1);
   if(value.length===len)value=prefix+value;
   else if(value.length===prefix.length-1+len&&value.startsWith(prefix.slice(1)))value='+'+value;
  }
  if(!value.startsWith(prefix)||!new RegExp('^[1-9][0-9]{'+(len-1)+'}$').test(value.slice(prefix.length)))
   input.setCustomValidity(t('Enter a valid mobile for the selected country.','أدخل رقم هاتف صحيحاً للدولة المختارة.'));
  else input.value=value;
 }
 const labels={KW:[t('Address (optional)','العنوان (اختياري)'),t('Enter only if the customer agrees.','أدخل العنوان بموافقة العميل فقط.')],SA:[t('Saudi National Address','العنوان الوطني السعودي'),t('All seven National Address fields are required.','جميع حقول العنوان الوطني السبعة مطلوبة.')],OM:[t('Address (optional at creation)','العنوان (اختياري عند الإنشاء)'),t('Full address required before shipping.','العنوان الكامل مطلوب قبل الشحن.')]};
 function refresh(){
 const code=country.value, [prefix,len]=dial[code]||dial.KW;
 const addressSection=root.querySelector('[data-address-section]');
 const addressRequired=['SA','AE','BH','QA'].includes(code);
 if(addressSection){
  const hasAddress=Array.from(addressSection.querySelectorAll('input,textarea')).some(input=>input.value.trim());
  const hasError=Array.from(addressSection.querySelectorAll('.text-danger')).some(node=>node.textContent.trim());
  addressSection.open=addressRequired||hasAddress||hasError;
  addressSection.querySelector('summary').setAttribute('aria-disabled',String(addressRequired));
 }
 const optional=root.querySelector('[data-customer-optional]');
 if(optional&&Array.from(optional.querySelectorAll('input,textarea')).some(input=>input.value.trim()))optional.open=true;
 root.querySelectorAll('[data-dial-prefix]').forEach(x=>x.textContent=prefix);
 for(const id of ['Mobile','AlternateMobile']){const input=field(id);input.placeholder=t(len+' digits or full international number','رقم محلي أو دولي');input.maxLength=40;input.dataset.localDigits=String(len);input.inputMode='tel';input.setCustomValidity('');}
 for(const block of root.querySelectorAll('[data-country-only],[data-required-for]')){
  const visible=!block.dataset.countryOnly||block.dataset.countryOnly.split(' ').includes(code);
  block.hidden=!visible;
  const required=visible&&!!block.dataset.requiredFor?.split(' ').includes(code);
  for(const input of block.querySelectorAll('input,textarea')){input.disabled=!visible;input.required=required;input.setCustomValidity('');if(!visible&&input.id==='NationalId')input.value='';}
  for(const mark of block.querySelectorAll('[data-required-mark]'))mark.hidden=!required;
 }
 const address=labels[code]||[t('Full address (required)','العنوان الكامل (مطلوب)'),t('City, area, street and building are required.','المدينة والمنطقة والشارع والمبنى مطلوبة.')];
 root.querySelector('[data-address-heading]').textContent=address[0];root.querySelector('[data-address-help]').textContent=address[1];
 for(const [id,pattern,hint] of [['House','[0-9]{4}','1234'],['PostalCode','[0-9]{5}','12345'],['AdditionalNumber','[0-9]{4}','1234'],['ShortAddress','[A-Z]{4}[0-9]{4}','ABCD1234']]){
  const input=field(id);if(code==='SA'){input.pattern=pattern;input.placeholder=hint;input.inputMode=id==='ShortAddress'?'text':'numeric';}
  else{input.removeAttribute('pattern');input.removeAttribute('placeholder');input.removeAttribute('inputmode');}
 }
 }
 for(const id of ['Mobile','AlternateMobile']){const input=field(id);input.addEventListener('input',()=>{input.setCustomValidity('');const v=digits(input.value);if(v!==input.value)input.value=v;});input.addEventListener('blur',()=>phone(input));}
 for(const id of ['House','PostalCode','AdditionalNumber','ShortAddress'])field(id).addEventListener('input',e=>{if(country.value==='SA'){e.target.value=digits(e.target.value);if(id==='ShortAddress')e.target.value=e.target.value.toUpperCase();}});
 const addressSection=root.querySelector('[data-address-section]');
 addressSection.querySelector('summary').addEventListener('click',e=>{
  if(['SA','AE','BH','QA'].includes(country.value))e.preventDefault();
 });
 // Reveal any invalid input inside an optional section before native validation focuses it.
 root.addEventListener('invalid',e=>{const section=e.target.closest('details');if(section)section.open=true;},true);
 country.addEventListener('change',()=>{
  if(root.dataset.originalCountry){
   for(const id of ['Area','Block','Street','House','Apartment','AddressNotes','City','District','PostalCode','AdditionalNumber','ShortAddress'])field(id).value='';
  }
  refresh();
  // Never silently turn an old international number into a different subscriber's number.
  phone(field('Mobile'));phone(field('AlternateMobile'));
 });
 root.closest('form').addEventListener('submit',e=>{phone(field('Mobile'));phone(field('AlternateMobile'));if(!root.closest('form').reportValidity())e.preventDefault();},true);
 refresh();
 }
})();
