const packingPage='Подготовка и упаковка';
async function openPacking(request){
 await refresh(packingPage);
 const existing=document.querySelector('[data-request="'+request+'"]');
 if(existing){existing.click();return}
 const input=document.querySelector('#packing [name=request]');
 if(!input||![...input.options].some(o=>o.value===String(request))){
  notice('Для этой заявки нет заказа на подготовку.');return;
 }
 input.value=request;
 input.dispatchEvent(new Event('input',{bubbles:true}));
 input.focus();
}
async function showPacking(box,s){
 const {orders,products}=await api('packing');
 if(!box.isConnected)return;
 const receiver=s.role==='operator', keeper=s.role==='keeper';
 const groups=new Map();
 for(const place of s.cargo){
  if(!groups.has(place.request_id))groups.set(place.request_id,[]);
  groups.get(place.request_id).push(place);
 }
 const available=[];
 for(const [id,places] of groups){
  if(orders.some(o=>o.request_id===id)||places.some(c=>['Отгружено','Зона погрузки'].includes(c.status)))continue;
  const c=places[0];
  available.push({id,name:c.tracking+' · '+c.customer+' · '+c.destination});
 }
 const fmt=x=>Number(x).toLocaleString('ru-RU',{maximumFractionDigits:6});
 function cargo(id){
  const places=groups.get(id)||[];
  return places.map(p=>'№'+p.seq+' '+esc(p.description)+' · '+esc(p.packing)).join('<br>');
 }
 function action(o){
  if(receiver&&o.status==='Новый')
   return button('В производство',"packingAction('startPacking',"+o.id+")")+'<br>'+
          button('Удалить',"packingAction('deletePacking',"+o.id+")");
  if(keeper&&o.status==='В производстве')
   return button('Завершить упаковку',"packingAction('finishPacking',"+o.id+")");
  return '';
 }
 const rows=orders.map(o=>[
  '№'+o.id+' · '+esc(o.tracking)+'<br>'+esc(o.customer)+'<br><small>'+esc(o.warehouse)+'</small>',
  esc(o.product)+' × '+o.quantity+'<br>'+'<button type="button" data-request="'+o.request_id+'">Груз и расчёт</button>',
  money(o.total),esc(o.status)+(o.document?'<br><small>Заказ на производство №'+o.document+'</small>':''),
  action(o)
 ]);
 const form='<form id="packing"><h2>Новый заказ</h2><div class="row">'+
  select('Заявка и клиент','request',available)+select('Изделие','product',products)+
  field('Количество изделий','quantity','2','type="number" min="1" max="2147483647" step="1" required')+
  '<button class="primary">Сохранить заказ</button></div><p id="packing-summary"></p></form>';
 box.innerHTML=(receiver?(available.length?form:'<p>Нет свободных заявок. Сначала примите груз в разделе «Новая заявка».</p>'):'')+
  '<div class="row"><h2>Заказы на подготовку и упаковку</h2>'+button('Обновить','refresh()')+'</div>'+
  table('Заказ и заявка|Изделие|Себестоимость изделий|Статус|Действие',rows);
 box.querySelectorAll('[data-request]').forEach(btn=>btn.onclick=()=>{
  const o=orders.find(row=>row.request_id===Number(btn.dataset.request));
  const id=o.id;
  const places=groups.get(o.request_id)||[];
  popup('<h2>Заказ №'+id+' · '+esc(o.tracking)+'</h2><p>'+esc(o.customer)+' · '+esc(o.warehouse)+'</p>'+
   '<p>'+cargo(o.request_id)+'</p><p>Обработка груза по заявке: '+money(places.reduce((sum,c)=>sum+Number(c.cost),0))+'</p>'+
   '<h2>'+esc(o.product)+'</h2><p>Материалы на единицу: '+fmt(o.material_cost)+' ₽<br>Работы на единицу: '+fmt(o.operation_cost)+' ₽</p>'+
   '<p>Себестоимость '+o.quantity+' шт.: <b>'+money(o.total)+'</b></p>'+
   (o.document?'<p>Заказ на производство №'+o.document+' от '+esc(o.launch_date.slice(0,10))+'<br>'+esc(o.department)+'</p>':'')+
   button('Закрыть','closeDialog()'));
 });
 const f=box.querySelector('form');
 if(!f)return;
 function preview(){
  const product=products.find(p=>p.id===Number(f.elements.product.value));
  const places=groups.get(Number(f.elements.request.value));
  const q=f.elements.quantity.valueAsNumber;
  const total=(Math.round(product.material_cost*1e6)+Math.round(product.operation_cost*1e6))*q;
  f.querySelector('#packing-summary').innerHTML=cargo(places[0].request_id)+'<br>'+
   'Материалы на единицу: '+fmt(product.material_cost)+' ₽ · Работы: '+fmt(product.operation_cost)+' ₽<br>'+
   'Себестоимость изделий: <b>'+(f.elements.quantity.validity.valid?money(Math.round(total/10000)/100):'-')+'</b>';
 }
 f.oninput=preview;preview();
 f.save=async data=>{
  await api('createPacking',data);await refresh(packingPage);notice('Заказ сохранён');
 };
}
async function packingAction(action,order){
 if(action==='deletePacking'&&!confirm('Удалить новый заказ №'+order+'? Складская заявка сохранится.'))return;
 await api(action,{order});await refresh(packingPage);
 notice(({startPacking:'Заказ передан на участок подготовки и упаковки',deletePacking:'Заказ удалён',finishPacking:'Упаковка завершена'})[action]);
}
