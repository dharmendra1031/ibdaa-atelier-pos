(() => {
 for(const input of document.querySelectorAll('[data-filter-rows]')){
  const rows=Array.from(document.querySelectorAll(input.dataset.filterRows));
  const filter=()=>{const term=input.value.trim().toLocaleLowerCase();for(const row of rows)row.hidden=!!term&&!row.textContent.toLocaleLowerCase().includes(term);};
  input.addEventListener('input',filter);filter();
 }
})();
