(() => {
 const root=document.getElementById('fresh-booking'); if(!root)return;
 const materialsEnabled=root.dataset.materialsEnabled==='true';
 const ar=root.dataset.ar==='true', t=(en,a)=>ar?a:en, el=id=>document.getElementById(id);
 let editingLine=-1, item=null, materialRows=null, materialFailed=false, cart=[], busy=false, completed=false, uncertain=false, itemLoading=false, loadVersion=0, choices=new Map(), customerFabric='', customerMeters='';
 const result=el('booking-result'), customer=el('customer-list'), products=el('product-list');
 const message=x=>{if(el('item-dialog').open){el('item-error').textContent=x;return;}result.textContent=x;el('quote-result').textContent=x;}, name=x=>ar?(x.nameAr||x.name):x.name;
 function option(select,value,label){const o=document.createElement('option');o.value=value;o.textContent=label;select.append(o);}
 async function get(url,args){const r=await fetch(url+'?'+new URLSearchParams(args),{credentials:'same-origin'});if(!r.ok||!r.headers.get('content-type')?.includes('application/json'))throw Error(t('Request failed; reload or sign in.','تعذر الطلب'));return r.json();}
 function readyRemaining(){if(!item||item.product.type!==1)return null;if(item.readyStockConfigured!==true||item.readyStock===null||item.readyStock===undefined)return 0;return Math.max(0,Math.floor(Number(item.readyStock)-cart.reduce((sum,line,i)=>sum+(i!==editingLine&&line.productId===item.product.id?line.quantity:0),0)));}
 function sync(){const locked=busy||completed||uncertain;el('new-pos-customer').disabled=locked;el('customer-search').disabled=locked;el('find-customer').disabled=locked;el('open-order-details').disabled=locked;el('order-channel').disabled=locked;el('close-delivery-quote').disabled=busy||uncertain;el('book-submit').disabled=busy||completed||!cart.length||!customer.value||(!uncertain&&(!quote||!validCheckout()));el('preview-delivery').disabled=busy||completed||uncertain||!cart.length||!customer.value||!el('order-channel').value;el('booking-guidance').textContent=locked?'':!customer.value?t('Select a customer to continue.','اختر العميل للمتابعة.'):!channel.value?t('Select Shop, Home Visit or Website.','اختر قناة البيع.'):!cart.length?t('Add at least one item to the cart.','أضف بنداً واحداً على الأقل.'):'';el('add-line').disabled=busy||completed||uncertain||itemLoading||!item||(materialsEnabled&&item.product.type!==1&&materialRows===null)||(item.product.type===1&&Number(el('line-qty')?.value)>readyRemaining());}
 function drawCart(focusLast=false){
  const body=el('cart-lines'),scroll=body.closest('.fresh-cart-table'),top=scroll.scrollTop;body.replaceChildren();
  const total=cart.reduce((sum,line)=>sum+Math.round(line.quotedPrice*1000)*line.quantity,0);
  el('cart-count').textContent=t('Items: ','العناصر: ')+cart.length;
  cart.forEach((line,i)=>{
   const tr=document.createElement('tr');for(const value of [line.label,line.quantity,(Math.round(line.quotedPrice*1000)*line.quantity/1000).toFixed(3)]){const td=document.createElement('td');td.textContent=value;tr.append(td);}
   const details=[line.displaySize,line.displayColour].filter(Boolean);
   if(line.measurements.length)details.push(t('Measurements: ','القياسات: ')+line.measurements.length);
   if(line.materials?.length)details.push(t('Planned materials: ','المواد المخططة: ')+line.materials.length);
   if(details.length){const note=document.createElement('div');note.className='small text-secondary';note.textContent=details.join(' · ');tr.cells[0].append(note);}
   const td=document.createElement('td');
   const edit=document.createElement('button');edit.type='button';edit.className='btn btn-sm btn-outline-primary me-1';edit.textContent=t('Edit','تعديل');edit.disabled=busy||completed||uncertain;edit.onclick=()=>editLine(i);
   const remove=document.createElement('button');remove.type='button';remove.className='btn btn-sm btn-outline-danger';remove.textContent=t('Remove','حذف');remove.disabled=busy||completed||uncertain;remove.onclick=()=>{cart.splice(i,1);invalidateQuote();drawCart();};
   td.append(edit,remove);tr.append(td);body.append(tr);
  });
  el('cart-total').textContent=(total/1000).toFixed(3);scroll.scrollTop=focusLast?scroll.scrollHeight:top;sync();
 }
 const channel=el('order-channel'),fulfillment=el('order-fulfillment');
 let frozenBooking=null, quote=null, quoteVersion=0, quoteTimer=null, quoteData=null, quoteSignature=null, frozenPayment=null, bookedOrder=null, receiptTab=null;
 function invalidateQuote(){
  quote=null;quoteData=null;quoteSignature=null;quoteVersion++;clearTimeout(quoteTimer);el('delivery-quote').hidden=true;
  if(el('delivery-quote-dialog').open&&!busy&&!uncertain)el('delivery-quote-dialog').close();
  el('cart-delivery-date').textContent=!cart.length?'—':!customer.value||!channel.value?t('Select customer and channel','اختر العميل وقناة البيع'):t('Calculating…','جار الحساب…');
  if(cart.length&&customer.value&&channel.value&&!busy&&!completed&&!uncertain)quoteTimer=setTimeout(()=>requestQuote(false),150);
  sync();
 }
 function deliveryFields(){
 const web=el('web-reference'),address=el('delivery-address');
 web.hidden=channel.value!=='3';const ref=web.querySelector('input');ref.required=!web.hidden;ref.disabled=web.hidden;
 const gcc=customer.selectedOptions[0]?.dataset.country&&customer.selectedOptions[0].dataset.country!=='KW';if(gcc)fulfillment.value='2';el('saved-address').value=gcc?'true':'false';el('gcc-address').hidden=!gcc;
 address.hidden=fulfillment.value!=='2'||!!gcc;for(const field of address.querySelectorAll('input')){field.required=!address.hidden;field.disabled=address.hidden;}
 }
 channel.onchange=()=>{deliveryFields();invalidateQuote();};
 fulfillment.onchange=()=>{deliveryFields();invalidateQuote();};deliveryFields();
 const searchInput=el('customer-search'),customerResults=el('customer-results'),customerStatus=el('customer-search-status');
 let selectedCustomer=null, customerRows=[], customerIndex=-1, customerVersion=0, customerAbort=null, customerTimer=null;
 const customerLocked=()=>busy||completed||uncertain;
 function closeCustomerResults(){clearTimeout(customerTimer);customerVersion++;customerAbort?.abort();customerRows=[];customerIndex=-1;customerResults.replaceChildren();customerResults.hidden=true;searchInput.setAttribute('aria-expanded','false');searchInput.removeAttribute('aria-activedescendant');}
 function canChangeCustomer(){return !selectedCustomer||!cart.length||window.confirm(t('Changing customer clears this order cart and delivery details. Continue?','سيؤدي تغيير العميل إلى مسح السلة وتفاصيل التسليم. هل تريد المتابعة؟'));}
 function selectCustomer(row,approved=false){
  if(customerLocked())return false;
  const changed=selectedCustomer&&String(selectedCustomer.id)!==String(row.id);
  if(changed&&!approved&&!canChangeCustomer())return false;
  if(changed){cart=[];++loadVersion;item=null;materialRows=null;materialFailed=false;choices.clear();customerFabric='';customerMeters='';products.value='';for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed','false');render();
   for(const f of el('delivery-address').querySelectorAll('input'))f.value='';el('book-form').querySelector('[name=notes]').value='';fulfillment.value='1';}
  selectedCustomer=row;customer.replaceChildren();option(customer,row.id,name(row)+' — '+row.mobile+' ('+row.countryCode+')');customer.lastElementChild.dataset.country=row.countryCode;customer.value=String(row.id);
  el('selected-customer-name').textContent=name(row);el('selected-customer-mobile').textContent=row.mobile+' · '+row.countryCode;
  const history=el('pos-customer-history');if(history){history.href=history.dataset.base+'?'+new URLSearchParams({id:row.id});history.hidden=false;}
  closeCustomerResults();searchInput.value=row.mobile;deliveryFields();invalidateQuote();drawCart();return true;
 }
 function highlightCustomer(index){if(!customerRows.length)return;customerIndex=(index+customerRows.length)%customerRows.length;for(const [i,b] of Array.from(customerResults.children).entries())b.setAttribute('aria-selected',String(i===customerIndex));const active=customerResults.children[customerIndex];searchInput.setAttribute('aria-activedescendant',active.id);active.scrollIntoView({block:'nearest'});}
 async function findCustomers(){
  if(customerLocked())return;const query=searchInput.value.trim();closeCustomerResults();if(query.length<2){customerStatus.textContent=t('Enter at least two characters.','أدخل حرفين على الأقل.');return;}
  const version=customerVersion,controller=new AbortController();customerAbort=controller;customerStatus.textContent=t('Searching customers…','جار البحث عن العملاء…');
  try{const response=await fetch(root.dataset.customers+'?'+new URLSearchParams({search:query}),{credentials:'same-origin',signal:controller.signal});
   if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Customer search failed. Retry.','تعذر البحث. أعد المحاولة.'));
   const rows=await response.json();if(version!==customerVersion||customerLocked())return;
   customerRows=rows;customerResults.hidden=false;searchInput.setAttribute('aria-expanded','true');
   if(!rows.length){customerResults.textContent=t('No matching customer. Use New customer.','لا يوجد عميل مطابق. أضف عميلاً جديداً.');}
   for(const [i,row] of rows.entries()){const b=document.createElement('button');b.type='button';b.id='pos-customer-option-'+i;b.className='fresh-customer-option';b.setAttribute('role','option');b.setAttribute('aria-selected','false');const title=document.createElement('strong');title.textContent=name(row);const small=document.createElement('small');small.dir='ltr';small.textContent=row.mobile+' · '+row.countryCode;b.append(title,small);b.onmousedown=e=>e.preventDefault();b.onclick=()=>selectCustomer(row);customerResults.append(b);}
   customerStatus.textContent=rows.length+t(' results',' نتائج');
  }catch(e){if(!controller.signal.aborted&&version===customerVersion){customerResults.hidden=false;customerResults.textContent=e.message;customerStatus.textContent=e.message;}}
 }
 searchInput.addEventListener('input',()=>{closeCustomerResults();if(!customerLocked()&&searchInput.value.trim().length>=2)customerTimer=setTimeout(findCustomers,250);});
 searchInput.addEventListener('keydown',e=>{if(customerLocked())return;if(e.key==='ArrowDown'&&customerRows.length){e.preventDefault();highlightCustomer(customerIndex+1);}else if(e.key==='ArrowUp'&&customerRows.length){e.preventDefault();highlightCustomer(customerIndex<0?customerRows.length-1:customerIndex-1);}else if(e.key==='Enter'){e.preventDefault();if(customerIndex>=0)selectCustomer(customerRows[customerIndex]);else findCustomers();}else if(e.key==='Escape'){e.preventDefault();closeCustomerResults();}});
 el('find-customer').onclick=findCustomers;
 document.addEventListener('pointerdown',e=>{if(!e.target.closest('.fresh-customer-lookup'))closeCustomerResults();});
 el('open-order-details').onclick=()=>{if(!customerLocked()){closeCustomerResults();el('order-details-dialog').showModal();}};
 el('close-order-details').onclick=()=>{el('order-details-dialog').close();invalidateQuote();};
 el('close-delivery-quote').onclick=()=>{if(!busy&&!uncertain)el('delivery-quote-dialog').close();};
 el('delivery-quote-dialog').addEventListener('cancel',e=>{if(busy||uncertain)e.preventDefault();});
 el('delivery-quote-dialog').addEventListener('cancel',e=>{if(busy||uncertain)e.preventDefault();});
 const customerDialog=el('pos-customer-dialog'),customerForm=el('pos-customer-form');let creatingCustomer=false;
 el('new-pos-customer').onclick=()=>{if(!customerLocked()){closeCustomerResults();customerDialog.showModal();customerForm.querySelector('#Name').focus();}};
 el('pos-customer-cancel').onclick=()=>{if(!creatingCustomer)customerDialog.close();};
 customerDialog.addEventListener('cancel',e=>{if(creatingCustomer)e.preventDefault();});
 customerForm.addEventListener('submit',async e=>{
  e.preventDefault();if(creatingCustomer||!customerForm.reportValidity()||customerLocked()||!canChangeCustomer())return;
  creatingCustomer=true;el('pos-customer-save').disabled=true;el('pos-customer-cancel').disabled=true;
  const err=el('pos-customer-error');err.textContent='';
  try{
   const response=await fetch(customerForm.action,{method:'POST',body:new FormData(customerForm),credentials:'same-origin'});
   if(!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Unable to save customer. Sign in or search before retrying.','تعذر حفظ العميل. سجل الدخول أو ابحث قبل إعادة المحاولة.'));
   const data=await response.json();
   if(!response.ok){err.textContent=Array.isArray(data.errors)?data.errors.join('\n'):t('Customer could not be saved.','تعذر حفظ العميل.');return;}
   if(!data.id||!data.mobile||!data.countryCode)throw Error(t('Customer response unavailable. Search before retrying.','الاستجابة غير متاحة. ابحث قبل إعادة المحاولة.'));
   selectCustomer(data,true);customerForm.reset();customerForm.querySelector('#CountryCode').dispatchEvent(new Event('change'));customerDialog.close();message(t('New customer selected.','تم اختيار العميل الجديد.'));
  }catch(ex){err.textContent=ex.message;}
  finally{customerForm.querySelector('#NationalId').value='';creatingCustomer=false;el('pos-customer-save').disabled=false;el('pos-customer-cancel').disabled=false;}
 });
 let catalogueVersion=0, nextBefore=null, cursors=[null], appliedSearch='', appliedCategory='', appliedMode='all', catalogueMode='all', catalogueAbort=null, catalogueTimer=null, catalogueRows=[];
 const modeButtons=el('pos-catalogue-mode');
 function syncModeButtons(){for(const b of modeButtons.querySelectorAll('button'))b.setAttribute('aria-pressed',String(b.dataset.mode===catalogueMode));}
 const productGrid=el('product-grid'),category=el('pos-category');
 function tile(x){
  const btn=document.createElement('button');btn.type='button';btn.className='fresh-product-tile';btn.dataset.productId=x.id;btn.setAttribute('aria-pressed','false');
  const media=document.createElement('span');media.className='product-media';
  const placeholder=()=>{media.replaceChildren();const note=document.createElement('span');note.textContent=t('No photo','لا توجد صورة');note.className='pos-missing-photo';media.append(note);};
  if(x.imageId){const img=document.createElement('img');img.src=root.dataset.photo+'?'+new URLSearchParams({id:x.id,imageId:x.imageId});img.alt=name(x);img.loading='lazy';img.onerror=placeholder;media.append(img);}else placeholder();
  const details=document.createElement('span');details.className='fresh-tile-details';
  const code=document.createElement('small');code.textContent=x.code+' · '+(ar?x.categoryAr:x.category);
  const title=document.createElement('strong');title.textContent=name(x);
  const price=document.createElement('b');price.dir='ltr';price.textContent=Number(x.price).toFixed(3)+' KWD';
  const kind=document.createElement('span');kind.className='fresh-product-kind';kind.textContent=x.type===1?t('Ready-made','جاهز'):x.type===2?t('Made to measure','تفصيل'):t('Service','خدمة');details.append(code,title,kind,price);btn.append(media,details);
  btn.onclick=()=>{if(busy||completed||uncertain)return;products.value=String(x.id);for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed',String(b===btn));openItem();};
  productGrid.append(btn);
 }
 async function searchProducts(direction=0){
  if(busy||completed||uncertain)return;
  if(direction===1&&!nextBefore||direction===-1&&cursors.length===1)return;
  clearTimeout(catalogueTimer);catalogueAbort?.abort();const controller=new AbortController();catalogueAbort=controller;const v=++catalogueVersion;el('more-products').disabled=true;el('previous-products').disabled=true;productGrid.setAttribute('aria-busy','true');el('catalogue-page').textContent=t('Loading products…','جار تحميل المنتجات…');
  const pages=direction===1?[...cursors,nextBefore]:direction===-1?cursors.slice(0,-1):[null];
  const search=direction===0?el('product-search').value.trim():appliedSearch, selected=direction===0?category.value:appliedCategory, mode=direction===0?catalogueMode:appliedMode;
  try{
   const args={search,mode};if(selected)args.categoryId=selected;if(pages.at(-1))args.before=pages.at(-1);
   const response=await fetch(root.dataset.products+'?'+new URLSearchParams(args),{credentials:'same-origin',signal:controller.signal});if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Catalogue could not load. Use Search to retry.','تعذر تحميل الكتالوج. أعد البحث.'));const rows=await response.json();if(v!==catalogueVersion||busy||completed||uncertain)return;
   if(!rows.length&&direction===1){nextBefore=null;el('more-products').hidden=true;el('catalogue-page').textContent=t('Page ','صفحة ')+cursors.length+t(' · End of catalogue',' · نهاية الكتالوج');return;}
   cursors=pages;appliedSearch=search;appliedCategory=selected;appliedMode=mode;category.value=selected;
   productGrid.replaceChildren();const currentId=products.value;const currentLabel=products.selectedOptions[0]?.textContent;products.replaceChildren();option(products,'',t('Select product','اختر المنتج'));
   for(const x of rows){option(products,x.id,x.code+' — '+name(x));tile(x);}
   if(currentId){if(!rows.some(x=>String(x.id)===currentId))option(products,currentId,currentLabel||currentId);products.value=currentId;for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed',String(b.dataset.productId===currentId));}
   if(!currentId)productGrid.closest('.fresh-product-scroll').scrollTop=0;
   nextBefore=rows.length===36?rows[rows.length-1].id:null;el('more-products').hidden=!nextBefore;el('previous-products').hidden=cursors.length===1;
   el('catalogue-page').textContent=t('Page ','صفحة ')+cursors.length+' · '+rows.length+t(' of up to 36 products',' منتجاً من ٣٦');
   if(!rows.length){const empty=document.createElement('p');empty.textContent=t('No active matching products. Check the search or review the catalogue in Product Master.','لا توجد منتجات نشطة مطابقة. راجع البحث أو الكتالوج.');productGrid.append(empty);}
  }catch(e){if(!controller.signal.aborted&&v===catalogueVersion){el('catalogue-page').textContent=e.message;el('more-products').hidden=true;el('previous-products').hidden=true;}}finally{if(v===catalogueVersion){productGrid.setAttribute('aria-busy','false');el('more-products').disabled=false;el('previous-products').disabled=false;}}
 }
 el('find-product').onclick=()=>searchProducts();category.onchange=()=>searchProducts();el('more-products').onclick=()=>searchProducts(1);el('previous-products').onclick=()=>searchProducts(-1);
 el('product-search').addEventListener('input',()=>{clearTimeout(catalogueTimer);catalogueAbort?.abort();catalogueVersion++;productGrid.setAttribute('aria-busy','true');catalogueTimer=setTimeout(()=>searchProducts(),250);});
 el('product-search').addEventListener('keydown',e=>{if(e.key==='Enter'){e.preventDefault();searchProducts();}});
 modeButtons.addEventListener('click',e=>{const b=e.target.closest('button[data-mode]');if(!b||busy||completed||uncertain||b.dataset.mode===catalogueMode)return;catalogueMode=b.dataset.mode;category.value='';drawCategories();syncModeButtons();searchProducts();});
 function drawCategories(){const previous=category.value;category.replaceChildren();option(category,'',t('All categories','كل الفئات'));
  for(const cat of catalogueRows.filter(c=>catalogueMode==='all'||(catalogueMode==='products'?c.type===1:c.type===2)))option(category,cat.id,name(cat));
  category.value=Array.from(category.options).some(o=>o.value===previous)?previous:'';}
 async function initialiseCatalogue(){
   try{catalogueRows=await get(root.dataset.categories,{});drawCategories();syncModeButtons();await searchProducts();
    const initial=root.dataset.initialProduct;if(initial&&!busy&&!completed&&!uncertain&&!item){const b=Array.from(productGrid.querySelectorAll('button')).find(x=>x.dataset.productId===initial);if(b)b.click();else{option(products,initial,initial);products.value=initial;await openItem();}}
   }catch(e){message(e.message);}
 }
 function field(label,control,parent=el('item-fields')){const wrap=document.createElement('div');const l=document.createElement('label');l.className='d-block';l.textContent=label;control.className=control.tagName==='SELECT'?'form-select':'form-control';l.append(control);wrap.append(l);parent.append(wrap);return wrap;}
 function updateLineTotal(){const qty=Number(el('line-qty')?.value);el('item-line-total').textContent=item&&Number.isInteger(qty)&&qty>=1&&qty<=20?(Math.round(Number(item.product.price)*1000)*qty/1000).toFixed(3)+' KWD':'—';}
 function renderMaterials(){
 const box=el('material-preview');box.replaceChildren();if(!materialsEnabled||!item||item.product.type===1)return;
 const p=document.createElement('p');p.className='small mb-1';
 if(materialRows===null){p.textContent=materialFailed?t('Material availability unavailable. Select product again.','تعذر عرض توفر المواد'):t('Loading materials…','جار تحميل المواد');box.append(p);sync();return;}
 const heading=document.createElement('h3');heading.className='h6 mb-1';heading.textContent=t('Shop materials','مواد المحل');box.append(heading);
 p.textContent=materialRows.length?t('Total for this line. Suggested quantities follow item quantity; manual totals stay unchanged. Zero excludes a material.','الإجمالي لهذا البند. تتغير الكميات المقترحة حسب العدد؛ وتبقى الكميات اليدوية كما هي. الصفر يستبعد المادة.'):t('No active shop materials available.','لا توجد مواد محل نشطة.');box.append(p);
 const visibleRows=materialRows.filter(row=>Number(row.quantityPerPiece)>0||choices.has(row.id));
 const table=document.createElement('table');table.className='table table-sm small';const head=table.createTHead().insertRow();
 for(const label of [t('Material','المادة'),t('Planned total','الكمية المخططة'),t('Stock','المخزون')]){const th=document.createElement('th');th.textContent=label;head.append(th);}
 const body=table.createTBody();
 for(const row of visibleRows){
 const tr=body.insertRow(),unit=row.unit===1?t('m','متر'):row.unit===2?t('pcs','قطعة'):t('spool','بكرة');
 const suggested=Math.round(Number(row.quantityPerPiece)*1000)*Number(el('line-qty')?.value||1)/1000;
 const input=document.createElement('input');input.type='number';input.min='0';input.step=row.unit===1?'0.001':'1';input.className='form-control form-control-sm';input.value=choices.has(row.id)?choices.get(row.id):suggested;
 tr.insertCell().textContent=row.code+' — '+name(row)+' '+(ar?(row.colourAr||row.colour||''):(row.colour||''))+' ('+unit+')';tr.insertCell().append(input);
 const stock=tr.insertCell();const refresh=()=>{const short=Number(input.value)>Number(row.available);tr.className=short?'table-warning':'';stock.textContent=Number(row.available).toFixed(3)+' '+unit+(short?' — '+t('Shortage','نقص'):'');};
 input.oninput=()=>{choices.set(row.id,input.value);refresh();};refresh();}
 if(visibleRows.length)box.append(table);
 else {const empty=document.createElement('p');empty.className='small text-secondary';empty.textContent=t('No materials mapped to this item. Add a material if needed.','لا توجد مواد مرتبطة بهذا البند. أضف مادة عند الحاجة.');box.append(empty);}
 const extras=materialRows.filter(row=>!visibleRows.some(v=>v.id===row.id));
 if(extras.length){
  const group=document.createElement('details');group.className='border rounded p-2 mb-2';
  const summary=document.createElement('summary');summary.textContent=t('Add another material','إضافة مادة أخرى');group.append(summary);
  const search=document.createElement('input');search.type='search';search.className='form-control mt-2';search.placeholder=t('Material name or code','اسم المادة أو رمزها');search.setAttribute('aria-label',search.placeholder);group.append(search);
  const select=document.createElement('select');select.id='extra-material';select.className='form-select mt-2';select.setAttribute('aria-label',t('Select material','اختر مادة'));group.append(select);
  const add=document.createElement('button');add.type='button';add.className='btn btn-outline-primary btn-sm mt-2';add.textContent=t('Add material','إضافة المادة');add.disabled=true;group.append(add);
  function filterExtras(){const term=search.value.trim().toLocaleLowerCase();select.replaceChildren();option(select,'',t('Select material','اختر مادة'));for(const row of extras.filter(r=>(r.code+' '+r.name+' '+(r.nameAr||'')+' '+(r.colour||'')).toLocaleLowerCase().includes(term)))option(select,row.id,row.code+' — '+name(row));add.disabled=true;}
  search.oninput=filterExtras;select.onchange=()=>add.disabled=!select.value;add.onclick=()=>{if(!select.value)return;choices.set(Number(select.value),'0');renderMaterials();};
  filterExtras();box.append(group);
 }
 const fabricTitle=document.createElement('h3');fabricTitle.className='h6 mt-2 mb-1';fabricTitle.textContent=t('Customer-supplied fabric (optional)','قماش العميل (اختياري)');box.append(fabricTitle);
 const fabricRow=document.createElement('div');fabricRow.className='fresh-fabric-row';box.append(fabricRow);
 const label=document.createElement('label');label.className='d-block';label.textContent=t('Description','وصف القماش');
 const own=document.createElement('input');own.className='form-control';own.maxLength=150;own.value=customerFabric;own.placeholder=t('Description','وصف القماش');own.oninput=()=>customerFabric=own.value;label.append(own);fabricRow.append(label);
 const length=document.createElement('input');length.type='number';length.min='0.001';length.step='0.001';length.className='form-control';length.placeholder=t('Total metres','إجمالي الأمتار');length.value=customerMeters;length.oninput=()=>customerMeters=length.value;const lengthLabel=document.createElement('label');lengthLabel.className='d-block';lengthLabel.textContent=t('Total metres','إجمالي الأمتار');lengthLabel.append(length);fabricRow.append(lengthLabel);sync();
 }
 function updateReadyStock(){
  const stock=el('ready-stock');if(!stock||!item||item.product.type!==1)return;
  const left=readyRemaining(),qty=el('line-qty');qty.max=String(Math.min(20,left));
  stock.textContent=item.readyStockConfigured!==true?t('Size/colour stock is not configured. Ready-made sale unavailable.','مخزون المقاس واللون غير مهيأ. البيع غير متاح.'):t('Available for this line: ','المتاح لهذا البند: ')+left+' '+t('pcs','قطعة');
 }
 function refreshMethodSummary(){
 const methods=Array.from(el('item-fields').querySelectorAll('[data-measurement-method]'));
 const common=el('common-method'),summary=el('method-summary');
 if(common){const values=new Set(methods.filter(m=>m.dataset.commonMethod==='true').map(m=>m.value||'none'));common.value=values.size===1?[...values][0]:'mixed';}
 if(summary)summary.textContent=t('Individual methods','طرق القياس الفردية')+' ('+methods.filter(m=>m.value).length+'/'+methods.length+' '+t('recorded','مسجلة')+')';
 }
 function render(){el('item-fields').replaceChildren();el('material-preview').hidden=!materialsEnabled||!item||item.product.type===1;if(!item){updateLineTotal();renderMaterials();sync();return;}
 el('item-product-name').textContent=name(item.product);el('item-product-price').textContent=Number(item.product.price).toFixed(3)+' KWD';
 const size=document.createElement('select');size.id='line-size';option(size,'',t('No size','بدون مقاس'));if(item.product.type!==3){for(const x of item.options.filter(o=>o.type===1))option(size,x.id,name(x));}
 size.value=item.sizeId||'';size.onchange=()=>loadItem(size.value,true);const sizeField=field(t('Size','المقاس'),size);sizeField.classList.add('fresh-item-option');sizeField.hidden=item.product.type===3;
 const color=document.createElement('select');color.id='line-colour';option(color,'',t('No colour','بدون لون'));if(item.product.type!==3){for(const x of item.options.filter(o=>o.type===2))option(color,x.id,name(x));}const colourField=field(t('Colour','اللون'),color);colourField.classList.add('fresh-item-option');colourField.hidden=item.product.type===3;
 const q=document.createElement('input');q.type='number';q.id='line-qty';q.min=1;q.max=20;q.step=1;q.value=1;q.required=true;q.oninput=()=>{updateLineTotal();renderMaterials();sync();};field(item.product.type===1?t('Quantity','الكمية'):t('Quantity (same measurements)','الكمية بنفس القياسات'),q).classList.add('fresh-item-option');
 if(item.product.type===1){
  const stock=document.createElement('p');stock.id='ready-stock';stock.className='small border rounded p-2 mb-0 fresh-item-section-title';el('item-fields').append(stock);
  updateReadyStock();
 }
 if(item.product.type===2&&item.fields.length){
 const category=(item.product.category||'').toLowerCase(),arabicCategory=item.product.categoryAr||'';
 const guide=document.createElement('p');guide.className='fresh-measurement-guide small border rounded p-2 mb-0';guide.dataset.measurementReference='true';
 if(category.includes('moroccan')||arabicCategory.includes('مغربي'))guide.textContent=t('Moroccan reference: record chest, waist and hip as flat garment widths in centimeters. Verify the configured measurement unit; do not enter body circumference.','مرجع مغربي: سجّل عرض الصدر والخصر والورك للثوب مفروداً بالسنتيمتر. تحقق من الوحدة ولا تدخل محيط الجسم.');
 else if(category.includes('dishdasha')||arabicCategory.includes('دشداشة'))guide.textContent=t('Kuwaiti Dishdasha: confirm measurement unit and method before cutting; record the configured neck, stitching, pocket, kali, chest strip and button details where applicable.','الدشداشة الكويتية: تحقق من الوحدة والطريقة قبل القص؛ وسجّل تفاصيل الرقبة والخياطة والجيوب والكالي وشريط الصدر والأزرار حسب الحقول.');
 else guide.textContent=t('Confirm the garment measurement method and units with the customer. Use the configured product measurements.','تحقق من طريقة القياس ووحداته مع العميل واستخدم قياسات المنتج المحددة.');
 el('item-fields').append(guide);
 }
 const numeric=item.fields.filter(m=>m.type===1);
 const moroccan=item.product.type===2&&((item.product.category||'').toLowerCase().includes('moroccan')||(item.product.categoryAr||'').includes('مغربي'));
 // The Moroccan SRS identifies chest/waist/hip as a group, not every length.
 const commonFields=numeric.filter(m=>!moroccan||/\b(chest|waist|hip|hips)\b/i.test(m.name||'')||/صدر|خصر|ورك/.test(m.nameAr||''));
 const methodDetails=document.createElement('details');methodDetails.id='individual-methods';methodDetails.className='fresh-individual-methods';
 const methodSummary=document.createElement('summary');methodSummary.id='method-summary';methodDetails.append(methodSummary);
 const methodGrid=document.createElement('div');methodGrid.className='fresh-method-grid';methodDetails.append(methodGrid);
 if(item.fields.length){const title=document.createElement('h3');title.className='fresh-item-section-title h6 mb-0';title.textContent=t('Measurements & details','القياسات والتفاصيل');el('item-fields').append(title);}
 if(commonFields.length){
 const common=document.createElement('select');common.id='common-method';
 option(common,'none',t('Not recorded','غير مسجلة'));option(common,'1',t('Body measurement','قياس الجسم'));option(common,'2',t('Flat garment measurement','قياس الثوب مفروداً'));option(common,'mixed',t('Mixed methods','طرق مختلفة'));common.options[3].disabled=true;
 const group=field(moroccan?t('Chest / waist / hip method','طريقة قياس الصدر والخصر والورك'):t('Common numeric measurement method','طريقة القياسات الرقمية المشتركة'),common);
 group.classList.add('fresh-common-method');
 const hint=document.createElement('small');hint.className='text-secondary d-block';hint.textContent=t('Sets the method only; entered values are not converted.','يحدد الطريقة فقط؛ لا يتم تحويل القيم المدخلة.');group.append(hint);
 common.onchange=()=>{for(const m of commonFields){const control=el('method-'+m.id);if(control)control.value=common.value==='none'?'':common.value;}refreshMethodSummary();};
 }
 for(const m of item.fields){const group=document.createElement('div');group.className='fresh-measurement-field';const notes=m.type===2&&/notes?|ملاحظات/i.test(m.name+' '+m.nameAr);if(notes)group.classList.add('fresh-item-notes');el('item-fields').append(group);const input=document.createElement(m.type===3?'select':notes?'textarea':'input');if(notes)input.rows=2;input.id='measurement-'+m.id;input.required=m.required;if(m.type===1){input.type='number';input.step='0.01';input.min=m.min??0;if(m.max!==null)input.max=m.max;input.value=m.suggested??'';}else if(m.type===3){option(input,'','—');for(const c of m.choices)option(input,c,c);}else input.maxLength=500;field(name(m)+' '+(m.unit||'')+(m.required?' *':''),input,group);
 if(m.type===1){const method=document.createElement('select');method.id='method-'+m.id;method.dataset.measurementMethod=String(m.id);
 option(method,'',t('Not recorded / not applicable','غير مسجلة / لا تنطبق'));
 option(method,'1',t('Body measurement','قياس الجسم'));option(method,'2',t('Flat garment measurement','قياس الثوب مفروداً'));
  method.dataset.commonMethod=String(commonFields.some(f=>f.id===m.id));
 method.onchange=refreshMethodSummary;
 field(name(m),method,methodGrid).classList.add('fresh-field-method');}
 }if(numeric.length)el('item-fields').append(methodDetails);refreshMethodSummary();updateLineTotal();renderMaterials();sync();}
 const itemDialog=el('item-dialog');
 function clearItem(){editingLine=-1;el('add-line').textContent=t('Add to cart','إضافة للسلة');++loadVersion;itemLoading=false;item=null;materialRows=null;materialFailed=false;choices.clear();customerFabric='';customerMeters='';products.value='';for(const b of productGrid.querySelectorAll('button'))b.setAttribute('aria-pressed','false');render();}
 function closeItem(){if(itemDialog.open)itemDialog.close();clearItem();}
 el('close-item').onclick=closeItem;el('cancel-item').onclick=closeItem;
 itemDialog.addEventListener('cancel',e=>{e.preventDefault();closeItem();});
 async function openItem(){if(!products.value||busy||completed||uncertain)return;el('item-product-name').textContent=products.selectedOptions[0]?.textContent||'';el('item-product-price').textContent='';el('item-error').textContent='';if(!itemDialog.open)itemDialog.showModal();await loadItem('');}
 async function loadItem(size,keep=false){
 if(itemLoading)return;
 const version=++loadVersion,id=products.value,previous=keep?item:null;
 const values=new Map(),methodsOpen=Boolean(previous&&el('individual-methods')?.open);
 if(previous){for(const m of previous.fields){const input=el('measurement-'+m.id);if(input&&(input.value!==String(m.suggested??'')||input.dataset.edited==='true'))values.set(input.id,input.value);const method=el('method-'+m.id);if(method)values.set(method.id,method.value);}for(const key of ['line-qty','line-colour']){const control=el(key);if(control)values.set(key,control.value);}}
 // Keep the current form intact until the replacement has loaded successfully.
 if(!previous){item=null;materialRows=null;materialFailed=false;choices.clear();customerFabric='';customerMeters='';render();}
 const controls=Array.from(el('item-form').querySelectorAll('#item-fields input,#item-fields select,#item-fields textarea,#material-preview input,#material-preview select')).filter(x=>!x.disabled);
 for(const control of controls)control.disabled=true;
 itemLoading=true;sync();el('item-error').textContent='';el('item-loading').textContent=t('Loading product…','جار تحميل المنتج…');
 try{
  if(!id)return;const args={id};if(size)args.sizeId=size;
  const next=await get(root.dataset.item,args);if(version!==loadVersion||!itemDialog.open)return;
  let rows=previous?materialRows:null;
  if(materialsEnabled&&next.product.type!==1&&rows===null){rows=await get(root.dataset.materials,{id:next.product.id});if(version!==loadVersion||!itemDialog.open)return;}
  item=next;materialRows=rows;materialFailed=false;render();
  for(const [key,value] of values){const control=el(key);if(control){control.value=value;if(key.startsWith('measurement-'))control.dataset.edited='true';}}
  if(methodsOpen&&el('individual-methods'))el('individual-methods').open=true;
  refreshMethodSummary();updateLineTotal();renderMaterials();
 }catch(e){if(version===loadVersion){
   if(previous){const control=el('line-size');if(control)control.value=previous.sizeId||'';message(t('Size could not be changed. Previous size and entered details are preserved. Try again.','تعذر تغيير المقاس. تم الاحتفاظ بالمقاس السابق والبيانات المدخلة. أعد المحاولة.'));}
   else message(e.message);
 }}finally{if(version===loadVersion){for(const control of controls)control.disabled=false;itemLoading=false;el('item-loading').textContent='';sync();}}
 }
 async function editLine(index){
  if(busy||completed||uncertain||itemLoading)return;
  const line=cart[index];if(!line)return;
  clearItem();
  if(!Array.from(products.options).some(o=>o.value===String(line.productId)))option(products,line.productId,line.label);
  products.value=String(line.productId);
  el('item-product-name').textContent=line.label;el('item-error').textContent='';
  itemDialog.showModal();await loadItem(line.sizeId||'');
  if(!itemDialog.open)return;if(!item||item.product.id!==line.productId){el('item-error').textContent=t('Could not reopen item. Cancel and try again.','تعذر فتح البند. ألغ وأعد المحاولة.');return;}
  editingLine=index;el('add-line').textContent=t('Update item','تحديث البند');
  if(Number(line.quotedPrice)!==Number(item.product.price))el('item-error').textContent=t('Price changed from ','تغير السعر من ')+Number(line.quotedPrice).toFixed(3)+' → '+Number(item.product.price).toFixed(3)+' KWD. '+t('Review before updating.','راجع السعر قبل التحديث.');
  el('line-qty').value=String(line.quantity);el('line-colour').value=line.colourId||'';
  const saved=new Map(line.measurements.map(m=>[m.id,m]));
  for(const m of item.fields){const v=saved.get(m.id);const control=el('measurement-'+m.id);control.value=v?.value??'';control.dataset.edited='true';const method=el('method-'+m.id);if(method)method.value=v?.method??'';}
  for(const row of materialRows||[]){const savedMaterial=line.materials?.find(m=>m.materialId===row.id);if(savedMaterial||Number(row.quantityPerPiece)>0)choices.set(row.id,String(savedMaterial?.quantity??0));}
  const fabric=line.materials?.find(m=>m.customerFabric);customerFabric=fabric?.customerFabric||'';customerMeters=fabric?String(fabric.quantity):'';
  updateReadyStock();refreshMethodSummary();updateLineTotal();renderMaterials();sync();
 }
 products.onchange=openItem;
 el('item-fields').addEventListener('input',e=>{if(e.target.id?.startsWith('measurement-'))e.target.dataset.edited='true';});
 el('item-form').onsubmit=e=>{e.preventDefault();if(!item||busy||completed||uncertain||itemLoading)return;if(editingLine<0&&cart.length>=20){message(t('Maximum 20 lines.','الحد ٢٠ بنداً'));return;}
 const qty=Number(el('line-qty').value),materials=[];
 if(item.product.type===1&&(qty>readyRemaining()||!Number.isInteger(qty)||qty<1)){message(t('Not enough ready-made stock for this order.','لا يكفي المخزون الجاهز لهذا الطلب.'));return;}
 if(materialsEnabled&&item.product.type!==1){if(!materialRows)return;
 for(const row of materialRows){const n=Number(choices.has(row.id)?choices.get(row.id):Math.round(Number(row.quantityPerPiece)*1000)*qty/1000);
 if(!Number.isFinite(n)||n<0||Math.abs(n*1000-Math.round(n*1000))>0.000001||(row.unit!==1&&!Number.isInteger(n))){message(t('Invalid material quantity.','كمية مواد غير صالحة'));return;}if(n>0)materials.push({materialId:row.id,customerFabric:null,quantity:n});}
 if(customerFabric.trim()||customerMeters){const n=Number(customerMeters);if(!customerFabric.trim()||!Number.isFinite(n)||n<=0||Math.abs(n*1000-Math.round(n*1000))>0.000001){message(t('Enter customer fabric description and metres.','أدخل وصف القماش وطوله'));return;}materials.push({materialId:null,customerFabric:customerFabric.trim(),quantity:n});}
 if(materials.length>50){message(t('Maximum 50 materials per item.','الحد ٥٠ مادة'));return;}}
 const measurements=item.fields.map(m=>{const value=el('measurement-'+m.id).value.trim(),method=m.type===1?el('method-'+m.id)?.value:'';
 return {id:m.id,value,...(method?{method:Number(method)}:{})};}).filter(m=>m.value);
 if(editingLine>=0&&Number(cart[editingLine].quotedPrice)!==Number(item.product.price)&&!window.confirm(t('Accept the changed item price?','هل توافق على سعر البند الجديد؟')))return;
 const line={productId:item.product.id,quantity:Number(el('line-qty').value),sizeId:Number(el('line-size').value)||null,colourId:Number(el('line-colour').value)||null,quotedPrice:item.product.price,measurements,materials:materials.length?materials:null,label:name(item.product),displaySize:el('line-size').value?el('line-size').selectedOptions[0]?.textContent:'',displayColour:el('line-colour').value?el('line-colour').selectedOptions[0]?.textContent:''};const added=editingLine<0;if(added)cart.push(line);else cart[editingLine]=line;closeItem();invalidateQuote();drawCart(added);};
 const bookingForm=el('book-form');
 function payloadForm(){const form=new FormData(bookingForm);form.set('channel',channel.value);form.set('customerId',customer.value);form.set('payload',JSON.stringify(cart.map(({label,displaySize,displayColour,...line})=>line)));return form;}
 const checkoutMethod=el('checkout-method'),checkoutAmount=el('checkout-amount'),checkoutTendered=el('checkout-tendered'),checkoutReference=el('checkout-reference');
 const fils=value=>Math.round(Number(value)*1000),money=n=>(n/1000).toFixed(3)+' KWD';
 function validCheckout(){
  if(!quoteData||!checkoutMethod.value)return false;
  if(checkoutMethod.value==='0')return true;
  const amount=fils(checkoutAmount.value),total=fils(quoteData.grandTotal);
  return checkoutAmount.checkValidity()&&Number.isFinite(amount)&&amount>0&&amount<=total&&(checkoutMethod.value==='1'?checkoutTendered.checkValidity()&&Number.isFinite(fils(checkoutTendered.value))&&fils(checkoutTendered.value)>=amount:!!checkoutReference.value.trim());
 }
 function checkoutSync(){
  const method=checkoutMethod.value,total=fils(quoteData?.grandTotal??0),amount=method==='0'?0:fils(checkoutAmount.value);
  el('checkout-paid-fields').hidden=!method||method==='0';el('checkout-cash-fields').hidden=method!=='1';el('checkout-reference-fields').hidden=method==='1';
  const locked=busy||completed||uncertain;
  checkoutAmount.disabled=locked||!method||method==='0';
  checkoutTendered.disabled=locked||method!=='1';
  checkoutReference.disabled=locked||!method||method==='0'||method==='1';
  el('checkout-half').setAttribute('aria-pressed',String(!!method&&method!=='0'&&amount===Math.max(1,Math.round(total/2))&&amount!==total));
  el('checkout-full').setAttribute('aria-pressed',String(!!method&&method!=='0'&&amount===total));
  el('checkout-balance').textContent=Number.isFinite(amount)&&amount>=0&&amount<=total?money(total-amount):'—';
  const cash=fils(checkoutTendered.value);el('checkout-change').textContent=Number.isFinite(cash)&&Number.isFinite(amount)&&cash>=amount?money(cash-amount):'—';sync();
 }
 function presetCheckout(n){checkoutAmount.value=(n/1000).toFixed(3);checkoutTendered.value=checkoutAmount.value;checkoutSync();}
 checkoutMethod.onchange=()=>{checkoutReference.value='';if(quoteData&&checkoutMethod.value)presetCheckout(checkoutMethod.value==='0'?0:fils(quoteData.grandTotal));else checkoutSync();};
 checkoutAmount.oninput=()=>{checkoutTendered.value=checkoutAmount.value;checkoutSync();};checkoutTendered.oninput=checkoutReference.oninput=checkoutSync;
 el('checkout-half').onclick=()=>presetCheckout(Math.max(1,Math.round(fils(quoteData.grandTotal)/2)));el('checkout-full').onclick=()=>presetCheckout(fils(quoteData.grandTotal));
 bookingForm.addEventListener('input',e=>{if(!e.target.closest('#checkout-payment')&&!busy&&!uncertain)invalidateQuote();});
 async function requestQuote(open){
  if(busy||completed||uncertain||!cart.length||!customer.value||!channel.value)return;
  // Delivery preview is independent of values left in the payment popup.
  const invalidDelivery=Array.from(el('order-details-dialog').querySelectorAll('input,select,textarea')).find(x=>!x.checkValidity());
  if(invalidDelivery){el('cart-delivery-date').textContent=t('Complete delivery details','أكمل تفاصيل التسليم');if(open){el('order-details-dialog').showModal();invalidDelivery.reportValidity();}return;}
  clearTimeout(quoteTimer);const form=payloadForm();form.set('preview','true');const signature=JSON.stringify(Array.from(form.entries()));
  if(open&&quote&&quoteSignature===signature){el('delivery-quote-dialog').showModal();return;}
  const version=++quoteVersion;el('cart-delivery-date').textContent=t('Calculating…','جار الحساب…');
  try{
   const response=await fetch(bookingForm.action,{method:'POST',body:form,credentials:'same-origin'});
   if(version!==quoteVersion||busy||completed||uncertain)return;
   if(!response.ok){
    const plain=response.headers.get('content-type')?.includes('text/plain');
    const error=response.status===403?t('Booking permission denied. Ask the administrator.','لا توجد صلاحية للحجز. راجع المسؤول.'):plain&&(response.status===400||response.status===409||response.status===412)?await response.text():t('Delivery calculation failed. Retry or ask the administrator.','تعذر حساب موعد التسليم. أعد المحاولة أو راجع المسؤول.');
    if(version!==quoteVersion)return;
    el('cart-delivery-date').textContent=t('Date unavailable — review order','الموعد غير متاح — راجع الطلب');message(error);return;
   }
   const preview=await response.json(),current=payloadForm();current.set('preview','true');
   if(version!==quoteVersion||signature!==JSON.stringify(Array.from(current.entries())))return;
   if(!preview.quote||!Array.isArray(preview.lineDates)||preview.lineDates.length!==cart.length)throw Error('Invalid preview');
   quote=preview.quote;quoteData=preview;quoteSignature=signature;el('cart-delivery-date').textContent=preview.deliveryDate;
   el('delivery-quote-summary').textContent=t('Order delivery: ','تسليم الطلب: ')+preview.deliveryDate+'\n'+preview.lineDates.map(x=>cart[x.lineIndex].label+': '+x.deliveryDate+' · '+(x.tailorId?(ar?(x.tailorNameAr||x.tailorName):x.tailorName):t('No tailoring required','لا يحتاج إلى خياطة'))).join('\n')+'\n'+t('Subtotal: ','المجموع الفرعي: ')+Number(preview.subtotal).toFixed(3)+' KWD\n'+t('Shipping: ','الشحن: ')+Number(preview.shippingCharge).toFixed(3)+' KWD\n'+t('Total: ','الإجمالي: ')+Number(preview.grandTotal).toFixed(3)+' KWD';
   checkoutMethod.value='';presetCheckout(fils(preview.grandTotal));el('delivery-quote').hidden=false;result.textContent='';el('quote-result').textContent='';
   if(open&&!el('delivery-quote-dialog').open)el('delivery-quote-dialog').showModal();
  }catch{if(version===quoteVersion){el('cart-delivery-date').textContent=t('Date unavailable — retry','الموعد غير متاح — أعد المحاولة');message(t('Delivery preview unavailable; retry.','تعذر عرض الموعد، أعد المحاولة.'));}}
 }
 el('preview-delivery').onclick=()=>requestQuote(true);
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
  cart=[];selectedCustomer=null;customer.replaceChildren();customer.disabled=false;
  closeCustomerResults();searchInput.value='';customerStatus.textContent='';
  el('selected-customer-name').textContent=t('No customer selected','لم يتم اختيار عميل');
  el('selected-customer-mobile').textContent='';
  const history=el('pos-customer-history');if(history)history.hidden=true;
  channel.value='';fulfillment.value='1';
  deliveryFields();invalidateQuote();checkoutSync();
 }
 function finishBooking(paymentMessage,{paymentRejected=false}={}){
  completed=true;uncertain=false;frozenPayment=null;el('delivery-quote-dialog').close();
  const pay=el('booking-payment');pay.href=new URL(pay.href,location.href).pathname+'?invoice='+encodeURIComponent(bookedOrder.invoiceNumber);pay.hidden=!paymentRejected;
  showReceipt(!paymentRejected);
  message(t('Booked: ','تم الحفظ: ')+bookedOrder.invoiceNumber+'\n'+t('Delivery: ','التسليم: ')+bookedOrder.deliveryDate+'\n'+paymentMessage);
  if(!paymentRejected)resetCheckout();
 }
 async function sendCheckoutPayment(){
  if(!frozenPayment||!bookedOrder)return;
  uncertain=true;el('checkout-retry').hidden=true;
  const payload=new FormData();for(const [key,value] of Object.entries(frozenPayment))payload.set(key,value);payload.set('orderId',bookedOrder.id);
  try{
   const response=await fetch(root.dataset.collect,{method:'POST',body:payload,credentials:'same-origin'});
   if(response.status===400){const error=await response.text();finishBooking(t('Order saved; payment rejected. Review this invoice: ','تم حفظ الطلب؛ تعذر الدفع. راجع الفاتورة: ')+error,{paymentRejected:true});return;}
   if(response.status===409){finishBooking(t('Order saved. Payment conflict: review the recorded payments before collecting again.','تم حفظ الطلب. تعارض في الدفع: راجع الدفعات المسجلة قبل التحصيل مجدداً.'),{paymentRejected:true});return;}
   if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error('Unknown payment result');
   const paid=await response.json();if(!paid.transactionId)throw Error('Unknown payment result');
   const outstanding=Number(paid.outstanding);
   finishBooking(t('Payment recorded. Outstanding: ','تم تسجيل الدفعة. المتبقي: ')+outstanding.toFixed(3)+' KWD');
  }catch{closeReceiptTab();el('checkout-retry').hidden=false;message(t('Order saved: ','تم حفظ الطلب: ')+bookedOrder.invoiceNumber+' — '+t('Payment result unknown. Retry the same payment only.','نتيجة الدفع غير معروفة. أعد نفس الدفعة فقط.'));}
 }
 el('checkout-retry').onclick=async()=>{if(busy||!frozenPayment)return;reserveReceiptTab();busy=true;sync();try{await sendCheckoutPayment();}finally{busy=false;drawCart();}};
 el('book-form').onsubmit=async e=>{
  e.preventDefault();if(busy||completed||!cart.length||!customer.value||(!uncertain&&(!quote||!validCheckout())))return;
  reserveReceiptTab();busy=true;uncertain=true;customer.disabled=true;quoteVersion++;clearTimeout(quoteTimer);drawCart();
  if(!frozenBooking){
   frozenBooking=payloadForm();frozenBooking.set('confirmedQuote',quote);
   if(checkoutMethod.value!=='0'){frozenPayment={requestKey:root.dataset.paymentKey,amount:checkoutAmount.value,method:checkoutMethod.value,tendered:checkoutMethod.value==='1'?checkoutTendered.value:'',reference:checkoutMethod.value==='1'?'':checkoutReference.value.trim(),__RequestVerificationToken:frozenBooking.get('__RequestVerificationToken')};}
  }
  for(const control of e.target.querySelectorAll('select,input:not([type=hidden]),textarea,#checkout-half,#checkout-full'))control.disabled=true;
  try{
   const response=await fetch(e.target.action,{method:'POST',body:frozenBooking,credentials:'same-origin'});
   if(!response.ok){
    closeReceiptTab();
    if(response.status===400||response.status===412){uncertain=false;el('delivery-quote-dialog').close();customer.disabled=false;frozenBooking=null;frozenPayment=null;for(const control of e.target.querySelectorAll('select,input:not([type=hidden]),textarea,#checkout-half,#checkout-full'))control.disabled=false;deliveryFields();busy=false;checkoutSync();invalidateQuote();}
    message(await response.text());return;
   }
   if(!response.headers.get('content-type')?.includes('application/json'))throw Error('Unknown booking result');
   bookedOrder=await response.json();if(!bookedOrder.invoiceNumber||!bookedOrder.id)throw Error('Unknown booking result');
   completed=true;
   if(frozenPayment)await sendCheckoutPayment();
   else finishBooking(t('Unpaid: ','غير مدفوع: ')+Number(bookedOrder.grandTotal).toFixed(3)+' KWD');
  }catch{closeReceiptTab();message(t('Connection interrupted. Retry same booking without changing cart.','انقطع الاتصال. أعد المحاولة بنفس السلة.'));}
  finally{busy=false;drawCart();}
 };
 window.addEventListener('beforeunload',e=>{if(uncertain||(!completed&&(cart.length||itemDialog.open))){e.preventDefault();e.returnValue='';}});
 drawCart();initialiseCatalogue();
})();
