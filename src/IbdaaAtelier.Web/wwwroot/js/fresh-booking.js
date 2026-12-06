(() => {
 const root=document.getElementById('fresh-booking'); if(!root)return;
 const ar=root.dataset.ar==='true', t=(en,a)=>ar?a:en, el=id=>document.getElementById(id);
 let item=null, materialRows=null, materialFailed=false, cart=[], busy=false, completed=false, uncertain=false, loadVersion=0;
 const result=el('booking-result'), customer=el('customer-list'), products=el('product-list');
 const message=x=>result.textContent=x, name=x=>ar?(x.nameAr||x.name):x.name;
 function option(select,value,label){const o=document.createElement('option');o.value=value;o.textContent=label;select.append(o);}
 async function get(url,args){const r=await fetch(url+'?'+new URLSearchParams(args),{credentials:'same-origin'});if(!r.ok||!r.headers.get('content-type')?.includes('application/json'))throw Error(t('Request failed; reload or sign in.','تعذر الطلب'));return r.json();}
 function sync(){el('book-submit').disabled=busy||completed||!cart.length||!customer.value;el('add-line').disabled=busy||completed||uncertain||!item;}
 function drawCart(){const body=el('cart-lines');body.replaceChildren();let total=0;
 cart.forEach((line,i)=>{const tr=document.createElement('tr');for(const s of [line.label,line.quantity,(line.quantity*line.quotedPrice).toFixed(3)]){const td=document.createElement('td');td.textContent=s;tr.append(td);}const td=document.createElement('td'),btn=document.createElement('button');btn.type='button';btn.className='btn btn-sm btn-outline-danger';btn.textContent=t('Remove','حذف');btn.disabled=busy||completed||uncertain;btn.onclick=()=>{cart.splice(i,1);drawCart();};td.append(btn);tr.append(td);body.append(tr);total+=line.quantity*line.quotedPrice;});el('cart-total').textContent=total.toFixed(3);sync();}
 customer.onchange=sync;
 el('find-customer').onclick=async()=>{if(busy||completed||uncertain)return;try{const rows=await get(root.dataset.customers,{search:el('customer-search').value});customer.replaceChildren();option(customer,'',t('Select customer','اختر العميل'));for(const x of rows)option(customer,x.id,name(x)+' — '+x.mobile);sync();}catch(e){message(e.message);}};
 el('find-product').onclick=async()=>{if(busy||completed||uncertain)return;try{const rows=await get(root.dataset.products,{search:el('product-search').value});products.replaceChildren();option(products,'',t('Select product','اختر المنتج'));for(const x of rows)option(products,x.id,x.code+' — '+name(x));++loadVersion;item=null;materialRows=null;materialFailed=false;render();}catch(e){message(e.message);}};
 function field(label,control){const wrap=document.createElement('div');wrap.className='mb-2';const l=document.createElement('label');l.textContent=label;control.className='form-control';l.append(control);wrap.append(l);el('item-fields').append(wrap);}
 function renderMaterials(){
 const box=el('material-preview');box.replaceChildren();if(!item||item.product.type===1)return;
 const p=document.createElement('p');p.className='small mb-1';
 if(materialRows===null){p.textContent=materialFailed?t('Material availability unavailable.','تعذر عرض توفر المواد'):t('Loading material suggestions…','جار تحميل المواد');box.append(p);return;}
 p.textContent=t('Suggested shop materials — planning only, not reserved or deducted.','مواد المحل المقترحة للتخطيط فقط، دون حجز أو خصم.');box.append(p);
 if(!materialRows.length){const empty=document.createElement('p');empty.className='small';empty.textContent=t('No material suggestions configured.','لا توجد مواد مقترحة');box.append(empty);return;}
 const qty=Number(el('line-qty')?.value);
 if(!Number.isInteger(qty)||qty<1||qty>20)return;
 const table=document.createElement('table');table.className='table table-sm small';const head=table.createTHead().insertRow();
 for(const label of [t('Material','المادة'),t('Suggested total','الإجمالي المقترح'),t('Current stock','المخزون الحالي')]){const th=document.createElement('th');th.textContent=label;head.append(th);}
 const body=table.createTBody();for(const row of materialRows){const tr=body.insertRow(),unit=row.unit===1?t('m','متر'):row.unit===2?t('pcs','قطعة'):t('spool','بكرة');
 const needed=Math.round(Number(row.quantityPerPiece)*1000)*qty,available=Math.round(Number(row.available)*1000);
 for(const value of [row.code+' — '+name(row)+' '+(ar?(row.colourAr||row.colour||''):(row.colour||'')),(needed/1000).toFixed(3)+' '+unit,(available/1000).toFixed(3)+' '+unit])tr.insertCell().textContent=value;
 if(needed>available){tr.className='table-warning';tr.cells[2].append(' — '+t('Shortage','نقص'));}
 }box.append(table);
 }
 function render(){el('item-fields').replaceChildren();if(!item){renderMaterials();sync();return;}
 const size=document.createElement('select');size.id='line-size';option(size,'',t('No size','بدون مقاس'));if(item.product.type!==3){for(const x of item.options.filter(o=>o.type===1))option(size,x.id,name(x));}
 size.value=item.sizeId||'';size.onchange=()=>loadItem(size.value);field(t('Size','المقاس'),size);
 const color=document.createElement('select');color.id='line-colour';option(color,'',t('No colour','بدون لون'));if(item.product.type!==3){for(const x of item.options.filter(o=>o.type===2))option(color,x.id,name(x));}field(t('Colour','اللون'),color);
 const q=document.createElement('input');q.type='number';q.id='line-qty';q.min=1;q.max=20;q.value=1;q.required=true;q.oninput=renderMaterials;field(t('Quantity (same measurements)','الكمية بنفس القياسات'),q);
 for(const m of item.fields){const input=document.createElement(m.type===3?'select':'input');input.id='measurement-'+m.id;input.required=m.required;if(m.type===1){input.type='number';input.step='0.01';input.min=m.min??0;if(m.max!==null)input.max=m.max;input.value=m.suggested??'';}else if(m.type===3){option(input,'','—');for(const c of m.choices)option(input,c,c);}else input.maxLength=500;field(name(m)+' '+(m.unit||'')+(m.required?' *':''),input);}renderMaterials();sync();}
 async function loadItem(size){const version=++loadVersion;item=null;materialRows=null;materialFailed=false;render();try{if(!products.value){render();return;}const args={id:products.value};if(size)args.sizeId=size;const next=await get(root.dataset.item,args);if(version===loadVersion){item=next;render();if(next.product.type!==1){try{const rows=await get(root.dataset.materials,{id:next.product.id});if(version===loadVersion){materialRows=rows;renderMaterials();}}catch{if(version===loadVersion){materialFailed=true;renderMaterials();}}}}}catch(e){if(version===loadVersion)message(e.message);}}
 products.onchange=()=>loadItem('');
 el('item-form').onsubmit=e=>{e.preventDefault();if(!item||busy||completed||uncertain)return;if(cart.length>=20){message(t('Maximum 20 lines.','الحد ٢٠ بنداً'));return;}
 const measurements=item.fields.map(m=>({id:m.id,value:el('measurement-'+m.id).value.trim()})).filter(m=>m.value);
 cart.push({productId:item.product.id,quantity:Number(el('line-qty').value),sizeId:Number(el('line-size').value)||null,colourId:Number(el('line-colour').value)||null,quotedPrice:item.product.price,measurements,label:name(item.product)});drawCart();};
 el('book-form').onsubmit=async e=>{e.preventDefault();if(busy||completed||!cart.length||!customer.value)return;busy=true;uncertain=true;customer.disabled=true;drawCart();const form=new FormData(e.target);form.set('customerId',customer.value);form.set('payload',JSON.stringify(cart.map(({label,...line})=>line)));try{
 const response=await fetch(e.target.action,{method:'POST',body:form,credentials:'same-origin'});if(!response.ok){if(response.status===400){uncertain=false;customer.disabled=false;}message(await response.text());return;}if(!response.headers.get('content-type')?.includes('application/json'))throw Error(t('Booking result unknown; retry same cart.','أعد المحاولة بنفس السلة'));
 const order=await response.json();if(!order.invoiceNumber)throw Error(t('Booking result unknown; retry same cart.','أعد المحاولة بنفس السلة'));completed=true;const pay=el('booking-payment');pay.href+='?invoice='+encodeURIComponent(order.invoiceNumber);pay.hidden=false;message(t('Booked: ','تم الحفظ: ')+order.invoiceNumber+'\n'+t('Delivery: ','التسليم: ')+order.deliveryDate+'\n'+t('Unpaid: ','غير مدفوع: ')+Number(order.grandTotal).toFixed(3)+' KWD');
 }catch(e){message(t('Connection interrupted. Retry same booking without changing cart.','انقطع الاتصال. أعد المحاولة بنفس السلة.'));}finally{busy=false;drawCart();}};
 drawCart();
})();
