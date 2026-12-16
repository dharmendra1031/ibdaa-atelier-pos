(() => {
 const dateText=v=>typeof v==="string"&&/^\d{4}-\d{2}-\d{2}$/.test(v)?v.split("-").reverse().join("-"):v;

 const root=document.getElementById('fresh-booking'); if(!root)return;
 const ar=root.dataset.ar==='true', t=(en,a)=>ar?a:en, el=id=>document.getElementById(id);
 const tailoringAuto=root.dataset.autoTailor==='true',canAssign=root.dataset.canAssign==='true',approveAltPrice=root.dataset.approveAlterationPrice==='true';
 let alteration=false,autoTailor=tailoringAuto,altPolicy=null;
 let editingLine=-1, item=null, cart=[], busy=false, completed=false, uncertain=false, itemLoading=false, loadVersion=0,manualChoice=null,manualReady=false;
 const result=el('booking-result'), customer=el('customer-list'), products=el('product-list');
 const draftStatus=el('pos-draft-status'),draftPanel=el('pos-draft-found'),draftWorkspace=root.querySelector('.fresh-pos-workspace');
 let draftRevision=null,draftFound=null,draftBusy=false;
 let draftReady=false,draftTimer=null,draftWrite=null,draftSaved=null,draftOwnerKey=null,draftBlocked=false;

 const message=x=>{if(el('item-dialog').open){el('item-error').textContent=x;return;}result.textContent=x;el('quote-result').textContent=x;}, name=x=>ar?(x.nameAr||x.name):x.name;
 function option(select,value,label){const o=document.createElement('option');o.value=value;o.textContent=label;select.append(o);}
 async function get(url,args){
  const target=new URL(url,location.href);for(const [key,value] of Object.entries(args))target.searchParams.set(key,value);
  const controller=new AbortController(),timeout=setTimeout(()=>controller.abort(),15000);
  try{
  const r=await fetch(target,{credentials:'same-origin',signal:controller.signal});
  if(r.status===401||r.redirected&&new URL(r.url).pathname==='/login')throw Error(t('Session expired. Sign in again.','انتهت الجلسة. سجل الدخول مرة أخرى.'));
  if(r.status===403)throw Error(t('You do not have permission to access this product.','ليس لديك صلاحية الوصول إلى هذا المنتج.'));
  if(r.status===404)throw Error(t('Product is unavailable. Refresh the catalogue.','المنتج غير متاح. حدث الكتالوج.'));
  if(r.status===400){
   const data=await r.json().catch(()=>null);
   throw Error(data?.error==='measurement-choices'?t('Product measurement choices are invalid. Review Product Master.','خيارات قياسات المنتج غير صالحة. راجع بيانات المنتج.'):t('Product details are invalid. Review Product Master.','بيانات المنتج غير صالحة. راجع بيانات المنتج.'));
  }
  if(!r.ok||!r.headers.get('content-type')?.includes('application/json'))throw Error(t('Unable to load product details. Try again or ask the administrator.','تعذر تحميل بيانات المنتج. أعد المحاولة أو راجع المسؤول.'));
  return await r.json();
  }catch(e){if(controller.signal.aborted)throw Error(t('Request timed out. Retry.','انتهت مهلة الطلب. أعد المحاولة.'));throw e;}
  finally{clearTimeout(timeout);}
 }
 const allowWalkIn=root.dataset.walkIn==='true';
 const isWalkIn=()=>customer.value==='0';
 const walkInRow={id:0,name:'Walk-in Customer',nameAr:'عميل عابر',mobile:'',countryCode:'KW'};
 function isGcc(){const country=customer.selectedOptions[0]?.dataset.country;return !!country&&country!=='KW';}
 function updateNextStep(){
  const step=busy?'saving':uncertain?'retry':completed?'done':!channel.value?'source':!customer.value?'customer':el('item-dialog').open?'measurements':el('delivery-quote-dialog').open?'payment':cart.length?'review':'product';
  const prompts={
   source:t('1. Choose where the order came from','١. اختر مصدر الطلب'),
   customer:t('2. Find or add the customer','٢. ابحث عن العميل أو أضفه'),
   product:t('3. Choose a product photo or alteration','٣. اختر صورة المنتج أو خدمة التعديل'),
   measurements:t('4. Enter the item details and add it to the order','٤. أدخل تفاصيل القطعة وأضفها إلى الطلب'),
   review:t('5. Review order & payment, or add another item','٥. راجع الطلب والدفع أو أضف قطعة أخرى'),
   payment:t('5. Choose payment and confirm the order','٥. اختر الدفع وأكد الطلب'),
   saving:t('Saving your order. Please do not close this page.','جار حفظ الطلب. لا تغلق الصفحة.'),
   retry:t('Order result not confirmed. Confirm again to check the same order.','لم يتم تأكيد نتيجة الطلب. أكد مجدداً للتحقق من نفس الطلب.'),
   done:t('Order saved. Open the invoice.','تم حفظ الطلب. افتح الفاتورة.')
  };
  if(root.dataset.nextStep!==step){root.dataset.nextStep=step;el('pos-next-text').textContent=prompts[step];}
 }
 function sync(){const locked=busy||completed||uncertain;el('import-website-pdf').disabled=locked||cart.length>0||alteration;for(const id of ['pos-tailoring','pos-alteration']){const b=el(id);if(b)b.disabled=locked||itemDialog.open;}for(const button of el('checkout-method-buttons').querySelectorAll('button'))button.disabled=locked;el('new-pos-customer').disabled=locked||!channel.value;el('customer-search').disabled=locked||!channel.value;el('find-customer').disabled=locked||!channel.value;el('open-order-details').disabled=locked;el('edit-order-address').disabled=locked;el('use-order-address').disabled=locked;el('order-channel').disabled=locked||(isGcc()&&cart.length>0);fulfillment.disabled=locked||isGcc();el('close-delivery-quote').disabled=busy||uncertain;el('book-submit').disabled=busy||completed||!cart.length||!customer.value||(!uncertain&&(!quote||!validCheckout()));el('preview-delivery').disabled=busy||completed||uncertain||!cart.length||!customer.value||!el('order-channel').value;el('booking-guidance').textContent=locked?'':!channel.value?t('Select Shop, Home Visit or Website.','اختر قناة البيع.'):!customer.value?t('Select a customer to continue.','اختر العميل للمتابعة.'):!cart.length?t('Add at least one item to the cart.','أضف بنداً واحداً على الأقل.'):'';el('add-line').disabled=busy||completed||uncertain||itemLoading||!item||!materialInputsValid()||(!autoTailor&&!manualReady)||((alteration||item?.product.type===1)&&!itemEstimate);updateNextStep();syncDraftButtons();}
 // Display metadata stays in the browser; only IDs and quantities enter booking.
 function setLineMaterials(line,details){
  if(details.product.type!==2)return;
  line.materials=(details.materials||[]).map(m=>({materialId:m.materialId,quantityPerPiece:Number(materialEdits.get(m.materialId)??m.quantityPerPiece)}));
  line.materialDisplay=(details.materials||[]).map(m=>({materialId:m.materialId,name:name(m),unitCode:m.unitCode,decimalPlaces:m.decimalPlaces}));
 }
 function lineMaterialTotals(line){
  const metadata=new Map((line.materialDisplay||[]).map(m=>[m.materialId,m]));
  return (line.materials||[]).filter(m=>m.quantityPerPiece>0&&metadata.has(m.materialId)).map(m=>({...metadata.get(m.materialId),milli:Math.round(m.quantityPerPiece*1000)*line.quantity}));
 }
 function materialQuantity(m){return (m.milli/1000).toFixed(m.decimalPlaces)+' '+m.unitCode;}
 function drawQuoteMaterialStock(preview){
  const section=el('quote-material-stock'),list=el('quote-material-stock-list'),rows=preview.materialStock;
  list.replaceChildren();section.hidden=!Array.isArray(rows)||rows.length===0;
  if(section.hidden)return;
  for(const m of rows){
   const row=document.createElement('div');row.className='small border-top py-1';
   const label=document.createElement('strong');label.textContent=name(m);row.append(label);
   const details=document.createElement('div');
   const fmt=n=>Number(n).toFixed(m.decimalPlaces)+' '+m.unitCode;
   details.textContent=t('Required: ','المطلوب: ')+fmt(m.requiredQuantity)+' · '+t('In stock: ','المخزون: ')+fmt(m.availableQuantity);
   row.append(details);
   if(m.outstandingQuantity>0){
    const demand=document.createElement('div');demand.dataset.materialDemand='';
    demand.textContent=t('Outstanding jobs: ','متطلبات الأعمال القائمة: ')+fmt(m.outstandingQuantity)+' · '+t('Uncommitted stock: ','المخزون غير الملتزم به: ')+fmt(m.uncommittedQuantity);
    row.append(demand);
   }
   const shortage=Math.max(0,Math.round(Number(m.requiredQuantity)*1000)-Math.round(Number(m.availableQuantity)*1000))/1000;
   const projected=Math.max(0,Math.round(Number(m.requiredQuantity)*1000)-Math.round(Number(m.uncommittedQuantity)*1000))/1000;
   if(projected>shortage){const warning=document.createElement('div');warning.className='text-warning-emphasis';warning.dataset.materialProjectedShortage='';warning.textContent=t('Shortage after existing demand: ','النقص بعد الطلبات القائمة: ')+fmt(projected);row.append(warning);}
   if(shortage>0){const warning=document.createElement('div');warning.className='text-danger';warning.dataset.materialShortage='';warning.textContent=t('Shortage: ','النقص: ')+fmt(shortage);row.append(warning);}
   list.append(row);
  }
 }
 function drawCartMaterials(){
  const section=el('cart-materials'),list=el('cart-materials-list'),totals=new Map();
  for(const line of cart)for(const m of lineMaterialTotals(line)){
   const existing=totals.get(m.materialId);
   if(existing)existing.milli+=m.milli;else totals.set(m.materialId,{...m});
  }
  list.replaceChildren();section.hidden=totals.size===0;
  for(const m of totals.values()){
   const row=document.createElement('div');row.className='d-flex justify-content-between gap-2';row.dataset.cartMaterial=String(m.materialId);
   const label=document.createElement('span');label.textContent=m.name;
   const quantity=document.createElement('strong');quantity.dir='ltr';quantity.dataset.cartMaterialQuantity='';quantity.textContent=materialQuantity(m);
   row.append(label,quantity);list.append(row);
  }
 }
 function drawCart(focusLast=false){
  const body=el('cart-lines'),scroll=body.closest('.fresh-cart-table'),top=scroll.scrollTop,rows=document.createDocumentFragment();
  el('cart-count').textContent=t('Items: ','العناصر: ')+cart.length;
  cart.forEach((line,i)=>{
   const tr=document.createElement('tr');for(const value of [line.label,line.quantity,(Math.round(line.quotedPrice*1000)*line.quantity/1000).toFixed(3)]){const td=document.createElement('td');td.textContent=value;tr.append(td);}
   const details=[line.serviceId?t('Alteration','تعديل'):t('Product','منتج'),line.displaySize,line.displayColour].filter(Boolean);
   if(line.serviceId&&line.garment)details.push(line.garment);
   const measured=line.serviceId?line.measurements.filter(m=>m.current!==null&&m.target!==null).length:line.measurements.length;
   if(measured)details.push(t('Measurements: ','القياسات: ')+measured);

   if(details.length){const note=document.createElement('div');note.className='small text-secondary';note.textContent=details.join(' · ');tr.cells[0].append(note);}
   const materials=lineMaterialTotals(line);
   if(materials.length){const note=document.createElement('div');note.className='small text-secondary';note.dataset.lineMaterials='';note.textContent=materials.map(m=>m.name+': '+materialQuantity(m)).join(' · ');tr.cells[0].append(note);}
   const dateCell=document.createElement('td');dateCell.dataset.lineDelivery=String(i);dateCell.className='small';tr.insertBefore(dateCell,tr.cells[2]);
   const td=document.createElement('td');
   const edit=document.createElement('button');edit.type='button';edit.className='btn btn-sm btn-outline-primary me-1';edit.textContent=t('Edit','تعديل');edit.disabled=busy||completed||uncertain;edit.onclick=()=>editLine(i);
   const remove=document.createElement('button');remove.type='button';remove.className='btn btn-sm btn-outline-danger';remove.textContent=t('Remove','حذف');remove.disabled=busy||completed||uncertain;remove.onclick=()=>{cart.splice(i,1);invalidateQuote(null,true);drawCart();};
   td.append(edit,remove);tr.append(td);rows.append(tr);
  });
  body.replaceChildren(rows);drawCartMaterials();refreshCartSchedule();scroll.scrollTop=focusLast?scroll.scrollHeight:top;sync();queueDraftSave();
 }
 const channel=el('order-channel'),fulfillment=el('order-fulfillment');
 let frozenBooking=null, quote=null, quoteVersion=0, quoteTimer=null, quoteData=null, cartEstimate=null, quoteSignature=null, bookedOrder=null, receiptTab=null, quoteAbort=null, quoteRequestOpen=false;
 function refreshCartSchedule(){
  const data=quoteData||cartEstimate;
  for(const cell of el('cart-lines').querySelectorAll('[data-line-delivery]')){
   const line=data?.lineDates?.find(x=>x.lineIndex===Number(cell.dataset.lineDelivery));
   cell.textContent=line?dateText(line.deliveryDate):'—';
   if(line?.tailorId){const note=document.createElement('small');note.className='d-block text-secondary';note.textContent=ar?(line.tailorNameAr||line.tailorName):line.tailorName;cell.append(note);}
  }
  const subtotal=cart.reduce((sum,line)=>sum+Math.round(line.quotedPrice*1000)*line.quantity,0)/1000;
  el('cart-subtotal').textContent=Number(data?.subtotal??subtotal).toFixed(3);
  const shipping=data?.shippingCharge??(!cart.length||fulfillment.value==='1'?0:null);
  el('cart-shipping').textContent=shipping===null?'—':Number(shipping).toFixed(3);
  el('cart-total').textContent=data?Number(data.grandTotal).toFixed(3):shipping===null?'—':subtotal.toFixed(3);
  el('cart-estimate-label').textContent=cartEstimate&&!quoteData?t('(estimate)','(تقديري)'):'';
 }
 function invalidateQuote(estimate=null,redrawPending=false){
  quote=null;quoteData=null;cartEstimate=estimate;quoteSignature=null;quoteVersion++;clearTimeout(quoteTimer);quoteAbort?.abort();quoteRequestOpen=false;el('delivery-quote').hidden=true;
  if(!redrawPending)refreshCartSchedule();
  if(el('delivery-quote-dialog').open&&!busy&&!uncertain)el('delivery-quote-dialog').close();
  el('cart-delivery-date').textContent=estimate?dateText(estimate.deliveryDate):!cart.length?'—':!customer.value||!channel.value?t('Select customer and channel','اختر العميل وقناة البيع'):t('Calculating…','جار الحساب…');
  if(!estimate&&cart.length&&customer.value&&channel.value&&!busy&&!completed&&!uncertain)quoteTimer=setTimeout(()=>requestQuote(false),150);
  if(!redrawPending)sync();queueDraftSave();
 }
 function refreshAddressSummary(){
  const summary=el('pos-address-summary'),fields=Array.from(el('delivery-address').querySelectorAll('input'));
  summary.hidden=!customer.value||fulfillment.value!=='2'||isGcc();
  const values=fields.map(f=>f.value.trim()),complete=values.every(Boolean);
  el('pos-address-text').textContent=complete?values[0]+' · '+t('Block ','قطعة ')+values[1]+' · '+t('Street ','شارع ')+values[2]+' · '+t('House ','منزل ')+values[3]:t('Delivery address incomplete. Enter the address.','عنوان التسليم غير مكتمل. أدخل العنوان.');
  return complete;
 }
 function deliveryFields(){
 const web=el('web-reference'),address=el('delivery-address'),gcc=isGcc();
 const guest=isWalkIn();
 if(gcc){channel.value='3';fulfillment.value='2';}
 if(guest){channel.value='1';fulfillment.value='1';}
 for(const opt of fulfillment.options){opt.hidden=opt.disabled=(gcc&&opt.value!=='2')||(guest&&opt.value!=='1');}
 el('walk-in-details').hidden=!guest;
 for(const id of ['walk-in-name','walk-in-mobile'])el(id).disabled=!guest||busy||completed||uncertain;
 el('import-website-pdf').hidden=alteration||channel.value!=='3';web.hidden=channel.value!=='3';const ref=web.querySelector('input');ref.required=!web.hidden;ref.disabled=web.hidden;
 el('saved-address').value=gcc?'true':'false';el('gcc-address').hidden=!gcc;
 address.hidden=fulfillment.value!=='2'||!!gcc;for(const field of address.querySelectorAll('input')){field.required=!address.hidden;field.disabled=address.hidden;}
 refreshAddressSummary();
 }
 channel.onchange=()=>{
  if(customerLocked())return;
  if((isGcc()&&channel.value!=='3')||(isWalkIn()&&channel.value!=='1')){
   if(cart.length){channel.value=isWalkIn()?'1':'3';message(t('Remove cart items before changing channel.','أزل بنود السلة قبل تغيير القناة.'));return;}
   selectedCustomer=null;customer.replaceChildren();searchInput.value='';el('walk-in-name').value='';el('walk-in-mobile').value='';
   el('selected-customer-name').textContent=t('No customer selected','لم يتم اختيار عميل');el('selected-customer-mobile').textContent='';
   const history=el('pos-customer-history');if(history)history.hidden=true;
   fulfillment.value='1';for(const f of el('delivery-address').querySelectorAll('input'))f.value='';el('saved-address-hint').hidden=true;
   el('book-form').querySelector('[name=notes]').value='';showDeliveryDetails(false);
  }
  if(channel.value!=='3')el('web-reference').querySelector('input').value='';
  closeCustomerResults();deliveryFields();invalidateQuote();
  if(!selectedCustomer&&searchInput.value.trim().length>=2)findCustomers();
  else if(!selectedCustomer&&channel.value&& !itemDialog.open)searchInput.focus();
 };
 fulfillment.onchange=()=>{deliveryFields();showDeliveryDetails(fulfillment.value==='2'&&!isGcc()&&!refreshAddressSummary());invalidateQuote();};deliveryFields();
 const searchInput=el('customer-search'),customerResults=el('customer-results'),customerStatus=el('customer-search-status');
 let selectedCustomer=null, customerRows=[], customerIndex=-1, customerVersion=0, customerAbort=null, customerTimer=null;
 const customerLocked=()=>busy||completed||uncertain;
 function closeCustomerResults(){clearTimeout(customerTimer);customerVersion++;customerAbort?.abort();customerRows=[];customerIndex=-1;customerResults.replaceChildren();customerResults.hidden=true;searchInput.setAttribute('aria-expanded','false');searchInput.removeAttribute('aria-activedescendant');}
 function canChangeCustomer(){if(!selectedCustomer||!cart.length)return true;message(t('Remove the cart items before changing customer.','أزل بنود السلة قبل تغيير العميل.'));return false;}
 function selectCustomer(row,approved=false){
  if(customerLocked()||!channel.value||(row.id===0&&(!allowWalkIn||channel.value!=='1'))||channel.value!=='3'&&row.countryCode!=='KW')return false;
  const changed=selectedCustomer&&String(selectedCustomer.id)!==String(row.id);
  if(changed&&!approved&&!canChangeCustomer())return false;
  if(changed){cart=[];++loadVersion;item=null;products.value='';for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed','false');render();
   for(const f of el('delivery-address').querySelectorAll('input'))f.value='';el('book-form').querySelector('[name=notes]').value='';el('web-reference').querySelector('input').value='';fulfillment.value='1';showDeliveryDetails(false);}
  if(!selectedCustomer||changed){
   el('walk-in-name').value='';el('walk-in-mobile').value='';
   const saved=row.countryCode==='KW'?row.kuwaitAddress:null;
   for(const field of el('delivery-address').querySelectorAll('input'))field.value=saved?.[field.name]||'';
   el('saved-address-hint').hidden=!saved||!Object.values(saved).some(Boolean);
  }
  selectedCustomer=row;customer.replaceChildren();option(customer,row.id,row.id===0?name(row):name(row)+' — '+row.mobile+' ('+row.countryCode+')');customer.lastElementChild.dataset.country=row.countryCode;customer.value=String(row.id);
  el('selected-customer-name').textContent=name(row);el('selected-customer-mobile').textContent=row.id===0?t('Without registration','بدون تسجيل'):row.mobile+' · '+row.countryCode;
  const history=el('pos-customer-history');if(history){history.href=history.dataset.base+'?'+new URLSearchParams({id:row.id});history.hidden=row.id===0;}
  closeCustomerResults();searchInput.value=row.id===0?name(row):row.mobile;customerStatus.textContent='';deliveryFields();invalidateQuote(null,true);drawCart();return true;
 }
 function highlightCustomer(index){if(!customerRows.length)return;customerIndex=(index+customerRows.length)%customerRows.length;for(const [i,b] of Array.from(customerResults.children).entries())b.setAttribute('aria-selected',String(i===customerIndex));const active=customerResults.children[customerIndex];searchInput.setAttribute('aria-activedescendant',active.id);active.scrollIntoView({block:'nearest'});}
 function drawCustomerResults(rows){
   customerRows=rows;customerResults.hidden=false;searchInput.setAttribute('aria-expanded','true');
   if(!rows.length){customerResults.textContent=t('No matching customer. Use New customer.','لا يوجد عميل مطابق. أضف عميلاً جديداً.');}
   for(const [i,row] of rows.entries()){const b=document.createElement('button');b.type='button';b.id='pos-customer-option-'+i;b.className='fresh-customer-option';b.setAttribute('role','option');b.setAttribute('aria-selected','false');const title=document.createElement('strong');title.textContent=name(row);const small=document.createElement('small');small.dir=row.id===0?'auto':'ltr';small.textContent=row.id===0?t('Without customer registration','بدون تسجيل عميل'):row.mobile+' · '+row.countryCode;b.append(title,small);b.onmousedown=e=>e.preventDefault();b.onclick=()=>{if(selectCustomer(row))el('product-search').focus();};customerResults.append(b);}
   customerStatus.textContent=rows.length+t(' results',' نتائج');
 }
 function matchesWalkIn(query){return allowWalkIn&&channel.value==='1'&&(!query||walkInRow.name.toLowerCase().startsWith(query.toLowerCase())||walkInRow.nameAr.startsWith(query));}
 async function findCustomers(){
  if(customerLocked()||!channel.value)return;const query=searchInput.value.trim();closeCustomerResults();
  if(query.length<2){if(matchesWalkIn(query)){drawCustomerResults([walkInRow]);return;}customerStatus.textContent=t('Enter at least two characters.','أدخل حرفين على الأقل.');return;}
  const version=customerVersion,controller=new AbortController();customerAbort=controller;let timedOut=false;const timeout=setTimeout(()=>{timedOut=true;controller.abort();},12000);customerStatus.textContent=t('Searching customers…','جار البحث عن العملاء…');
  try{const response=await fetch(root.dataset.customers+'?'+new URLSearchParams({search:query,channel:channel.value}),{credentials:'same-origin',signal:controller.signal});
   if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Customer search failed. Retry.','تعذر البحث. أعد المحاولة.'));
   const rows=await response.json();if(version!==customerVersion||customerLocked())return;
   drawCustomerResults(matchesWalkIn(query)?[walkInRow,...rows]:rows);
  }catch(e){if((timedOut||!controller.signal.aborted)&&version===customerVersion){const detail=timedOut?t('Customer search timed out. Retry.','انتهت مهلة البحث. أعد المحاولة.'):e.message;customerResults.hidden=false;customerResults.textContent=detail;customerStatus.textContent=detail;}}finally{clearTimeout(timeout);}
 }
 searchInput.addEventListener('focus',()=>{if(!customerLocked()&&matchesWalkIn(searchInput.value.trim())&&!searchInput.value.trim()){closeCustomerResults();drawCustomerResults([walkInRow]);}});
 searchInput.addEventListener('input',()=>{closeCustomerResults();if(!customerLocked()&&(matchesWalkIn(searchInput.value.trim())||searchInput.value.trim().length>=2))customerTimer=setTimeout(findCustomers,250);});
 for(const id of ['walk-in-name','walk-in-mobile'])el(id).addEventListener('change',()=>{if(isWalkIn()&&!customerLocked())invalidateQuote();});
 searchInput.addEventListener('keydown',e=>{if(customerLocked())return;if(e.key==='ArrowDown'&&customerRows.length){e.preventDefault();highlightCustomer(customerIndex+1);}else if(e.key==='ArrowUp'&&customerRows.length){e.preventDefault();highlightCustomer(customerIndex<0?customerRows.length-1:customerIndex-1);}else if(e.key==='Enter'){e.preventDefault();if(customerIndex>=0){if(selectCustomer(customerRows[customerIndex]))el('product-search').focus();}else if(customerRows.length===1&&(customerRows[0].id===0||searchInput.value.trim().replace(/[ ()-]/g,'')===customerRows[0].mobile)){if(selectCustomer(customerRows[0]))el('product-search').focus();}else findCustomers();}else if(e.key==='Escape'){e.preventDefault();closeCustomerResults();}});
 el('find-customer').onclick=findCustomers;
 document.addEventListener('pointerdown',e=>{if(!e.target.closest('.fresh-customer-lookup'))closeCustomerResults();});
 function showDeliveryDetails(show){el('order-details-panel').hidden=!show;el('open-order-details').setAttribute('aria-expanded',String(show));}
 el('open-order-details').onclick=()=>{if(!customerLocked()){closeCustomerResults();showDeliveryDetails(el('order-details-panel').hidden);}};
 el('edit-order-address').onclick=()=>{if(!customerLocked()){closeCustomerResults();showDeliveryDetails(true);el('delivery-address').querySelector('input').focus();}};
 el('use-order-address').onclick=()=>{if(customerLocked())return;const fields=Array.from(el('delivery-address').querySelectorAll('input'));const invalid=fields.find(f=>!f.value.trim()||!f.checkValidity());if(invalid){invalid.focus();message(t('Enter all four delivery address fields.','أدخل جميع حقول عنوان التسليم الأربعة.'));return;}refreshAddressSummary();showDeliveryDetails(false);result.textContent='';};
 el('delivery-address').addEventListener('input',()=>{el('saved-address-hint').hidden=true;refreshAddressSummary();});
 el('close-delivery-quote').onclick=()=>{if(!busy&&!uncertain)el('delivery-quote-dialog').close();};
 el('delivery-quote-dialog').addEventListener('cancel',e=>{if(busy||uncertain)e.preventDefault();});
 const customerDialog=el('pos-customer-dialog'),customerForm=el('pos-customer-form');let creatingCustomer=false,pendingPdf=null;
 el('new-pos-customer').onclick=()=>{if(!customerLocked()&&channel.value&&canChangeCustomer()){
  closeCustomerResults();el('pos-customer-error').textContent='';
  const country=customerForm.querySelector('#CountryCode'),local=channel.value!=='3';
  if(local&&country.value!=='KW'){customerForm.reset();country.value='KW';}
  for(const opt of country.options){opt.disabled=opt.hidden=local&&opt.value!=='KW';}
  country.dispatchEvent(new Event('change'));customerDialog.showModal();customerForm.querySelector('#Mobile').focus();
 }};
 el('pos-customer-cancel').onclick=()=>{if(!creatingCustomer){pendingPdf=null;customerDialog.close();}};
 customerDialog.addEventListener('cancel',e=>{if(creatingCustomer)e.preventDefault();else pendingPdf=null;});
 customerForm.addEventListener('submit',async e=>{
  e.preventDefault();if(creatingCustomer||!customerForm.reportValidity()||customerLocked()||!canChangeCustomer())return;
  creatingCustomer=true;el('pos-customer-save').disabled=true;el('pos-customer-cancel').disabled=true;
  const err=el('pos-customer-error');err.textContent=t('Saving customer…','جار حفظ العميل…');
  try{
   const form=new FormData(customerForm);form.set('posChannel',channel.value);
   const response=await fetch(customerForm.action,{method:'POST',body:form,credentials:'same-origin'});
   if(!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Unable to save customer. Sign in or search before retrying.','تعذر حفظ العميل. سجل الدخول أو ابحث قبل إعادة المحاولة.'));
   const data=await response.json();
   if(!response.ok){err.textContent=Array.isArray(data.errors)?data.errors.join('\n'):t('Customer could not be saved.','تعذر حفظ العميل.');return;}
   if(!data.id||!data.mobile||!data.countryCode)throw Error(t('Customer response unavailable. Search before retrying.','الاستجابة غير متاحة. ابحث قبل إعادة المحاولة.'));
   selectCustomer(data,true);customerForm.reset();customerForm.querySelector('[data-customer-optional]').open=false;customerForm.querySelector('#CountryCode').dispatchEvent(new Event('change'));customerDialog.close();if(pendingPdf){const imported=pendingPdf;pendingPdf=null;applyWebsitePdf(imported);}else {message(t('New customer selected.','تم اختيار العميل الجديد.'));el('product-search').focus();}err.textContent='';
  }catch(ex){err.textContent=ex.message;}
  finally{customerForm.querySelector('#NationalId').value='';creatingCustomer=false;el('pos-customer-save').disabled=false;el('pos-customer-cancel').disabled=false;}
 });
 let catalogueVersion=0, nextBefore=null, cursors=[null], appliedSearch='', appliedCategory='', catalogueAbort=null, catalogueTimer=null, catalogueRows=[], alterationCatalogue=null;
 const catalogueTimeoutMs=12000, catalogueTtlMs=15000;
 // Bounded page-local display cache; price, stock and permissions are still
 // verified by the existing server operations. Never persist across sessions.
 const productPageCache=new Map();
 let catalogueCacheGeneration=0;
 function clearCatalogueCache(){productPageCache.clear();alterationCatalogue=null;catalogueCacheGeneration++;}
 function cachedProductPage(key){
  const entry=productPageCache.get(key);
  if(!entry||Date.now()-entry.at>=catalogueTtlMs){productPageCache.delete(key);return null;}
  return entry.rows;
 }
 function rememberProductPage(key,rows){
  productPageCache.delete(key);
  if(productPageCache.size>=12)productPageCache.delete(productPageCache.keys().next().value);
  productPageCache.set(key,{at:Date.now(),rows});
 }
 // Short-lived page-local master data only. Never cache customer measurements,
 // cart edits, stock-sensitive items or server scheduling/payment results.
 const initialItemCache=new Map();
 let itemCacheGeneration=0;
 function clearItemCache(){initialItemCache.clear();itemCacheGeneration++;}
 document.addEventListener('visibilitychange',()=>{if(document.hidden){clearItemCache();clearCatalogueCache();}});
 window.addEventListener('pagehide',()=>{clearItemCache();clearCatalogueCache();});
 async function initialProductDetails(args){
  const key=String(args.id),cached=initialItemCache.get(key);
  if(cached&&Date.now()-cached.at<catalogueTtlMs)return structuredClone(cached.data);
  initialItemCache.delete(key);
  const generation=itemCacheGeneration;
  const data=await get(root.dataset.item,args);
  if(generation===itemCacheGeneration&&data.product.type===2){
   if(initialItemCache.size>=32)initialItemCache.delete(initialItemCache.keys().next().value);
   initialItemCache.set(key,{at:Date.now(),data:structuredClone(data)});
  }
  return data;
 }
 const recentAlterations=()=>alterationCatalogue&&Date.now()-alterationCatalogue.at<catalogueTtlMs?alterationCatalogue.data:null;
 const productGrid=el('product-grid'),category=el('pos-category');
 async function switchMode(next){
  if(next===alteration||busy||completed||uncertain||itemDialog.open)return;
  clearItem();catalogueAbort?.abort();clearTimeout(catalogueTimer);catalogueVersion++;
  alteration=next;autoTailor=next?null:tailoringAuto;
  for(const [id,active] of [['pos-tailoring',!next],['pos-alteration',next]]){
   const b=el(id);b.setAttribute('aria-pressed',String(active));b.classList.toggle('btn-primary',active);b.classList.toggle('btn-outline-primary',!active);
  }
  category.hidden=next;category.value='';el('product-search').value='';
  el('product-search').placeholder=next?t('Service name','اسم الخدمة'):t('Product name or code','اسم المنتج أو الرمز');
  el('pos-catalogue-label').textContent=next?t('Service search','بحث عن الخدمة'):t('Product search','بحث عن المنتج');
  el('pos-cart-item-heading').textContent=t('Item','البند');
  el('item-dialog-title').textContent=next?t('Alteration details','تفاصيل التعديل'):t('Product details & measurements','تفاصيل المنتج والقياسات');
  products.replaceChildren();productGrid.replaceChildren();nextBefore=null;cursors=[null];el('previous-products').hidden=true;el('more-products').hidden=true;
  if(!next)drawCategories();
  deliveryFields();sync();message('');await searchProducts(0,true);
  if(customer.value)el('product-search').focus();
 }
 if(el('pos-tailoring')){el('pos-tailoring').onclick=()=>switchMode(false);el('pos-alteration').onclick=()=>switchMode(true);}
 function tileMedia(x,isAlteration){
  const media=document.createElement('span');media.className='product-media';
  const placeholder=()=>{media.replaceChildren();const note=document.createElement('span');note.textContent=t('No photo','لا توجد صورة');note.className='pos-missing-photo';media.append(note);};
  if(isAlteration?x.hasImage:x.imageId){
   const img=document.createElement('img');
   img.src=(isAlteration?root.dataset.alterationPhoto:root.dataset.photo)+'?'+new URLSearchParams(isAlteration?{id:x.id}:{id:x.id,imageId:x.imageId});
   img.alt=name(x);img.loading='lazy';img.onerror=placeholder;media.append(img);
  }else placeholder();
  return media;
 }
 function tile(x){
  const btn=document.createElement('button');btn.type='button';btn.className='fresh-product-tile';btn.dataset.productId=x.id;btn.setAttribute('aria-pressed','false');
  if(alteration){
   btn.dataset.serviceId=x.id;delete btn.dataset.productId;
   const details=document.createElement('span');details.className='fresh-tile-details';
   const title=document.createElement('strong');title.textContent=name(x);
   const kind=document.createElement('small');kind.textContent=x.workMinutes+' '+t('min per piece','دقيقة لكل قطعة');
   const price=document.createElement('b');price.dir='ltr';price.textContent=(x.priceType===2?t('From ','من '):'')+Number(x.price).toFixed(3)+' KWD';
   details.append(title,kind,price);btn.append(tileMedia(x,true),details);
   btn.disabled=autoTailor===null||(x.priceType===2&&!approveAltPrice);
   btn.onclick=()=>{if(!alteration||busy||completed||uncertain)return;products.value=String(x.id);openItem();};
   productGrid.append(btn);return;
  }
  const media=tileMedia(x,false);
  const details=document.createElement('span');details.className='fresh-tile-details';
  const code=document.createElement('small');code.textContent=x.code+' · '+(ar?x.categoryAr:x.category);
  const title=document.createElement('strong');title.textContent=name(x);
  const price=document.createElement('b');price.dir='ltr';price.textContent=Number(x.price).toFixed(3)+' KWD';
  const kind=document.createElement('span');kind.className='fresh-product-kind';kind.textContent=x.type===1?t('Ready-made','جاهز'):t('Made to measure','تفصيل');details.append(code,title,kind,price);btn.append(media,details);
  btn.onclick=()=>{if(busy||completed||uncertain)return;products.value=String(x.id);for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed',String(b===btn));openItem();};
  productGrid.append(btn);
 }
 async function searchProducts(direction=0,reuseCachedPage=false){
  if(busy||completed||uncertain)return;
  const cacheGeneration=catalogueCacheGeneration;
  if(alteration){
   clearTimeout(catalogueTimer);catalogueAbort?.abort();const controller=new AbortController();catalogueAbort=controller;const v=++catalogueVersion;
   productGrid.setAttribute('aria-busy','true');el('catalogue-page').textContent=t('Loading services…','جار تحميل الخدمات…');
   let timedOut=false;const timeout=setTimeout(()=>{timedOut=true;controller.abort();},catalogueTimeoutMs);
   try{
    // Short-lived, page-local catalogue; explicit Search refreshes.
     let data=reuseCachedPage?recentAlterations():null;
     if(!data){
      const response=await fetch(root.dataset.alterations+'?includePolicy=true',{credentials:'same-origin',signal:controller.signal});
      if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Services could not load. Use Search to retry.','تعذر تحميل الخدمات. أعد البحث.'));
      data=await response.json();
      if(v!==catalogueVersion||!alteration)return;
      if(cacheGeneration===catalogueCacheGeneration)alterationCatalogue={at:Date.now(),data};
     }
     if(v!==catalogueVersion||!alteration)return;
     if(cart.some(line=>line.serviceId)&&altPolicy!==null&&data.automatic!==altPolicy){autoTailor=null;productGrid.replaceChildren();products.replaceChildren();el('catalogue-page').textContent=t('Assignment setting changed. Remove alteration items and reload POS.','تغير إعداد الإسناد. أزل بنود التعديل وأعد التحميل.');return;}
    autoTailor=data.automatic??null;altPolicy=autoTailor;
    const search=el('product-search').value.trim().toLowerCase(),rows=data.services.filter(x=>(x.name+' '+x.nameAr).toLowerCase().includes(search));
    products.replaceChildren();option(products,'',t('Select service','اختر الخدمة'));productGrid.replaceChildren();
    for(const x of rows){option(products,x.id,name(x));tile(x);}
    el('catalogue-page').textContent=autoTailor===null?t('Configure alteration delivery and assignment in Admin Settings.','حدد إعدادات تسليم وإسناد التعديل.'):!rows.length?t('No active matching services. Review Alteration Master.','لا توجد خدمات نشطة مطابقة. راجع بيانات التعديل.'):rows.length+' '+t('services','خدمات');
    if(rows.some(x=>x.priceType===2)&&!approveAltPrice)el('catalogue-page').textContent+=' · '+t('Starting-price services require authorized pricing.','تتطلب الخدمات ذات السعر المبدئي صلاحية تحديد السعر.');
   }catch(e){if(v===catalogueVersion&&(timedOut||!controller.signal.aborted)){alterationCatalogue=null;productGrid.replaceChildren();el('catalogue-page').textContent=timedOut?t('Services timed out. Use Search to retry.','انتهت مهلة تحميل الخدمات. أعد البحث.'):e.message;}}finally{clearTimeout(timeout);if(v===catalogueVersion)productGrid.setAttribute('aria-busy','false');}
   return;
  }
  if(direction===1&&!nextBefore||direction===-1&&cursors.length===1)return;
  clearTimeout(catalogueTimer);catalogueAbort?.abort();const controller=new AbortController();catalogueAbort=controller;const v=++catalogueVersion;el('more-products').disabled=true;el('previous-products').disabled=true;productGrid.setAttribute('aria-busy','true');el('catalogue-page').textContent=t('Loading products…','جار تحميل المنتجات…');
  const pages=direction===1?[...cursors,nextBefore]:direction===-1?cursors.slice(0,-1):[null];
  const search=direction===0?el('product-search').value.trim():appliedSearch, selected=direction===0?category.value:appliedCategory;
  let timedOut=false;const timeout=setTimeout(()=>{timedOut=true;controller.abort();},catalogueTimeoutMs);
  try{
   const args={search};if(selected)args.categoryId=selected;if(pages.at(-1))args.before=pages.at(-1);
   const cacheKey=JSON.stringify([search,selected,pages.at(-1)]);
   // Category revisits, pagination and tab returns can reuse a recent page.
   // Typed product search and explicit refresh still request fresh data.
   let rows=(reuseCachedPage||direction!==0)?cachedProductPage(cacheKey):null;
   if(rows===null){
    const response=await fetch(root.dataset.products+'?'+new URLSearchParams(args),{credentials:'same-origin',signal:controller.signal});
    if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Catalogue could not load. Use Search to retry.','تعذر تحميل الكتالوج. أعد البحث.'));
    rows=await response.json();
    if(v!==catalogueVersion||alteration)return;
    if(cacheGeneration===catalogueCacheGeneration)rememberProductPage(cacheKey,rows);
   }
   if(v!==catalogueVersion||alteration||busy||completed||uncertain)return;
   if(!rows.length&&direction===1){nextBefore=null;el('more-products').hidden=true;el('catalogue-page').textContent=t('Page ','صفحة ')+cursors.length+t(' · End of catalogue',' · نهاية الكتالوج');return;}
   cursors=pages;appliedSearch=search;appliedCategory=selected;category.value=selected;
   productGrid.replaceChildren();const currentId=products.value;const currentLabel=products.selectedOptions[0]?.textContent;products.replaceChildren();option(products,'',t('Select product','اختر المنتج'));
   for(const x of rows){option(products,x.id,x.code+' — '+name(x));tile(x);}
   if(currentId){if(!rows.some(x=>String(x.id)===currentId))option(products,currentId,currentLabel||currentId);products.value=currentId;for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed',String(b.dataset.productId===currentId));}
   if(!currentId)productGrid.closest('.fresh-product-scroll').scrollTop=0;
   nextBefore=rows.length===36?rows[rows.length-1].id:null;el('more-products').hidden=!nextBefore;el('previous-products').hidden=cursors.length===1;
   el('catalogue-page').textContent=t('Page ','صفحة ')+cursors.length+' · '+rows.length+t(' of up to 36 products',' منتجاً من ٣٦');
   if(!rows.length){const empty=document.createElement('p');empty.textContent=t('No active matching products. Check the search or review the catalogue in Product Master.','لا توجد منتجات نشطة مطابقة. راجع البحث أو الكتالوج.');productGrid.append(empty);}
  }catch(e){if((timedOut||!controller.signal.aborted)&&v===catalogueVersion){clearCatalogueCache();clearItemCache();el('catalogue-page').textContent=timedOut?t('Products timed out. Use Search to retry.','انتهت مهلة تحميل المنتجات. أعد البحث.'):e.message;el('more-products').hidden=true;el('previous-products').hidden=true;}}finally{clearTimeout(timeout);if(v===catalogueVersion){productGrid.setAttribute('aria-busy','false');el('more-products').disabled=false;el('previous-products').disabled=false;}}
 }
 el('find-product').onclick=()=>{clearItemCache();clearCatalogueCache();searchProducts();};category.onchange=()=>searchProducts(0,true);el('more-products').onclick=()=>searchProducts(1);el('previous-products').onclick=()=>searchProducts(-1);
 el('product-search').addEventListener('input',()=>{clearTimeout(catalogueTimer);catalogueAbort?.abort();catalogueVersion++;productGrid.setAttribute('aria-busy','true');catalogueTimer=setTimeout(()=>searchProducts(0,alteration),250);});
 el('product-search').addEventListener('keydown',e=>{if(e.key==='Enter'){e.preventDefault();clearItemCache();clearCatalogueCache();searchProducts();}});
 function drawCategories(){const previous=category.value;category.replaceChildren();option(category,'',t('All categories','كل الفئات'));
  for(const cat of catalogueRows)option(category,cat.id,name(cat));
  category.value=Array.from(category.options).some(o=>o.value===previous)?previous:'';}
 async function initialiseCatalogue(){
   try{
    // The first unfiltered product page does not depend on the category list.
    const initialVersion=catalogueVersion;
    const categories=get(root.dataset.categories,{}).then(rows=>{catalogueRows=rows;if(!alteration)drawCategories();}).catch(e=>{if(!alteration)message(e.message);});
    const firstPage=searchProducts();
    await Promise.all([categories,firstPage]);
    // Do not overwrite the cashier's search or mode if they interacted during startup.
    if(alteration||catalogueVersion!==initialVersion+1)return;
    const initial=root.dataset.initialProduct;if(initial&&!busy&&!completed&&!uncertain&&!item){const b=Array.from(productGrid.querySelectorAll('button')).find(x=>x.dataset.productId===initial);if(b)b.click();else{option(products,initial,initial);products.value=initial;await openItem();}}
   }catch(e){message(e.message);}
 }
 function field(label,control,parent=el('item-fields')){const wrap=document.createElement('div');const l=document.createElement('label');l.className='d-block';l.textContent=label;control.className=control.tagName==='SELECT'?'form-select':'form-control';l.append(control);wrap.append(l);parent.append(wrap);return wrap;}
 // Schematic region reference only: never infer a measurement method or convert values.
 const measurementRegions=new Map([
  ['chest','chest'],['bust','chest'],['shoulder','shoulder'],['shoulder width','shoulder'],
  ['sleeve length','sleeve'],['neck','neck'],['neck circumference','neck'],
  ['waist','waist'],['waist circumference','waist'],['length','length'],['garment length','length'],
  ['shirt length','length'],['dishdasha length','length'],['trouser length','trouser'],['inseam','inseam']
 ]);
 function addMeasurementGuide(group,measurement){
  const region=measurementRegions.get(String(measurement.name||'').trim().toLowerCase());
  if(!region)return false;
  const ns='http://www.w3.org/2000/svg',svg=document.createElementNS(ns,'svg');
  svg.setAttribute('viewBox','0 0 80 84');svg.setAttribute('aria-hidden','true');svg.setAttribute('focusable','false');
  svg.classList.add('fresh-measurement-picture');svg.dataset.measurementGuide=region;
  const part=(tag,attrs)=>{const node=document.createElementNS(ns,tag);for(const [k,v] of Object.entries(attrs))node.setAttribute(k,String(v));svg.append(node);};
  const trousers=region==='trouser'||region==='inseam';
  part('path',{d:trousers?'M23 8H57L64 77H43L40 37L37 77H16Z':'M28 9L15 15L3 39L14 45L22 31L20 77H60L58 31L66 45L77 39L65 15L52 9Q40 23 28 9Z',class:'fresh-guide-outline'});
  const locations={chest:[40,33,14,7],shoulder:[27,16,9,5],sleeve:[66,30,6,12],neck:[40,14,9,5],waist:[40,49,14,6],length:[40,65,6,10],trouser:[54,50,6,14],inseam:[44,51,4,14]};
  const [cx,cy,rx,ry]=locations[region];
  part('ellipse',{cx,cy,rx,ry,class:'fresh-guide-region'});
  const hint=document.createElement('div');hint.className='fresh-measurement-visual';
  hint.append(svg);
  const caption=document.createElement('small');caption.className='fresh-guide-caption';caption.textContent=t('Area only','الموضع فقط');hint.append(caption);
  group.prepend(hint);
  return true;
 }
 const materialEdits=new Map();
 function validMaterialQuantity(m,raw){
  const value=Number(raw),scale=10**m.decimalPlaces;
  return String(raw).trim()!==''&&Number.isFinite(value)&&value>=0&&value<=1000000&&Math.abs(value*scale-Math.round(value*scale))<1e-7&&(m.isActive||value===0);
 }
 function materialInputsValid(){
  if(!item||alteration||item.product.type!==2)return true;
  return (item.materials||[]).every(m=>validMaterialQuantity(m,materialEdits.get(m.materialId)??m.quantityPerPiece));
 }
 function renderStandardMaterials(){
  const section=el('item-materials'),content=el('item-materials-content');
  section.hidden=!item||alteration||item.product.type!==2;
  content.replaceChildren();if(section.hidden)return;
  const materials=item.materials||[],qty=Number(el('line-qty')?.value);
  if(!materials.length){const p=document.createElement('p');p.className='small text-secondary mb-1';p.textContent=t('No standard materials configured.','لا توجد مواد قياسية محددة.');content.append(p);return;}
  const wrap=document.createElement('div');wrap.className='table-responsive';
  const table=document.createElement('table');table.className='table table-sm align-middle mb-1';
  const head=table.createTHead().insertRow();
  for(const label of [t('Material','المادة'),t('Per garment','لكل قطعة'),t('Total','الإجمالي'),t('Unit','الوحدة')]){const h=document.createElement('th');h.scope='col';h.textContent=label;head.append(h);}
  const body=table.createTBody();
  for(const m of materials){
   const row=body.insertRow();row.dataset.posMaterial=String(m.materialId);
   const label=row.insertCell();label.textContent=name(m);
   if(!m.isActive){const warning=document.createElement('small');warning.className='d-block text-danger';warning.textContent=t('Inactive — review Product Master','غير نشطة — راجع بيانات المنتج');label.append(warning);}
   const per=row.insertCell();per.dir='ltr';
   const input=document.createElement('input');input.type='number';input.inputMode='decimal';input.className='form-control form-control-sm';input.min='0';input.max='1000000';input.step=String(10**(-m.decimalPlaces));input.required=true;input.dataset.materialPerPiece='';input.setAttribute('aria-label',name(m)+' '+t('required per garment','الكمية المطلوبة لكل قطعة'));input.value=materialEdits.get(m.materialId)??Number(m.quantityPerPiece).toFixed(m.decimalPlaces);per.append(input);
   const total=row.insertCell();total.dataset.materialTotal='';total.dir='ltr';
   const update=()=>{const valid=validMaterialQuantity(m,input.value);input.setCustomValidity(valid?'':!m.isActive&&Number(input.value)>0?t('Inactive material: enter zero or review Product Master.','المادة غير نشطة: أدخل صفراً أو راجع بيانات المنتج.'):t('Enter a valid material quantity.','أدخل كمية مادة صحيحة.'));total.textContent=valid&&Number.isInteger(qty)&&qty>=1&&qty<=20?(Math.round(Number(input.value)*1000)*qty/1000).toFixed(m.decimalPlaces):'—';};
   const changed=()=>{materialEdits.set(m.materialId,input.value);update();sync();};input.oninput=changed;input.onchange=changed;update();
   row.insertCell().textContent=m.unitCode;
  }
  wrap.append(table);content.append(wrap);
  const reset=document.createElement('button');reset.type='button';reset.className='btn btn-sm btn-outline-secondary';reset.textContent=t('Reset to standard','إعادة الكميات القياسية');reset.onclick=()=>{materialEdits.clear();renderStandardMaterials();sync();};content.append(reset);
 }
 function updateLineTotal(){const qty=Number(el('line-qty')?.value),price=Number(alteration?el('alt-line-price')?.value:item?.product.price);el('item-line-total').textContent=item&&price>0&&Number.isInteger(qty)&&qty>=1&&qty<=20?(Math.round(price*1000)*qty/1000).toFixed(3)+' KWD':'—';renderStandardMaterials();}
 function refreshMethodSummary(){
 const methods=Array.from(el('item-fields').querySelectorAll('[data-measurement-method]'));
 const common=el('common-method'),summary=el('method-summary');
 if(common){const values=new Set(methods.filter(m=>m.dataset.commonMethod==='true').map(m=>m.value||'none'));common.value=values.size===1?[...values][0]:'mixed';}
 if(summary)summary.textContent=t('Individual methods','طرق القياس الفردية')+' ('+methods.filter(m=>m.value).length+'/'+methods.length+' '+t('recorded','مسجلة')+')';
 }
 function render(){el('item-fields').replaceChildren();if(!item){updateLineTotal();sync();return;}
 el('item-product-name').textContent=name(item.product);el('item-product-price').textContent=Number(item.product.price).toFixed(3)+' KWD';
 if(alteration){renderAlteration();return;}
 const size=document.createElement('select');size.id='line-size';option(size,'',t('No size','بدون مقاس'));for(const x of item.options.filter(o=>o.type===1))option(size,x.id,name(x));
 size.required=item.product.requireSize===true;size.value=item.sizeId||'';size.onchange=()=>loadItem(size.value,true);const sizeField=field(t('Size','المقاس'),size);sizeField.classList.add('fresh-item-option');sizeField.hidden=(!item.product.requireSize&&size.options.length===1);
 const color=document.createElement('select');color.id='line-colour';option(color,'',t('No colour','بدون لون'));for(const x of item.options.filter(o=>o.type===2))option(color,x.id,name(x));color.required=item.product.requireColour===true;const colourField=field(t('Colour','اللون'),color);colourField.classList.add('fresh-item-option');colourField.hidden=(!item.product.requireColour&&color.options.length===1);
 const q=document.createElement('input');q.type='number';q.inputMode='numeric';q.id='line-qty';q.min=1;q.max=20;q.step=1;q.value=1;q.required=true;q.oninput=()=>{updateLineTotal();sync();};field(item.product.type===1?t('Quantity','الكمية'):t('Quantity (same measurements)','الكمية بنفس القياسات'),q).classList.add('fresh-item-option');
 const numeric=item.fields.filter(m=>m.type===1&&m.methodPolicy!==0);
 const commonFields=numeric.filter(m=>m.methodPolicy===3);
 const methodDetails=document.createElement('details');methodDetails.id='individual-methods';methodDetails.className='fresh-individual-methods';
 const methodSummary=document.createElement('summary');methodSummary.id='method-summary';methodDetails.append(methodSummary);
 const methodGrid=document.createElement('div');methodGrid.className='fresh-method-grid';methodDetails.append(methodGrid);
 if(item.fields.length){const title=document.createElement('h3');title.className='fresh-item-section-title h6 mb-0';title.textContent=t('Measurements & details — pictures show the area only','القياسات والتفاصيل — الصور توضح الموضع فقط');el('item-fields').append(title);}
 if(commonFields.length){
 const common=document.createElement('select');common.id='common-method';
 option(common,'none',t('Not recorded','غير مسجلة'));option(common,'1',t('Body measurement','قياس الجسم'));option(common,'2',t('Flat garment measurement','قياس الثوب مفروداً'));option(common,'mixed',t('Mixed methods','طرق مختلفة'));common.options[3].disabled=true;
 const group=field(t('Common numeric measurement method','طريقة القياسات الرقمية المشتركة'),common);
 group.classList.add('fresh-common-method');
 const hint=document.createElement('small');hint.className='text-secondary d-block';hint.textContent=t('Sets the method only; entered values are not converted.','يحدد الطريقة فقط؛ لا يتم تحويل القيم المدخلة.');group.append(hint);
 common.onchange=()=>{for(const m of commonFields){const control=el('method-'+m.id);if(control)control.value=common.value==='none'?'':common.value;}refreshMethodSummary();};
 }
 for(const m of item.fields){const group=document.createElement('div');group.className='fresh-measurement-field';const notes=m.type===2&&/notes?|instructions|ملاحظات|تعليمات/i.test(m.name+' '+m.nameAr);if(notes)group.classList.add('fresh-item-notes');el('item-fields').append(group);const input=document.createElement(m.type===3?'select':notes?'textarea':'input');if(notes)input.rows=2;input.id='measurement-'+m.id;input.required=m.required;if(m.type===1){input.type='number';input.inputMode='decimal';input.step='0.01';input.min=m.min??0;if(m.max!==null)input.max=m.max;input.value=m.suggested??'';}else if(m.type===3){option(input,'','—');for(const c of m.choices)option(input,c.code,name(c));}else input.maxLength=500;field(name(m)+' '+(m.unit||'')+(m.required?' *':''),input,group);
 if(m.type===1){input.dir='ltr';addMeasurementGuide(group,m);}
 if(m.type===1&&m.methodPolicy!==0){const method=document.createElement('select');method.id='method-'+m.id;method.dataset.measurementMethod=String(m.id);
 option(method,'',t('Not recorded / not applicable','غير مسجلة / لا تنطبق'));
 option(method,'1',t('Body measurement','قياس الجسم'));option(method,'2',t('Flat garment measurement','قياس الثوب مفروداً'));
  method.dataset.commonMethod=String(commonFields.some(f=>f.id===m.id));
 if(m.methodPolicy===1||m.methodPolicy===2){method.value=String(m.methodPolicy);method.disabled=true;}
 else method.required=m.required;
 method.onchange=refreshMethodSummary;
 field(name(m),method,methodGrid).classList.add('fresh-field-method');}
 }if(numeric.length)el('item-fields').append(methodDetails);refreshMethodSummary();updateLineTotal();sync();}
 function renderAlteration(){
  const s=item.service;
  const number=(id,min,max,step,required=true)=>{const n=document.createElement('input');n.id=id;n.type='number';n.inputMode=step===1?'numeric':'decimal';n.min=min;n.max=max;n.step=step;n.required=required;n.dir='ltr';return n;};
  const qty=number('line-qty',1,20,1);qty.value=1;field(t('Quantity (same details)','الكمية بنفس التفاصيل'),qty);
  const price=number('alt-line-price',s.price,9999999.999,0.001);
  if(s.priceType===1){price.value=Number(s.price).toFixed(3);price.readOnly=true;}else price.placeholder=Number(s.price).toFixed(3);
  field(s.priceType===2?t('Inspected final price (KWD)','السعر النهائي بعد الفحص (د.ك)'):t('Price (KWD)','السعر (د.ك)'),price);
  const garment=document.createElement('input');garment.id='alt-garment';garment.maxLength=150;field(t('Garment description (optional)','وصف الثوب (اختياري)'),garment);
  const instructions=document.createElement('textarea');instructions.id='alt-instructions';instructions.rows=2;instructions.maxLength=500;field(t('Alteration instructions','تعليمات التعديل'),instructions).classList.add('fresh-item-notes');
  for(const [index,m] of s.measurements.entries()){
   const group=document.createElement('div');group.className='fresh-measurement-field';group.dataset.altMeasurement=String(index);
   const title=document.createElement('strong');title.textContent=name(m)+' ('+m.unit+')';group.append(title);
   const current=number('alt-current-'+index,0.01,9999999.99,0.01,m.isRequired),target=number('alt-target-'+index,0.01,9999999.99,0.01,m.isRequired);
   field(t('Current','الحالي'),current,group);field(t('Required','المطلوب'),target,group);addMeasurementGuide(group,m);el('item-fields').append(group);
  }
  updateLineTotal();sync();
 }
 function alterationPairsValid(){return !alteration||!item||item.service.measurements.every((m,i)=>Boolean(el('alt-current-'+i).value)===Boolean(el('alt-target-'+i).value));}
 const itemDialog=el('item-dialog'),tailorSelect=el('manual-tailor');
 const manualField=el('manual-tailor-field');manualField.hidden=autoTailor||!canAssign;tailorSelect.disabled=true;
 tailorSelect.onchange=()=>{manualChoice=Number(tailorSelect.value)||null;queueItemSchedule();};
 let itemEstimate=null,itemEstimateSignature=null,itemScheduleTimer=null,itemScheduleAbort=null,itemScheduleVersion=0,itemPendingSignature=null,itemEstimateAt=0;
 function cancelItemSchedule(){clearTimeout(itemScheduleTimer);itemScheduleAbort?.abort();itemScheduleVersion++;itemEstimate=null;itemEstimateSignature=null;itemPendingSignature=null;itemEstimateAt=0;manualReady=false;tailorSelect.disabled=true;}
 function queueItemSchedule(){
  const status=el('item-schedule');
  const invalidate=()=>{cancelItemSchedule();status.textContent='—';sync();};
  if(!itemDialog.open||itemLoading||!item){invalidate();return;}
  const readyMade=item.product.type===1;manualField.hidden=readyMade||autoTailor||!canAssign;
  if(!readyMade&&!autoTailor&&!canAssign){invalidate();status.textContent=t('Ask the administrator to grant Assign Tailor permission.','اطلب من المسؤول صلاحية تعيين الخياط.');return;}
  if(!customer.value){invalidate();status.textContent=t('Select a customer to calculate delivery.','اختر العميل لحساب التسليم.');return;}
  const fields=Array.from(el('item-form').querySelectorAll('#item-fields input,#item-fields select,#item-fields textarea'));
  const invalid=fields.find(c=>!c.checkValidity());
  for(const field of fields){
   const incorrect=field.willValidate&&(field.validity.badInput||!!field.value)&&!field.validity.valid;
   field.classList.toggle('fresh-field-invalid',incorrect);
   if(incorrect)field.setAttribute('aria-invalid','true');else field.removeAttribute('aria-invalid');
  }
  const missingMethod=item.fields.find(m=>m.type===1&&m.methodPolicy===3&&el('measurement-'+m.id).value.trim()&&!el('method-'+m.id)?.value);
  if(!alterationPairsValid()){invalidate();status.textContent=t('Enter both measurement values, or leave an optional pair blank.','أدخل قيمتي القياس أو اترك القياس الاختياري فارغاً.');return;}
  if(invalid||missingMethod){
   invalidate();const label=invalid?.closest('label')?.firstChild?.textContent?.trim()||name(missingMethod||item.product);
   status.textContent=invalid?t('Check required field: ','تحقق من الحقل المطلوب: ')+label:t('Select measurement method: ','اختر طريقة القياس: ')+label;return;
  }
  if(editingLine<0&&cart.length>=20){invalidate();status.textContent=t('Cart limit reached: remove an item first (maximum 20 lines).','بلغت السلة الحد الأقصى: أزل بنداً أولاً (٢٠ بنداً).');return;}
  const draft=[...cart];if(editingLine<0)draft.push(readItemLine());else draft[editingLine]=readItemLine();
  const index=editingLine<0?draft.length-1:editingLine,form=scheduleForm(draft),signature=JSON.stringify(Array.from(form.entries()));
  if(form.get('mixed')==='true'||!autoTailor&&!readyMade)form.set('optionsLine',String(index));
  const requestSignature=JSON.stringify(Array.from(form.entries()));
  // Duplicate browser input/change events must not cancel or repeat an
  // identical request. Keep all actual measurement/stock/price changes fresh.
  if(itemPendingSignature===requestSignature)return;
  if(itemEstimate&&itemEstimateSignature===signature&&Date.now()-itemEstimateAt<1000){sync();return;}
  invalidate();
  const version=itemScheduleVersion;itemPendingSignature=requestSignature;
  status.textContent=t('Calculating delivery…','جار حساب التسليم…');
  itemScheduleTimer=setTimeout(async()=>{
   const controller=new AbortController();itemScheduleAbort=controller;let timedOut=false;const timeout=setTimeout(()=>{timedOut=true;controller.abort();},30000);
   try{
    const response=await fetch(bookingForm.action,{method:'POST',body:form,credentials:'same-origin',signal:controller.signal});
    if(version!==itemScheduleVersion||!itemDialog.open)return;
    if(!response.ok){const detail=await response.text();if(version===itemScheduleVersion)status.textContent=response.headers.get('content-type')?.includes('text/plain')?detail:t('Delivery estimate unavailable.','موعد التسليم غير متاح.');return;}
    const data=await response.json();if(version!==itemScheduleVersion||!itemDialog.open)return;
    const line=data.lineDates?.find(x=>x.lineIndex===index);
    if(data.id!==0||data.quote||!line||data.lineDates.length!==draft.length)throw Error('Invalid estimate');
    if(data.automaticTailorAssignment!==autoTailor){status.textContent=t('Tailor assignment setting changed. Reload POS.','تغير إعداد تعيين الخياط. أعد تحميل نقطة البيع.');return;}
    if(!autoTailor&&!readyMade){
     const candidates=(data.tailorCandidates||[]).filter(x=>x.lineIndex===index);
     tailorSelect.replaceChildren();option(tailorSelect,'',t('Choose tailor','اختر الخياط'));
     for(const c of candidates)option(tailorSelect,c.tailorId,(ar?(c.tailorNameAr||c.tailorName):c.tailorName)+' · '+dateText(c.firstWorkDate)+' · '+c.availableMinutes+' '+t('min free','دقيقة متاحة')+' · '+t('Delivery: ','التسليم: ')+dateText(c.deliveryDate));
     tailorSelect.value=manualChoice?String(manualChoice):'';
     tailorSelect.disabled=candidates.length===0;
     if(!candidates.length){manualChoice=null;status.textContent=t('No qualified tailor available. Ask the administrator to check skills and working calendar.','لا يوجد خياط مؤهل متاح. اطلب من المسؤول مراجعة المهارات وتقويم العمل.');return;}
     const selected=candidates.find(c=>c.tailorId===manualChoice);
     if(!selected||line.tailorId!==manualChoice){manualChoice=null;tailorSelect.value='';status.textContent=t('Select a qualified tailor to confirm the estimate.','اختر خياطاً مؤهلاً لتأكيد الموعد التقديري.');return;}
     manualReady=true;
    }
    if(readyMade)manualReady=true;
    itemEstimate=data;itemEstimateSignature=signature;itemEstimateAt=Date.now();sync();
    status.textContent=(line.tailorId?(autoTailor?t('Suggested tailor: ','الخياط المقترح: '):t('Selected tailor: ','الخياط المحدد: '))+(ar?(line.tailorNameAr||line.tailorName):line.tailorName)+'\n':'')+t('Estimated delivery: ','التسليم التقديري: ')+dateText(line.deliveryDate);
   }catch(e){if((timedOut||!controller.signal.aborted)&&version===itemScheduleVersion)status.textContent=timedOut?t('Delivery estimate timed out; retry by changing a field.','انتهت مهلة حساب الموعد؛ أعد المحاولة.'):t('Delivery estimate unavailable; retry by changing a field.','تعذر حساب الموعد؛ أعد المحاولة.');}finally{clearTimeout(timeout);if(version===itemScheduleVersion){itemPendingSignature=null;itemScheduleAbort=null;}}
  },300);
 }
 function clearItem(){materialEdits.clear();cancelItemSchedule();manualChoice=null;tailorSelect.replaceChildren();option(tailorSelect,'',t('Choose tailor','اختر الخياط'));el('item-schedule').textContent='—';editingLine=-1;delete el('add-line').dataset.acceptPrice;el('add-line').textContent=t('Add to cart','إضافة للسلة');++loadVersion;itemLoading=false;item=null;products.value='';for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed','false');render();}
 function closeItem(){if(itemDialog.open)itemDialog.close();clearItem();}
 el('close-item').onclick=closeItem;el('cancel-item').onclick=closeItem;
 itemDialog.addEventListener('cancel',e=>{e.preventDefault();closeItem();});
 async function openItem(){if(!products.value||busy||completed||uncertain)return;if(!channel.value){clearItem();customerStatus.textContent=t('Select the sales channel first.','اختر قناة البيع أولاً.');channel.focus();return;}if(!customer.value){clearItem();customerStatus.textContent=t('Please select a customer first.','يرجى اختيار العميل أولاً.');searchInput.focus();return;}if(cart.length>=20){clearItem();message(t('Cart limit reached: remove an item first (maximum 20 lines).','بلغت السلة الحد الأقصى: أزل بنداً أولاً (٢٠ بنداً).'));return;}el('item-product-name').textContent=products.selectedOptions[0]?.textContent||'';el('item-product-price').textContent='';el('item-error').textContent='';if(!itemDialog.open)itemDialog.showModal();await loadItem('',false,true);}
 async function loadItem(size,keep=false,initial=false){
 if(itemLoading)return;
 const version=++loadVersion,id=products.value,previous=keep?item:null;
 const values=new Map(),methodsOpen=Boolean(previous&&el('individual-methods')?.open);
 if(previous){for(const m of previous.fields){const input=el('measurement-'+m.id);if(input&&(input.value!==String(m.suggested??'')||input.dataset.edited==='true'))values.set(input.id,input.value);const method=el('method-'+m.id);if(method&&!method.disabled)values.set(method.id,method.value);}for(const key of ['line-qty','line-colour']){const control=el(key);if(control)values.set(key,control.value);}}
 // Keep the current form intact until the replacement has loaded successfully.
 if(!previous){materialEdits.clear();item=null;render();}
 const controls=Array.from(el('item-form').querySelectorAll('#item-fields input,#item-fields select,#item-fields textarea,#item-materials input,#item-materials button')).filter(x=>!x.disabled);
 for(const control of controls)control.disabled=true;
 cancelItemSchedule();el('item-schedule').textContent='—';itemLoading=true;sync();el('item-error').textContent='';el('item-loading').textContent=t('Loading product…','جار تحميل المنتج…');
 try{
  if(!id)return;const args={id};if(size)args.sizeId=size;if(initial)args.autoSize=true;
  let next;
  if(alteration){let data=recentAlterations();if(!data){data=await get(root.dataset.alterations,{includePolicy:true});if(version!==loadVersion||!itemDialog.open)return;alterationCatalogue={at:Date.now(),data};}if(data.automatic!==autoTailor||autoTailor===null)throw Error(t('Assignment settings changed. Reload POS.','تغيرت إعدادات الإسناد. أعد تحميل نقطة البيع.'));const s=data.services.find(x=>String(x.id)===id);if(!s||s.priceType===2&&!approveAltPrice)throw Error(t('Service or price permission unavailable. Review Alteration Master.','الخدمة أو صلاحية السعر غير متاحة.'));next={product:{...s,type:3},service:s,options:[],fields:[]};}
  else next=initial&&!keep&&!size?await initialProductDetails(args):await get(root.dataset.item,args);if(version!==loadVersion||!itemDialog.open)return;


  item=next;render();
  if(!alteration&&initial&&el('line-colour').options.length===2)el('line-colour').selectedIndex=1;
  for(const [key,value] of values){const control=el(key);if(control){control.value=value;if(key.startsWith('measurement-'))control.dataset.edited='true';}}
  if(methodsOpen&&el('individual-methods'))el('individual-methods').open=true;
  refreshMethodSummary();updateLineTotal();
  if(initial){const first=Array.from(el('item-fields').querySelectorAll('input,select,textarea')).find(c=>c.required&&!c.disabled&&!c.value&&!c.closest('[hidden]')&&!c.closest('details:not([open])'));(first||el('line-qty'))?.focus({preventScroll:true});}
 }catch(e){if(version===loadVersion){
   if(previous){const control=el('line-size');if(control)control.value=previous.sizeId||'';message(t('Size could not be changed. Previous size and entered details are preserved. Try again.','تعذر تغيير المقاس. تم الاحتفاظ بالمقاس السابق والبيانات المدخلة. أعد المحاولة.'));}
   else message(e.message);
 }}finally{if(version===loadVersion){for(const control of controls)control.disabled=false;itemLoading=false;el('item-loading').textContent='';sync();queueItemSchedule();}}
 }
 function showChangedPrice(line){el('item-error').textContent=t('Price changed from ','تغير السعر من ')+Number(line.quotedPrice).toFixed(3)+' → '+Number(item.product.price).toFixed(3)+' KWD.';el('add-line').textContent=t('Accept price & update','قبول السعر والتحديث');el('add-line').dataset.acceptPrice=String(item.product.price);}
 async function editLine(index){
  if(busy||completed||uncertain||itemLoading)return;
  const line=cart[index];if(!line)return;
  const target=Boolean(line.serviceId);
  if(target!==alteration)await switchMode(target);
  if(target!==alteration||busy||completed||uncertain||itemDialog.open||cart[index]!==line)return;
  if(target&&autoTailor===null){message(t('Alteration settings unavailable. Retry the service catalogue.','إعدادات التعديل غير متاحة. أعد تحميل الخدمات.'));return;}
  clearItem();
  const id=line.serviceId??line.productId;
  if(!Array.from(products.options).some(o=>o.value===String(id)))option(products,id,line.label);
  products.value=String(id);
  el('item-product-name').textContent=line.label;el('item-error').textContent='';
  itemDialog.showModal();await loadItem(line.sizeId||'');
  if(!itemDialog.open)return;if(!item||item.product.id!==id){el('item-error').textContent=t('Could not reopen item. Cancel and try again.','تعذر فتح البند. ألغ وأعد المحاولة.');return;}
  editingLine=index;if(!autoTailor&&line.tailorId){manualChoice=line.tailorId;option(tailorSelect,manualChoice,t('Current tailor','الخياط الحالي'));tailorSelect.value=String(manualChoice);}el('add-line').textContent=t('Update item','تحديث البند');
  if(alteration){
   if(line.version!==item.service.version){closeItem();message(t('Service configuration changed. Remove and add the item again to review its measurements and price.','تغيرت إعدادات الخدمة. أزل البند وأضفه من جديد.'));return;}
   el('line-qty').value=String(line.quantity);el('alt-line-price').value=Number(line.quotedPrice).toFixed(3);
   el('alt-garment').value=line.garment||'';el('alt-instructions').value=line.instructions||'';
   for(const m of line.measurements){el('alt-current-'+m.index).value=m.current??'';el('alt-target-'+m.index).value=m.target??'';}
   updateLineTotal();sync();queueItemSchedule();return;
  }
  if(line.materials){
   const mapped=new Set((item.materials||[]).map(m=>m.materialId));
   if(line.materials.length!==mapped.size||line.materials.some(m=>!mapped.has(m.materialId))){closeItem();message(t('Material mapping changed. Remove and add the item again.','تغيرت المواد القياسية. أزل البند وأضفه من جديد.'));return;}
   for(const m of line.materials)materialEdits.set(m.materialId,String(m.quantityPerPiece));
  }
  if(Number(line.quotedPrice)!==Number(item.product.price))showChangedPrice(line);
  el('line-qty').value=String(line.quantity);el('line-colour').value=line.colourId||'';
  const saved=new Map(line.measurements.map(m=>[m.id,m]));
  for(const m of item.fields){const v=saved.get(m.id);const control=el('measurement-'+m.id);control.value=v?.value??'';control.dataset.edited='true';const method=el('method-'+m.id);if(method&&!method.disabled)method.value=v?.method??'';}


  refreshMethodSummary();updateLineTotal();sync();queueItemSchedule();
 }
 products.onchange=openItem;
 const lastTypedValue=new WeakMap();
  el('item-fields').addEventListener('input',e=>{if(e.target.matches('input,textarea'))lastTypedValue.set(e.target,e.target.value);if(e.target.id?.startsWith('measurement-'))e.target.dataset.edited='true';if(alteration)updateLineTotal();queueItemSchedule();});
 // Alteration inputs already schedule on input. A delayed change on blur can
 // otherwise disable Add to cart between pointer-down and the submit click.
 el('item-fields').addEventListener('change',e=>{if(!alteration&&(!lastTypedValue.has(e.target)||lastTypedValue.get(e.target)!==e.target.value))queueItemSchedule();});
 el('item-form').onsubmit=e=>{e.preventDefault();if(!item||busy||completed||uncertain||itemLoading||!materialInputsValid()||(!autoTailor&&!manualReady)||((alteration||item.product.type===1)&&!itemEstimate))return;if(editingLine<0&&cart.length>=20){message(t('Maximum 20 lines.','الحد ٢٠ بنداً'));return;}
 const qty=Number(el('line-qty').value);
 if(!Number.isInteger(qty)||qty<1||qty>20){message(t('Enter a quantity from 1 to 20.','أدخل كمية من ١ إلى ٢٠'));return;}
 if(item.fields.some(m=>m.type===1&&m.methodPolicy===3&&el('measurement-'+m.id).value.trim()&&!el('method-'+m.id)?.value)){message(t('Select measurement method','اختر طريقة القياس'));return;}
 if(!alteration&&editingLine>=0&&Number(cart[editingLine].quotedPrice)!==Number(item.product.price)&&el('add-line').dataset.acceptPrice!==String(item.product.price)){showChangedPrice(cart[editingLine]);return;}
 const line=readItemLine(),added=editingLine<0;if(added)cart.push(line);else cart[editingLine]=line;
 const estimate=itemEstimateSignature===JSON.stringify(Array.from(scheduleForm(cart).entries()))?itemEstimate:null;
 closeItem();invalidateQuote(estimate,true);
 drawCart(added);};
 function readItemLine(){
 if(alteration){
  const s=item.service,measurements=s.measurements.map((m,index)=>({index,current:el('alt-current-'+index).value===''?null:Number(el('alt-current-'+index).value),target:el('alt-target-'+index).value===''?null:Number(el('alt-target-'+index).value)}));
  return {serviceId:s.id,version:s.version,quantity:Number(el('line-qty').value),quotedPrice:Number(el('alt-line-price').value),garment:el('alt-garment').value,instructions:el('alt-instructions').value,measurements,label:name(s),...(!autoTailor&&manualChoice?{tailorId:manualChoice}:{})};
 }
 const measurements=item.fields.map(m=>{const value=el('measurement-'+m.id).value.trim(),method=m.type===1?el('method-'+m.id)?.value:'';
 return {id:m.id,value,...(method?{method:Number(method)}:{})};}).filter(m=>m.value);
 const line={productId:item.product.id,quantity:Number(el('line-qty').value),sizeId:Number(el('line-size').value)||null,colourId:Number(el('line-colour').value)||null,quotedPrice:item.product.price,measurements,label:name(item.product),displaySize:el('line-size').value?el('line-size').selectedOptions[0]?.textContent:'',displayColour:el('line-colour').value?el('line-colour').selectedOptions[0]?.textContent:''};
 setLineMaterials(line,item);
 if(item.product.type!==1&&!autoTailor&&manualChoice)line.tailorId=manualChoice;
 return line;
 }
 const bookingForm=el('book-form');

 // Import is a draft only: the existing booking endpoint still validates every line and payment.
 const pdfButton=el('import-website-pdf'),pdfFile=el('website-pdf-file'),pdfDialog=el('pdf-import-dialog');
 const pdfStatus=el('pdf-import-status'),pdfClose=el('pdf-import-close'),pdfSpinner=el('pdf-import-spinner'),pdfTitle=el('pdf-import-title');
 pdfClose.onclick=()=>pdfDialog.close();
 pdfDialog.addEventListener('cancel',e=>{if(pdfClose.hidden)e.preventDefault();});
 function pdfProgress(status){
  pdfTitle.textContent=t('Processing PDF','معالجة الفاتورة');pdfStatus.textContent=status;
  pdfSpinner.hidden=false;pdfSpinner.classList.remove('d-none');pdfClose.hidden=true;
  if(!pdfDialog.open)pdfDialog.showModal();
 }
 function pdfError(status){
  pdfTitle.textContent=t('Could not import PDF','تعذر استيراد الفاتورة');pdfStatus.textContent=status;
  pdfSpinner.hidden=true;pdfSpinner.classList.add('d-none');pdfClose.hidden=false;pdfClose.focus();
 }
 function pdfFailure(code){
  const messages={
   file:t('Select a PDF smaller than 12 MB.','اختر ملف PDF أصغر من 12 ميغابايت.'),
   reference:t('Website invoice number was not found.','لم يتم العثور على رقم الفاتورة.'),
   sections:t('Invoice layout could not be recognized. Use the original website invoice.','تعذر التعرف على تنسيق الفاتورة. استخدم فاتورة الموقع الأصلية.'),
   customer:t('Customer name or mobile could not be read.','تعذر قراءة اسم العميل أو الهاتف.'),
   address:t('Shipping address could not be read.','تعذر قراءة عنوان الشحن.'),
   country:t('This PDF address format is not supported yet.','تنسيق عنوان هذه الفاتورة غير مدعوم بعد.'),
   items:t('Product names or sizes could not be read.','تعذر قراءة أسماء المنتجات أو المقاسات.'),
   price:t('Product quantity or price could not be read.','تعذر قراءة كمية المنتج أو السعر.'),
   measurements:t('Product measurements could not be read.','تعذر قراءة قياسات المنتج.'),
   totals:t('Invoice totals do not match.','إجماليات الفاتورة غير متطابقة.')
  };
  return messages[code]||t('Unable to read the PDF. Use the original website invoice and try again.','تعذر قراءة الفاتورة. استخدم فاتورة الموقع الأصلية وأعد المحاولة.');
 }
 const pdfKey=value=>String(value??'').normalize('NFKC').toLowerCase().replace(/ی/g,'ي').replace(/[\s\u0640\u064b-\u065f\u0670\u200e\u200f]/g,'');
 const pdfMatch=(row,value)=>[row.name,row.nameAr].some(v=>v&&pdfKey(v)===pdfKey(value));
 async function choosePdfMatch(title,source,choices,label){
  const events=new AbortController();
  const form=document.createElement('form');
  const select=document.createElement('select');
  select.className='form-select mb-2';select.required=true;select.setAttribute('aria-label',title);
  option(select,'',title);
  choices.forEach((choice,index)=>option(select,String(index),label(choice)));
  const confirm=document.createElement('button');
  confirm.className='btn btn-primary w-100 mb-2';confirm.textContent=t('Confirm selection','تأكيد الاختيار');
  form.append(select,confirm);
  pdfTitle.textContent=title;pdfStatus.textContent=source;
  pdfSpinner.hidden=true;pdfSpinner.classList.add('d-none');pdfClose.hidden=false;
  pdfClose.before(form);select.focus();
  try{
   return await new Promise((resolve,reject)=>{
    pdfDialog.addEventListener('close',()=>reject(new DOMException('Import cancelled','AbortError')),{once:true,signal:events.signal});
    form.onsubmit=e=>{e.preventDefault();resolve(choices[Number(select.value)]);};
   });
  }finally{events.abort();form.remove();}
 }
 const pdfDigits=v=>String(v??'').replace(/\D/g,'');
 pdfButton.onclick=()=>{if(channel.value==='3'&&!customerLocked()&&!cart.length){pdfFile.value='';pdfFile.click();}};
 function applyWebsitePdf(draft){
  fulfillment.value='2';deliveryFields();
  bookingForm.elements.websiteRef.value=draft.invoice.reference;
  for(const input of el('delivery-address').querySelectorAll('input'))input.value=draft.invoice[input.name]??'';
  bookingForm.elements.notes.value=draft.notes;
  el('saved-address-hint').hidden=true;refreshAddressSummary();showDeliveryDetails(false);
  cart=draft.lines;invalidateQuote(null,true);drawCart(true);
  message(t('PDF filled. Review measurements, prices, delivery charges and payment before booking.','تم تعبئة الفاتورة. راجع القياسات والأسعار ورسوم التوصيل والدفع قبل الحفظ.')+'\n'+draft.warnings.join('\n'));
 }
 async function prepareWebsitePdf(invoice){
  // Match exact normalized names across all catalogue pages before asking the user.
  const catalogue=[];let before=null;
  for(let page=0;page<20;page++){
   const args={search:'',mode:'products'};if(before)args.before=before;
   const rows=await get(root.dataset.products,args);catalogue.push(...rows);
   if(rows.length<36)break;
   before=rows.at(-1)?.id;if(page===19)throw Error(t('Catalogue too large for automatic matching.','الكتالوج كبير جداً للمطابقة التلقائية.'));
  }
  const warnings=[],notes=[invoice.notes,invoice.apartment?t('Apartment: ','الشقة: ')+invoice.apartment:'',invoice.email?t('Website email: ','البريد الإلكتروني: ')+invoice.email:''].filter(Boolean);
  const lines=[];
  for(const source of invoice.items){
   const matches=catalogue.filter(p=>pdfMatch(p,source.name));
   if(!catalogue.length)throw Error(t('No active products in the catalogue.','لا توجد منتجات نشطة في الكتالوج.'));
   const product=matches.length===1?matches[0]:await choosePdfMatch(
    t('Select catalogue product','اختر المنتج من الكتالوج'),
    source.name+' / '+source.size+' / '+source.price+' KWD',
    matches.length?matches:catalogue,p=>name(p)+' / '+p.code+' / '+p.price+' KWD');
   pdfProgress(t('Matching products and measurements…','جار مطابقة المنتجات والقياسات…'));
   let details=await get(root.dataset.item,{id:product.id});
   const sizes=details.options.filter(o=>o.type===1&&pdfMatch(o,source.size));
   if(source.size&&sizes.length!==1)throw Error(t('Size not matched: ','لم تتم مطابقة المقاس: ')+source.name+' / '+source.size);
   if(sizes.length)details=await get(root.dataset.item,{id:product.id,sizeId:sizes[0].id});
   const colours=source.colour?details.options.filter(o=>o.type===2&&pdfMatch(o,source.colour)):[];
   if(source.colour&&colours.length!==1){warnings.push(t('Review colour: ','راجع اللون: ')+source.name);notes.push(source.name+' — '+source.colour);}
   const measurements=[];
   for(const entry of source.measurements){
    const fields=details.fields.filter(m=>m.type===1&&pdfMatch(m,entry.name));
    if(fields.length!==1){
     const review=source.name+' / '+entry.name+': '+entry.value+' '+entry.unit;
     warnings.push(t('Review unmatched measurement: ','راجع القياس غير المطابق: ')+review);
     notes.push(review);
     continue;
    }
    const m=fields[0];
    const cm=u=>['cm','سم','سنتيمتر'].includes(pdfKey(u));
    if(!(pdfKey(m.unit)===pdfKey(entry.unit)||cm(m.unit)&&cm(entry.unit)))throw Error(t('Review measurement unit: ','راجع وحدة القياس: ')+entry.name);
    if(measurements.some(v=>v.id===m.id))throw Error(t('Duplicate measurement in PDF.','قياس مكرر في الفاتورة.'));
    measurements.push({id:m.id,value:entry.value});
    if(m.methodPolicy!==0)warnings.push(t('Confirm measurement method: ','أكد طريقة القياس: ')+source.name+' / '+entry.name);
   }
   if(source.notes){
    const noteFields=details.fields.filter(m=>m.type===2&&/notes?|ملاحظ/.test(m.name.toLowerCase()+' '+m.nameAr));
    if(noteFields.length===1)measurements.push({id:noteFields[0].id,value:source.notes});
    else notes.push(source.name+' — '+source.notes);
   }
   if(details.fields.some(m=>m.required&&!measurements.some(v=>v.id===m.id)))warnings.push(t('Complete required details: ','أكمل التفاصيل المطلوبة: ')+source.name);
   if(Number(product.price)!==Number(source.price))warnings.push(t('Confirm changed price: ','أكد السعر المتغير: ')+source.name);
   const line={productId:product.id,quantity:source.quantity,sizeId:sizes[0]?.id??null,colourId:colours.length===1?colours[0].id:null,quotedPrice:source.price,measurements,label:name(product),displaySize:source.size,displayColour:source.colour??''};
   // PDF details already include the BOM. Keep the displayed defaults identical
   // to the explicit planned quantities submitted for the imported line.
   if(details.product.type===2){
    line.materials=(details.materials||[]).map(m=>({materialId:m.materialId,quantityPerPiece:m.quantityPerPiece}));
    line.materialDisplay=(details.materials||[]).map(m=>({materialId:m.materialId,name:name(m),unitCode:m.unitCode,decimalPlaces:m.decimalPlaces}));
   }
   lines.push(line);
  }
  if(!autoTailor)warnings.push(t('Select tailor on each item.','اختر الخياط لكل بند.'));
  warnings.push(t('Website total: ','إجمالي الموقع: ')+Number(invoice.total).toFixed(3)+' KWD');
  warnings.push(t('Payment is not imported; verify separately.','لا يتم تسجيل الدفع من الفاتورة؛ تحقق منه بشكل مستقل.'));
  const orderNotes=notes.join('\n');
  if(orderNotes.length>500||lines.some(l=>l.measurements.some(m=>m.value.length>500)))throw Error(t('PDF notes exceed the existing field limit. Review manually.','ملاحظات الفاتورة تتجاوز الحد المتاح. راجعها يدوياً.'));
  return {invoice,lines,notes:orderNotes,warnings:[...new Set(warnings)]};
 }
 pdfFile.onchange=async()=>{
  const file=pdfFile.files?.[0];if(!file||channel.value!=='3'||customerLocked()||cart.length)return;
  pendingPdf=null;busy=true;sync();pdfProgress(t('Reading website invoice…','جار قراءة فاتورة الموقع…'));
  let draft,matched;
  try{
   if(file.size>12000000)throw Error(t('PDF must be smaller than 12 MB.','يجب أن يكون الملف أقل من 12 ميغابايت.'));
   const form=new FormData();form.set('pdf',file);form.set('__RequestVerificationToken',bookingForm.elements.__RequestVerificationToken.value);
   const response=await fetch(root.dataset.importPdf,{method:'POST',body:form,credentials:'same-origin'});
   if(response.status===403||response.status===401||response.redirected)throw Error(t('Sign in again or check your POS permission.','سجل الدخول مجدداً أو تحقق من صلاحية نقطة البيع.'));
   if(response.status===413)throw Error(pdfFailure('file'));
   if(!response.headers.get('content-type')?.includes('application/json'))throw Error(pdfFailure('format'));
   const invoice=await response.json();
   if(!response.ok)throw Error(pdfFailure(invoice.error));
   pdfProgress(t('Matching products and measurements…','جار مطابقة المنتجات والقياسات…'));
   draft=await prepareWebsitePdf(invoice);
   pdfProgress(t('Finding customer…','جار البحث عن العميل…'));
   const rows=await get(root.dataset.customers,{search:invoice.mobile,channel:3});
   const phone=pdfDigits(invoice.mobile),full=phone.length===8?'965'+phone:phone.replace(/^00/,'');
   const matches=rows.filter(r=>r.countryCode===invoice.countryCode&&pdfDigits(r.mobile).replace(/^00/,'')===full);
   if(matches.length>1)throw Error(t('Multiple matching customers. Select manually.','يوجد أكثر من عميل مطابق. اختر يدوياً.'));
   matched=matches[0];
  }catch(e){if(e.name!=='AbortError'){pdfError(e.message);message(e.message);}return;}
  finally{busy=false;pdfFile.value='';sync();}
  pdfDialog.close();
  if(channel.value!=='3'||cart.length)return;
  if(matched){if(selectCustomer(matched))applyWebsitePdf(draft);return;}
  pendingPdf=draft;el('new-pos-customer').click();
  if(!customerDialog.open){pendingPdf=null;message(t('Select or create the customer first.','اختر العميل أو أنشئه أولاً.'));return;}
  customerForm.reset();
  const inv=draft.invoice;
  customerForm.querySelector('#CountryCode').value=inv.countryCode;
  customerForm.querySelector('#CountryCode').dispatchEvent(new Event('change'));
  for(const [key,value] of Object.entries({Name:inv.customerName,NameAr:/[\u0600-\u06ff]/.test(inv.customerName)?inv.customerName:'',Mobile:inv.mobile,Area:inv.area,Block:inv.block,Street:inv.street,House:inv.house,Apartment:inv.apartment,AddressNotes:inv.notes}))
   {const input=customerForm.querySelector('#'+key);if(input&&value)input.value=value;}
  // Reveal imported optional data and address for review before the user saves.
  customerForm.querySelector('#CountryCode').dispatchEvent(new Event('change'));
  el('pos-customer-error').textContent=t('Review customer details and select Save & select to fill the cart.','راجع بيانات العميل ثم احفظ واختر لتعبئة السلة.');
 };

 function payloadForm(lines=cart){const form=new FormData(bookingForm);form.set('channel',channel.value);form.set('fulfillment',fulfillment.value);form.set('customerId',customer.value);form.set('walkIn',String(isWalkIn()));if(!isWalkIn()){form.delete('walkInName');form.delete('walkInMobile');}const hasAlt=lines.some(line=>line.serviceId),hasProduct=lines.some(line=>line.productId),mixed=hasAlt&&hasProduct;form.set('alteration',String(hasAlt&&!mixed));form.set('mixed',String(mixed));form.set('payload',JSON.stringify(lines.map(({label,displaySize,displayColour,materialDisplay,...line})=>{const isAlt=Boolean(line.serviceId);let body=line;if(isAlt){const {quotedPrice,...service}=line;body={...service,price:quotedPrice};}return mixed?{kind:isAlt?'alteration':'product',line:body}:body;})));return form;}
 // Schedule-only estimates depend on garments, measurements and capacity, not planned materials.
 // The full quote and final booking continue to carry and validate the complete material payload.
 function scheduleForm(lines=cart){const source=payloadForm(lines.map(({materials,...line})=>line)),form=new FormData();for(const key of ['__RequestVerificationToken','requestKey','channel','fulfillment','customerId','payload','alteration','mixed','walkIn','walkInName','walkInMobile'])if(source.has(key))form.set(key,source.get(key));form.set('preview','true');form.set('scheduleOnly','true');return form;}
 const checkoutMethod=el('checkout-method'),checkoutAmount=el('checkout-amount'),checkoutTendered=el('checkout-tendered'),checkoutReference=el('checkout-reference');
 const methodButtons=el('checkout-method-buttons');
 for(const choice of checkoutMethod.options){
  if(!choice.value)continue;
  const button=document.createElement('button');button.type='button';button.className='btn btn-outline-primary';button.dataset.method=choice.value;button.textContent=choice.textContent;button.setAttribute('aria-pressed','false');
  button.onclick=()=>{if(busy||completed||uncertain)return;if(checkoutMethod.value===choice.value){if(choice.value==='1'&&registerState!=='open')checkRegister();return;}checkoutMethod.value=choice.value;checkoutMethod.onchange();if(choice.value!=='0'&&choice.value!=='1')checkoutReference.focus();};
  methodButtons.append(button);
 }
 checkoutMethod.closest('label').hidden=true;
 const split=el('checkout-split'),secondMethod=el('second-method'),secondAmount=el('second-amount'),secondTendered=el('second-tendered'),secondReference=el('second-reference');
 const splitActive=()=>!!split?.checked&&!!checkoutMethod.value&&checkoutMethod.value!=='0';
 const fils=value=>Math.round(Number(value)*1000),money=n=>(n/1000).toFixed(3)+' KWD';
 const registerDialog=el('checkout-register-dialog'),registerForm=el('checkout-register-form'),registerRetry=el('checkout-register-retry');
 const registerCash=el('checkout-opening-cash'),registerError=el('checkout-register-error'),registerOk=el('checkout-register-ok'),registerBack=el('checkout-register-back');
 let registerState='unknown',registerChecking=false,registerSaving=false;
 const usesCash=()=>checkoutMethod.value==='1'||(splitActive()&&secondMethod.value==='1');
 const checkoutVisible=()=>el('delivery-quote-dialog').open;
 async function readRegister(){
  const response=await fetch(registerForm.dataset.statusUrl,{credentials:'same-origin',cache:'no-store',signal:AbortSignal.timeout(10000)});
  if(!response.ok||response.redirected)throw Error('Register status unavailable');
  return response.json();
 }
 async function checkRegister(){
  if(registerChecking||registerSaving||!usesCash()||!checkoutVisible()||busy||completed||uncertain)return;
  registerChecking=true;registerState='checking';checkoutSync();
  try{
   const status=await readRegister();
   registerState=status.open===true?'open':status.open===null?'unavailable':status.canOpen?'closed':'denied';
   if(registerState==='closed'&&usesCash()&&checkoutVisible()&&!registerDialog.open){
    registerForm.reset();registerForm.elements.requestKey.value=crypto.randomUUID();registerError.textContent='';
    registerDialog.showModal();registerCash.focus();
   }
  }catch{registerState='error';}
  finally{registerChecking=false;checkoutSync();}
 }
 registerRetry.onclick=checkRegister;
 registerBack.onclick=()=>registerDialog.close();
 registerDialog.oncancel=e=>{if(registerSaving)e.preventDefault();};
 registerForm.onsubmit=async e=>{
  e.preventDefault();
  if(registerSaving||!registerForm.reportValidity())return;
  const form=new FormData(registerForm);
  registerSaving=registerOk.disabled=registerBack.disabled=registerCash.disabled=true;registerError.textContent='';
  try{
   const response=await fetch(registerForm.action,{method:'POST',body:form,credentials:'same-origin',signal:AbortSignal.timeout(15000)});
   if((response.ok&&!response.redirected&&(await response.json()).open===true)||(response.status===409&&(await readRegister()).open===true)){
    registerState='open';registerDialog.close();
   }else registerError.textContent=t('Could not open the register. Check the amount or your permission and try again.','تعذر فتح الصندوق. تحقق من المبلغ أو الصلاحية وأعد المحاولة.');
  }catch{registerError.textContent=t('Register opening not confirmed. Retry with the same amount.','لم يتأكد فتح الصندوق. أعد المحاولة بالمبلغ نفسه.');}
  finally{registerSaving=registerOk.disabled=registerBack.disabled=registerCash.disabled=false;checkoutSync();}
 };
 function checkoutIssue(){
  if(!quoteData||!checkoutMethod.value)return t('Select a payment method.','اختر طريقة الدفع.');
  const fullGuest=t('Walk-in requires full payment.','يجب دفع كامل المبلغ للعميل العابر.');
  if(checkoutMethod.value==='0')return isWalkIn()?fullGuest:'';
  if(usesCash()&&registerState!=='open'&&registerState!=='unavailable'){
   if(registerState==='checking')return t('Checking cash register…','جار التحقق من الصندوق النقدي…');
   if(registerState==='error')return t('Could not check the cash register. Try again.','تعذر التحقق من الصندوق النقدي. أعد المحاولة.');
   if(registerState==='denied')return t('Your register is closed. Ask a supervisor about register permissions.','صندوقك النقدي مغلق. راجع المشرف بشأن صلاحية الفتح.');
   return t('Open your cash register to take cash.','افتح صندوقك النقدي لاستلام النقد.');
  }
  const amount=fils(checkoutAmount.value),total=fils(quoteData.grandTotal);
  if(!checkoutAmount.checkValidity()||!Number.isFinite(amount)||amount<=0||amount>total)return t('Enter a valid payment amount, not more than the total.','أدخل مبلغ دفعة صحيحاً لا يتجاوز الإجمالي.');
  if(checkoutMethod.value==='1'){
   if(!checkoutTendered.checkValidity()||!Number.isFinite(fils(checkoutTendered.value))||fils(checkoutTendered.value)<amount)return t('Cash received must cover the payment amount.','يجب أن يغطي المبلغ النقدي المستلم مبلغ الدفعة.');
  }else if(!checkoutReference.value.trim())return t('Enter the confirmed payment reference.','أدخل مرجع الدفع المؤكد.');
  if(!splitActive())return isWalkIn()&&amount!==total?fullGuest:'';
  if(!secondMethod.value||secondMethod.value===checkoutMethod.value)return t('Select a different second payment method.','اختر طريقة دفع ثانية مختلفة.');
  const second=fils(secondAmount.value);
  if(!secondAmount.checkValidity()||!Number.isFinite(second)||second<=0||amount+second>total)return t('Enter a valid second amount within the remaining balance.','أدخل مبلغاً ثانياً صحيحاً ضمن الرصيد المتبقي.');
  if(secondMethod.value==='1'){
   if(!secondTendered.checkValidity()||!(fils(secondTendered.value)>=second))return t('Second cash payment must be covered by cash received.','يجب أن يغطي النقد المستلم الدفعة النقدية الثانية.');
  }else if(!secondReference.value.trim())return t('Enter the second confirmed payment reference.','أدخل مرجع الدفع المؤكد الثاني.');
  return isWalkIn()&&amount+second!==total?fullGuest:'';
 }
 function validCheckout(){return !checkoutIssue();}
 function checkoutSync(){
  const method=checkoutMethod.value,total=fils(quoteData?.grandTotal??0),amount=method==='0'?0:fils(checkoutAmount.value);
  el('checkout-paid-fields').hidden=!method||method==='0';el('checkout-cash-fields').hidden=method!=='1';el('checkout-reference-fields').hidden=method==='1';
  const locked=busy||completed||uncertain;
  for(const button of methodButtons.querySelectorAll('button')){const selected=button.dataset.method===method;button.setAttribute('aria-pressed',String(selected));button.classList.toggle('active',selected);button.disabled=locked;}
  registerRetry.hidden=locked||!usesCash()||!['closed','error'].includes(registerState);
  checkoutAmount.disabled=locked||!method||method==='0';
  checkoutTendered.disabled=locked||method!=='1';
  checkoutReference.disabled=locked||!method||method==='0'||method==='1';
  el('checkout-half').setAttribute('aria-pressed',String(!!method&&method!=='0'&&amount===Math.max(1,Math.round(total/2))&&amount!==total));
  el('checkout-full').setAttribute('aria-pressed',String(!!method&&method!=='0'&&amount===total));
  const active=splitActive(),second=active?fils(secondAmount.value):0;
  if(split){
   split.disabled=locked||!method||method==='0';
   el('checkout-second').hidden=!active;
   secondMethod.disabled=secondAmount.disabled=locked||!active;
   el('second-cash').hidden=secondMethod.value!=='1';el('second-external').hidden=!secondMethod.value||secondMethod.value==='1';
   secondTendered.disabled=locked||!active||secondMethod.value!=='1';
   secondReference.disabled=locked||!active||!secondMethod.value||secondMethod.value==='1';
   const cash=fils(secondTendered.value);el('second-change').textContent=Number.isFinite(cash)&&Number.isFinite(second)&&cash>=second?money(cash-second):'—';
  }
  const paid=amount+second;
  el('checkout-balance').textContent=Number.isFinite(paid)&&paid>=0&&paid<=total?money(total-paid):'—';
  const cash=fils(checkoutTendered.value);el('checkout-change').textContent=Number.isFinite(cash)&&Number.isFinite(amount)&&cash>=amount?money(cash-amount):'—';const guidance=el('checkout-guidance');guidance.textContent=quoteData&&!locked?checkoutIssue():'';guidance.hidden=!guidance.textContent;sync();
 }
 function fillSecond(){if(splitActive()){secondAmount.value=(Math.max(0,fils(quoteData.grandTotal)-fils(checkoutAmount.value))/1000).toFixed(3);secondTendered.value=secondAmount.value;}}
 function presetCheckout(n){checkoutAmount.value=(n/1000).toFixed(3);checkoutTendered.value=checkoutAmount.value;fillSecond();checkoutSync();}
 checkoutMethod.onchange=()=>{checkoutReference.value='';if(split)split.checked=false;if(quoteData&&checkoutMethod.value)presetCheckout(checkoutMethod.value==='0'?0:fils(quoteData.grandTotal));else checkoutSync();if(usesCash())checkRegister();};
 checkoutAmount.oninput=()=>{checkoutTendered.value=checkoutAmount.value;fillSecond();checkoutSync();};checkoutTendered.oninput=checkoutReference.oninput=checkoutSync;
 if(split){
  split.onchange=()=>{if(split.checked){secondMethod.value='';secondReference.value='';if(fils(checkoutAmount.value)>=fils(quoteData.grandTotal))presetCheckout(Math.round(fils(quoteData.grandTotal)/2));else fillSecond();}checkoutSync();};
  secondMethod.onchange=()=>{secondReference.value='';checkoutSync();if(usesCash())checkRegister();};
  secondAmount.oninput=()=>{secondTendered.value=secondAmount.value;checkoutSync();};
  secondTendered.oninput=secondReference.oninput=checkoutSync;
 }
 el('checkout-half').onclick=()=>presetCheckout(Math.max(1,Math.round(fils(quoteData.grandTotal)/2)));el('checkout-full').onclick=()=>presetCheckout(fils(quoteData.grandTotal));
 bookingForm.addEventListener('input',e=>{
  if(e.target.closest('#checkout-payment')||busy||uncertain)return;
  if(['notes','websiteRef','area','block','street','house','walkInName','walkInMobile'].includes(e.target.name))queueDraftSave();
  // These fields are deliberately absent from scheduleForm. They still
  // participate in the full delivery quote and final booking validation.
  if(['notes','websiteRef','area','block','street','house'].includes(e.target.name)){
   if(quote||quoteRequestOpen)invalidateQuote(cartEstimate);
   return;
  }
  invalidateQuote();
 });
 function showCheckout(){
  if(!checkoutVisible())el('delivery-quote-dialog').showModal();
  updateNextStep();
  if(usesCash())checkRegister();
 }
 async function requestQuote(open){
  if(busy||completed||uncertain||!cart.length||!customer.value||!channel.value)return;
  // Delivery preview is independent of values left in the payment popup.
  const invalidDelivery=Array.from(bookingForm.querySelectorAll('#web-reference input,#order-fulfillment,#order-details-panel input,#order-details-panel textarea')).find(x=>!x.checkValidity());
  if(open&&invalidDelivery){el('cart-delivery-date').textContent=t('Complete delivery details','أكمل تفاصيل التسليم');if(invalidDelivery.closest('#order-details-panel'))showDeliveryDetails(true);const label=invalidDelivery.closest('label')?.firstChild?.textContent?.trim();message(t('Complete required field: ','أكمل الحقل المطلوب: ')+(label||t('Delivery details','تفاصيل التسليم')));invalidDelivery.focus();invalidDelivery.reportValidity();return;}
  clearTimeout(quoteTimer);const form=open?payloadForm():scheduleForm();form.set('preview','true');const signature=JSON.stringify(Array.from(form.entries()));
  if(open&&quote&&quoteSignature===signature){showCheckout();return;}
  quoteAbort?.abort();const controller=new AbortController();quoteAbort=controller;quoteRequestOpen=open;
   const version=++quoteVersion;el('cart-delivery-date').textContent=t('Calculating…','جار الحساب…');
   let timedOut=false;const timeout=setTimeout(()=>{timedOut=true;controller.abort();},30000);
  try{
   const response=await fetch(bookingForm.action,{method:'POST',body:form,credentials:'same-origin',signal:controller.signal});
   if(version!==quoteVersion||busy||completed||uncertain)return;
   if(!response.ok){
    const plain=response.headers.get('content-type')?.includes('text/plain');
    const error=response.status===403?t('Booking permission denied. Ask the administrator.','لا توجد صلاحية للحجز. راجع المسؤول.'):plain&&(response.status===400||response.status===409||response.status===412)?await response.text():t('Delivery calculation failed. Retry or ask the administrator.','تعذر حساب موعد التسليم. أعد المحاولة أو راجع المسؤول.');
    if(version!==quoteVersion)return;
    clearItemCache();clearCatalogueCache();
    el('cart-delivery-date').textContent=t('Date unavailable — review order','الموعد غير متاح — راجع الطلب');message(error);return;
   }
   const preview=await response.json(),current=open?payloadForm():scheduleForm();current.set('preview','true');
   if(version!==quoteVersion||signature!==JSON.stringify(Array.from(current.entries())))return;
   if(preview.id!==0||!Array.isArray(preview.lineDates)||preview.lineDates.length!==cart.length||(open?!preview.quote:!!preview.quote))throw Error('Invalid preview');
   el('cart-delivery-date').textContent=dateText(preview.deliveryDate);
   if(!open){cartEstimate=preview;refreshCartSchedule();result.textContent='';return;}
   quote=preview.quote;quoteData=preview;quoteSignature=signature;refreshCartSchedule();drawQuoteMaterialStock(preview);
   el('delivery-quote-summary').textContent=t('Order delivery: ','تسليم الطلب: ')+dateText(preview.deliveryDate)+'\n'+preview.lineDates.map(x=>cart[x.lineIndex].label+': '+dateText(x.deliveryDate)+' · '+(x.tailorId?(ar?(x.tailorNameAr||x.tailorName):x.tailorName):t('No tailoring required','لا يحتاج إلى خياطة'))).join('\n')+'\n'+t('Subtotal: ','المجموع الفرعي: ')+Number(preview.subtotal).toFixed(3)+' KWD\n'+t('Shipping: ','الشحن: ')+Number(preview.shippingCharge).toFixed(3)+' KWD\n'+t('Total: ','الإجمالي: ')+Number(preview.grandTotal).toFixed(3)+' KWD';
   const enabled=Array.from(checkoutMethod.options).filter(o=>o.value&&o.value!=='0');
   checkoutMethod.value=enabled.length===1?enabled[0].value:enabled.length===0?'0':'';
   checkoutReference.value='';if(split)split.checked=false;presetCheckout(checkoutMethod.value==='0'?0:fils(preview.grandTotal));el('delivery-quote').hidden=false;result.textContent='';el('quote-result').textContent='';
   showCheckout();
  }catch{if(version===quoteVersion&&(timedOut||!controller.signal.aborted)){el('cart-delivery-date').textContent=t('Date unavailable — retry','الموعد غير متاح — أعد المحاولة');message(timedOut?t('Delivery preview timed out; retry.','انتهت مهلة عرض الموعد؛ أعد المحاولة.'):t('Delivery preview unavailable; retry.','تعذر عرض الموعد، أعد المحاولة.'));}}finally{clearTimeout(timeout);if(quoteAbort===controller){quoteAbort=null;quoteRequestOpen=false;}}
 }
 el('preview-delivery').onclick=()=>requestQuote(true);
 el('delivery-quote-dialog').addEventListener('close',updateNextStep);
 el('item-dialog').addEventListener('close',updateNextStep);
 // Reserve the tab during a real user click, not after asynchronous fetch (popup blockers).
 function reserveReceiptTab(){
  if(!root.dataset.receipt||receiptTab&&!receiptTab.closed)return;
  try{receiptTab=window.open('about:blank','_blank');if(receiptTab){receiptTab.opener=null;receiptTab.document.body.textContent=t('Saving invoice…','جار حفظ الفاتورة…');}}catch{receiptTab=null;}
 }
 function closeReceiptTab(){try{if(receiptTab&&!receiptTab.closed)receiptTab.close();}catch{}receiptTab=null;}
 function showReceipt(openAutomatically){
  const link=el('booking-receipt');if(!link||!bookedOrder)return;
  const url=new URL(root.dataset.receipt,location.href);url.searchParams.set('id',String(bookedOrder.id));link.href=url.href;link.hidden=false;
  if(openAutomatically&&receiptTab&&!receiptTab.closed){try{receiptTab.location.replace(url.href);receiptTab=null;return;}catch{}}
  closeReceiptTab();
 }
 function resetCheckout(){
  bookingForm.reset();
  bookingForm.elements.requestKey.value=crypto.randomUUID();
  root.dataset.paymentKey=crypto.randomUUID();
  for(const control of bookingForm.querySelectorAll('select,input:not([type=hidden]),textarea,#checkout-half,#checkout-full'))control.disabled=false;
  frozenBooking=null;bookedOrder=null;completed=false;
  cart=[];clearCatalogueCache();clearItemCache();pendingPdf=null;selectedCustomer=null;customer.replaceChildren();customer.disabled=false;el('walk-in-name').value='';el('walk-in-mobile').value='';
  closeCustomerResults();searchInput.value='';customerStatus.textContent='';
  el('selected-customer-name').textContent=t('No customer selected','لم يتم اختيار عميل');
  el('selected-customer-mobile').textContent='';
  const history=el('pos-customer-history');if(history)history.hidden=true;
  channel.value='';fulfillment.value='1';el('saved-address-hint').hidden=true;showDeliveryDetails(false);
  deliveryFields();invalidateQuote();checkoutSync();
 }
 function finishBooking(){
  completed=true;uncertain=false;el('delivery-quote-dialog').close();
  const invoice=bookedOrder.invoiceNumber,due=dateText(bookedOrder.deliveryDate),paid=bookedOrder.payment;
  showReceipt(true);
  const status=paid?t('Payment recorded. Outstanding: ','تم تسجيل الدفعة. المتبقي: ')+Number(paid.outstanding).toFixed(3)+' KWD':
   t('Unpaid: ','غير مدفوع: ')+Number(bookedOrder.grandTotal).toFixed(3)+' KWD';
  clearTimeout(draftTimer);draftRevision=null;draftFound=null;draftSaved=null;draftOwnerKey=null;draftBlocked=false;draftStatus.textContent='';draftPanel.hidden=true;
  resetCheckout();
  message(t('Booked: ','تم الحفظ: ')+invoice+'\n'+t('Delivery: ','التسليم: ')+due+'\n'+status);
 }
 el('book-form').onsubmit=async e=>{
  e.preventDefault();if(busy||completed||!cart.length||!customer.value||(!uncertain&&(!quote||!validCheckout())))return;
  if(!frozenBooking){
   frozenBooking=payloadForm();frozenBooking.set('confirmedQuote',quote);frozenBooking.set('paymentMethod',checkoutMethod.value);
   if(checkoutMethod.value!=='0'){
    frozenBooking.set('paymentKey',root.dataset.paymentKey);frozenBooking.set('paymentAmount',checkoutAmount.value);
    if(checkoutMethod.value==='1')frozenBooking.set('paymentTendered',checkoutTendered.value);
    else frozenBooking.set('paymentReference',checkoutReference.value.trim());
    if(splitActive()){
     frozenBooking.set('secondMethod',secondMethod.value);frozenBooking.set('secondKey',crypto.randomUUID());frozenBooking.set('secondAmount',secondAmount.value);
     if(secondMethod.value==='1')frozenBooking.set('secondTendered',secondTendered.value);
     else frozenBooking.set('secondReference',secondReference.value.trim());
    }
   }
  }
  const key=String(frozenBooking.get('requestKey')),retry=uncertain;
  // Reserve the receipt popup before the asynchronous cross-tab lock.
  reserveReceiptTab();busy=true;
  if(!window.atelierRecovery||!await window.atelierRecovery.begin(1,key)){busy=false;closeReceiptTab();if(!retry)frozenBooking=null;drawCart();message(t('Check the previous transaction before saving this order. Close this window to check.','تحقق من العملية السابقة قبل حفظ هذا الطلب. أغلق النافذة للتحقق.'));return;}
  uncertain=true;customer.disabled=true;quoteVersion++;clearTimeout(quoteTimer);quoteAbort?.abort();drawCart();
  for(const control of e.target.querySelectorAll('select,input:not([type=hidden]),textarea,#checkout-half,#checkout-full'))control.disabled=true;
  el('quote-result').textContent=t('Saving order and payment…','جار حفظ الطلب والدفع…');
  const submitAbort=new AbortController(),submitTimeout=setTimeout(()=>submitAbort.abort(),60000);
  try{
   const response=await fetch(e.target.action,{method:'POST',body:frozenBooking,credentials:'same-origin',signal:submitAbort.signal});
   if(response.redirected||response.status===401||response.status===403){closeReceiptTab();window.atelierRecovery?.unknown(1,key);message(t('Sign in again with the same account. Check the saved result before making another order.','سجل الدخول بالحساب نفسه. تحقق من الحفظ قبل إنشاء طلب آخر.'));return;}
   if(!response.ok){
    closeReceiptTab();
    const detail=response.headers.get('content-type')?.includes('text/plain')?await response.text():t('Unable to confirm order. Review the request.','تعذر تأكيد الطلب. راجع الطلب.');
    if(!retry&&(response.status===400||response.status===412)&&response.headers.get('content-type')?.includes('text/plain')){
     await window.atelierRecovery?.complete(1,key);
     clearItemCache();clearCatalogueCache();
     uncertain=false;frozenBooking=null;customer.disabled=false;
     for(const control of e.target.querySelectorAll('select,input:not([type=hidden]),textarea,#checkout-half,#checkout-full'))control.disabled=false;
     busy=false;deliveryFields();checkoutSync();
     if(response.status===412){el('delivery-quote-dialog').close();invalidateQuote();}
     else if(usesCash())checkRegister();
    }
    if(uncertain){window.atelierRecovery?.unknown(1,key);message(t('Order result not confirmed. Retry the same order or sign in and check the saved result.','نتيجة الطلب غير مؤكدة. أعد محاولة الطلب نفسه أو سجل الدخول وتحقق من الحفظ.'));}else message(detail);return;
   }
   if(!response.headers.get('content-type')?.includes('application/json'))throw Error('Unknown checkout result');
   bookedOrder=await response.json();
   if(!bookedOrder.invoiceNumber||!bookedOrder.id||(frozenBooking.get('paymentMethod')!=='0'&&!bookedOrder.payment?.transactionId))throw Error('Unknown checkout result');
   await window.atelierRecovery?.complete(1,key);finishBooking();
  }catch{closeReceiptTab();window.atelierRecovery?.unknown(1,key);message(t('Connection interrupted. Confirm again to retry the same order and payment.','انقطع الاتصال. أكد مجدداً لإعادة نفس الطلب والدفع.'));}
  finally{clearTimeout(submitTimeout);busy=false;drawCart();if(!cart.length&&!customer.value&&!uncertain)channel.focus();}
 };
  // Draft data is sent to the authenticated server; no customer/measurement payload enters browser storage.
 function syncDraftButtons(){
  const locked=busy||completed||uncertain||itemDialog.open||draftBusy||el('delivery-quote-dialog').open;
  el('save-pos-draft').disabled=locked||!!draftWrite||!cart.length||!customer.value||!channel.value;
  el('recover-pos-draft').disabled=locked||!!draftWrite||Boolean(cart.length)||Boolean(customer.value);
  el('continue-pos-draft').disabled=locked||!!draftWrite||Boolean(cart.length)||Boolean(customer.value);
  el('discard-pos-draft').disabled=locked||!!draftWrite||Boolean(cart.length)||Boolean(customer.value);
 }
 function draftSetBusy(value){
  draftBusy=value;draftWorkspace.inert=value;syncDraftButtons();if(!value)queueDraftSave();
 }
 function draftError(error){
  draftStatus.textContent=error.status===409?t('Draft changed in another tab. Recover it from an empty POS screen.','تغيرت المسودة في نافذة أخرى. استعدها من شاشة بيع فارغة.'):
   error.status===403||error.status===401?t('Sign in again with the same account.','سجل الدخول مجدداً بالحساب نفسه.'):
   error.status===400?t('Review the cart before saving the draft.','راجع السلة قبل حفظ المسودة.'):
   t('Draft action failed. Your current cart is unchanged. Retry.','تعذر إجراء المسودة. لم تتغير السلة الحالية. أعد المحاولة.');
 }
 async function draftRequest(url,fields=null){
  const controller=new AbortController(),timeout=setTimeout(()=>controller.abort(),15000);
  try{
   const body=fields===null?null:new FormData();
   if(body){body.set('__RequestVerificationToken',bookingForm.elements.__RequestVerificationToken.value);for(const [key,value] of Object.entries(fields))if(value!==null)body.set(key,value);}
   const response=await fetch(url,{method:body?'POST':'GET',body,credentials:'same-origin',cache:'no-store',signal:controller.signal});
   if(response.redirected||!response.ok){const error=Error('Draft request failed');error.status=response.redirected?401:response.status;throw error;}
   return response.status===204?null:await response.json();
  }finally{clearTimeout(timeout);}
 }
 function draftPayload(){
  const f=payloadForm(),str=key=>f.has(key)?String(f.get(key)):null,flag=key=>str(key)==='true';
  return {requestKey:str('requestKey'),customerId:Number(customer.value),channel:Number(channel.value),fulfillment:Number(fulfillment.value),
   payload:str('payload'),alteration:flag('alteration'),mixed:flag('mixed'),walkIn:isWalkIn(),walkInName:str('walkInName'),walkInMobile:str('walkInMobile'),
   websiteRef:str('websiteRef'),area:str('area'),block:str('block'),street:str('street'),house:str('house'),notes:str('notes'),savedAddress:flag('savedAddress')};
 }
 function draftSnapshot(){
  return cart.length&&customer.value&&channel.value?JSON.stringify(draftPayload()):null;
 }
 function draftCanWrite(){
  return draftReady&&!busy&&!completed&&!uncertain&&!draftBusy&&!draftFound&&document.querySelector('[data-transaction-recovery]')?.hidden===true;
 }
 function queueDraftSave(){
  if(!draftReady)return;
  clearTimeout(draftTimer);
  if(!draftCanWrite()||draftWrite||draftBlocked)return;
  const key=bookingForm.elements.requestKey.value,snapshot=draftSnapshot();
  if(snapshot===null?!(draftRevision&&draftOwnerKey===key):snapshot===draftSaved)return;
  draftStatus.textContent=t('Draft changes not yet saved','تغييرات المسودة لم تحفظ بعد');
  draftTimer=setTimeout(()=>{void persistDraft();},800);
 }
 async function persistDraft(manual=false){
  clearTimeout(draftTimer);
  if(!draftCanWrite()||draftWrite||(!manual&&draftBlocked))return;
  const key=bookingForm.elements.requestKey.value,snapshot=draftSnapshot();
  if(snapshot===null&&!(draftRevision&&draftOwnerKey===key))return;
  if(snapshot!==null&&snapshot===draftSaved){
   if(manual)draftStatus.textContent=t('Draft saved. No order or payment recorded.','تم حفظ المسودة. لم يتم تسجيل طلب أو دفعة.');
   return;
  }
  draftBlocked=false;
  draftStatus.textContent=t('Saving draft…','جار حفظ المسودة…');
  // Only one write at a time. Changes during a save are queued after its acknowledgement.
  const revision=draftRevision;
  draftWrite=(async()=>{
   try{
    if(snapshot===null){
     await draftRequest(root.dataset.draftDiscard,{revision});
     if(bookingForm.elements.requestKey.value!==key)return;
     draftRevision=null;draftSaved=null;draftOwnerKey=null;
     draftStatus.textContent=t('Empty cart draft cleared.','تم حذف مسودة السلة الفارغة.');
    }else{
     const saved=await draftRequest(root.dataset.draftSave,{revision,draft:snapshot});
     // Checkout may have finished while this draft-only request was in flight.
     if(bookingForm.elements.requestKey.value!==key)return;
     draftRevision=saved.revision;draftSaved=snapshot;draftOwnerKey=key;
     draftStatus.textContent=t('Draft saved. No order or payment recorded.','تم حفظ المسودة. لم يتم تسجيل طلب أو دفعة.');
    }
   }catch(e){
    if(bookingForm.elements.requestKey.value===key){draftBlocked=true;draftError(e);}
   }
  })();
  syncDraftButtons();
  try{await draftWrite;}finally{draftWrite=null;syncDraftButtons();queueDraftSave();}
 }
 el('save-pos-draft').onclick=()=>{
  if(el('save-pos-draft').disabled)return;
  void persistDraft(true);
 };
 // Retry on explicit Save only after a failed write; no hidden request loop.
 // Payment entry is not part of the draft signature or persisted payload.
 bookingForm.addEventListener('change',e=>{
  if(['notes','websiteRef','area','block','street','house','walkInName','walkInMobile','fulfillment','channel'].includes(e.target.name))queueDraftSave();
 });
 el('recover-pos-draft').onclick=async()=>{
  if(el('recover-pos-draft').disabled)return;
  draftSetBusy(true);draftPanel.hidden=true;draftFound=null;draftStatus.textContent=t('Checking draft…','جار التحقق من المسودة…');
  try{
   const data=await draftRequest(root.dataset.draftRead);draftFound=data.draft?data:null;
   if(!draftFound){draftRevision=null;draftSaved=null;draftOwnerKey=null;draftBlocked=false;draftStatus.textContent=t('No saved draft.','لا توجد مسودة محفوظة.');return;}
   const d=data.draft.data,lines=JSON.parse(d.payload);
   el('pos-draft-summary').textContent=(d.walkIn?name(walkInRow):data.customer?name(data.customer):t('Customer unavailable','العميل غير متاح'))+' · '+lines.length+' '+t('items · Payment not confirmed','بنود · الدفع غير مؤكد');
   draftPanel.hidden=false;draftStatus.textContent='';
  }catch(e){draftError(e);}finally{draftSetBusy(false);}
 };
 el('discard-pos-draft').onclick=async()=>{
  if(el('discard-pos-draft').disabled||!draftFound)return;
  if(!window.confirm(t('Discard this saved draft?','هل تريد حذف هذه المسودة؟')))return;
  draftSetBusy(true);
  try{await draftRequest(root.dataset.draftDiscard,{revision:draftFound.draft.revision});draftFound=null;draftRevision=null;draftSaved=null;draftOwnerKey=null;draftBlocked=false;draftPanel.hidden=true;draftStatus.textContent=t('Draft discarded.','تم حذف المسودة.');}
  catch(e){draftError(e);}finally{draftSetBusy(false);}
 };
 el('continue-pos-draft').onclick=async()=>{
  if(el('continue-pos-draft').disabled||!draftFound)return;
  // Never allow old payment confirmation to be reconstructed from draft inputs.
  if(!document.querySelector('[data-transaction-recovery]')?.hidden){draftStatus.textContent=t('Check the previous transaction first.','تحقق من العملية السابقة أولاً.');return;}
  draftSetBusy(true);
  try{
   const saved=draftFound.draft,d=saved.data,row=d.walkIn?walkInRow:draftFound.customer;
   if(!row||d.walkIn&&!allowWalkIn||d.channel!==3&&row.countryCode!=='KW')throw Error('Unavailable customer');
   const raw=JSON.parse(d.payload),lines=raw.map(entry=>d.mixed?entry.line:entry);
   // Re-read the current catalogue for display only. Stored prices and measurement
   // inputs remain unconfirmed and the normal quote/booking engine validates them.
   let services=null;const restored=[];
   for(const line of lines){
    if(line.serviceId){
     services??=(await get(root.dataset.alterations,{includePolicy:true})).services;
     const service=services.find(s=>s.id===line.serviceId);
     if(!service)throw Error('Unavailable service');
     const {price,...rest}=line;restored.push({...rest,quotedPrice:price,label:name(service)});
    }else{
     const details=await get(root.dataset.item,{id:line.productId,...(line.sizeId?{sizeId:line.sizeId}:{})});
     const labelFor=id=>id?name(details.options.find(o=>o.id===id)||{name:String(id)}):'';
     restored.push({...line,label:name(details.product),displaySize:labelFor(line.sizeId),displayColour:labelFor(line.colourId),
      materialDisplay:(details.materials||[]).map(m=>({materialId:m.materialId,name:name(m),unitCode:m.unitCode,decimalPlaces:m.decimalPlaces}))});
    }
   }
   // Re-check revision just before applying. Do not resume a committed or replaced draft.
   const latest=await draftRequest(root.dataset.draftRead);
   if(latest.draft?.revision!==saved.revision){const e=Error('Changed draft');e.status=409;throw e;}
   if(!document.querySelector('[data-transaction-recovery]')?.hidden)throw Error('Pending transaction');
   channel.value=String(d.channel);
   if(!selectCustomer(d.walkIn?walkInRow:latest.customer))throw Error('Unavailable customer');
   fulfillment.value=String(d.fulfillment);deliveryFields();
   for(const key of ['websiteRef','area','block','street','house','notes','walkInName','walkInMobile']){const field=bookingForm.elements[key];if(field)field.value=d[key]??'';}
   refreshAddressSummary();bookingForm.elements.requestKey.value=d.requestKey;
   draftRevision=saved.revision;draftOwnerKey=d.requestKey;draftBlocked=false;draftFound=null;draftPanel.hidden=true;cart=restored;invalidateQuote(null,true);drawCart();draftSaved=draftSnapshot();
   draftStatus.textContent=t('Draft recovered. Review every item, delivery and payment before confirming.','تمت استعادة المسودة. راجع كل بند والتسليم والدفع قبل التأكيد.');
  }catch(e){draftError(e);}finally{draftSetBusy(false);}
 };
 window.addEventListener('beforeunload',e=>{
  const unsaved=cart.length?draftSnapshot()!==draftSaved:!!draftRevision&&draftOwnerKey===bookingForm.elements.requestKey.value;
  if(busy||uncertain||draftBusy||draftWrite||(!completed&&(unsaved||itemDialog.open))){e.preventDefault();e.returnValue='';}
 });
 draftReady=true;drawCart();initialiseCatalogue();channel.focus();
})();
