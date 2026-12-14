(() => {
    "use strict";
    const ar=document.documentElement.lang==="ar";
    for(const root of document.querySelectorAll("[data-single-image]")){
        const input=root.querySelector("[data-single-image-input]"), preview=root.querySelector("[data-single-image-preview]"), remove=root.querySelector("[data-remove-image]");
        const existing=preview.getAttribute("src");
        let objectUrl=null;
        function show(src){
            if(objectUrl){URL.revokeObjectURL(objectUrl);objectUrl=null;}
            if(src){preview.src=src;preview.hidden=false;}else{preview.removeAttribute("src");preview.hidden=true;}
        }
        input.addEventListener("change",()=>{
            input.setCustomValidity("");
            const file=input.files[0];
            if(!file){show(remove?.checked?null:existing);return;}
            if(file.size<=0||file.size>5*1024*1024||!["image/jpeg","image/png","image/webp"].includes(file.type)){
                input.setCustomValidity(ar?"اختر صورة صالحة حتى ٥ ميغابايت.":"Choose a JPG, PNG or WebP image up to 5 MB.");
                show(remove?.checked?null:existing);input.reportValidity();return;
            }
            if(remove)remove.checked=false;
            const url=URL.createObjectURL(file);show(url);objectUrl=url;
        });
        remove?.addEventListener("change",()=>{if(remove.checked){input.value="";input.setCustomValidity("");show(null);}else show(existing);});
    }
})();
