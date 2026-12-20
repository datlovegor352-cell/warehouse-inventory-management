const $=s=>document.querySelector(s), main=$('main'), dialog=$('dialog');
const roles={operator:'Приёмщик',keeper:'Кладовщик',manager:'Начальник склада',admin:'Администратор'};
const esc=s=>String(s??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
const values=form=>Object.fromEntries(new FormData(form));
const opts=(list,id)=>list.map(x=>'<option value="'+esc(x.id)+'" '+(id==x.id?'selected':'')+'>'+esc(x.name)+'</option>').join('');
const select=(label,key,list,id)=>'<label>'+label+'<select required name="'+key+'">'+opts(list,id)+'</select></label>';
const field=(label,key,val='',attr='required')=>'<label>'+label+'<input name="'+key+'" value="'+esc(val)+'" '+attr+'></label>';
const button=(text,action,style='')=>'<button type="button" class="'+style+'" onclick="'+action+'">'+esc(text)+'</button>';
const table=(heads,rows)=>'<div class="table"><table><thead><tr>'+heads.split('|').map(h=>'<th>'+h+'</th>').join('')+'</tr></thead><tbody>'+rows.map(r=>'<tr>'+r.map(x=>'<td>'+x+'</td>').join('')+'</tr>').join('')+'</tbody></table>'+(rows.length?'':'<p style="padding-left:16px">Нет записей</p>')+'</div>';
const money=x=>Number(x).toLocaleString('ru-RU',{style:'currency',currency:'RUB'});
const date=x=>x.replace('T',' ').slice(0,19);
let state,page,timeout;
function notice(text){
 const box=$('#message');
 (dialog.open?dialog:document.body).append(box);
 box.textContent=text;box.hidden=false;clearTimeout(timeout);timeout=setTimeout(()=>box.hidden=true,6500);
}
function closeDialog(){document.body.append($('#message'));dialog.close();dialog.replaceChildren()}
function popup(html){
 closeDialog(); dialog.innerHTML=html;dialog.showModal();
}
async function api(action,data={}){
 const res=await fetch('/warehouse-api/'+action,{method:'POST',headers:{'Content-Type':'application/json','X-Warehouse':'1'},body:JSON.stringify(data)});
 const body=await res.text();
 if(res.status===401){login();throw Error('Войдите в систему')}
 if(!res.ok)throw Error(body.startsWith('{')?(JSON.parse(body).error||JSON.parse(body).message):'Проверьте доступ и подключение к серверу');
 return body?JSON.parse(body):{};
}
window.onunhandledrejection=e=>notice(e.reason.message);
document.addEventListener('submit',async e=>{
 e.preventDefault();
 const form=e.target;
 if(form.busy)return;
 form.busy=true;
 try{await form.save(values(form),e.submitter?.value)}finally{form.busy=false}
});
function login(){
 closeDialog();state=null;page=null;
 $('nav').innerHTML='';$('#who').textContent='';$('#exit').hidden=true;
 main.innerHTML='<form id="login"><h1>Вход в систему</h1>'+field('Логин','login')+field('Пароль','password','','type="password" required')+
 '<p>Соберите рисунок по образцу справа.</p><div class="row"><div id="puzzle"></div><img src="puzzle.svg" width="82" height="82" style="flex:none" alt="Образец"></div><button class="primary">Войти</button></form>';
 const form=$('#login');
 const submit=form.querySelector('button.primary');
 const renew=document.createElement('button');
 renew.type='button';renew.textContent='Новый пазл';renew.className='renew';
 form.insertBefore(renew,submit);
 let pieces=[],first=null;
 function paint(){
  const grid=form.querySelector('#puzzle');
  grid.replaceChildren();
  pieces.forEach(({source},i)=>{
   const tile=document.createElement('button');
   tile.type='button';tile.className='tile';
   tile.setAttribute('aria-label','Фрагмент '+(i+1));
   tile.style.backgroundPosition=(-70*(source%2))+'px '+(-70*Math.floor(source/2))+'px';
   tile.onclick=()=>{
    if(form.busy||renew.disabled)return;
    if(first===null){first=i;tile.classList.add('selected');return}
    [pieces[i],pieces[first]]=[pieces[first],pieces[i]];first=null;paint();
   };
   grid.append(tile);
  });
 }
 async function loadPuzzle(){
  first=null;pieces=[];paint();submit.disabled=renew.disabled=true;
  try{
   const res=await fetch('/api/puzzle',{cache:'no-store'});
   if(!res.ok)throw Error('Не удалось получить пазл. Нажмите «Новый пазл».');
   pieces=(await res.json()).pieces;paint();submit.disabled=false;
  }finally{renew.disabled=false}
 }
 renew.onclick=loadPuzzle;
 form.save=async data=>{
  if(submit.disabled)return;
  submit.disabled=renew.disabled=true;
  try{await api('login',{...data,pieces:pieces.map(p=>p.id)})}
  catch(e){notice(e.message);await loadPuzzle();return}
  await refresh();notice('Вы успешно авторизовались');
 };
 loadPuzzle();
}
$('#exit').onclick=async()=>{await api('logout');login()};
const menus={operator:['Заявки','Новая заявка','Подготовка и упаковка','Клиенты'],keeper:['Грузы','Подготовка и упаковка','Места хранения'],manager:['Обзор складов','Грузы','Подготовка и упаковка','Места хранения','Нормы и затраты'],admin:['Пользователи','Входы']};
async function refresh(next=page){
 state=await api('state');
 closeDialog();
 const s=state;
 $('#exit').hidden=false;
 $('#who').textContent=(s.name.startsWith(roles[s.role])?roles[s.role]:s.name+' · '+roles[s.role])+(['keeper','operator'].includes(s.role)?' · '+s.warehouses[0].name:'');
 const items=menus[s.role];
 page=items.includes(next)?next:items[0];
 $('nav').innerHTML=items.map((x,i)=>button(x,'navigate('+i+')',x===page?'active':'')).join('');
 main.innerHTML='<h1>'+page+'</h1><div id="content"></div>';
 const box=$('#content');
 switch(page){
 case 'Подготовка и упаковка':await showPacking(box,s);break;
 case 'Новая заявка':newRequest(box);break;
 case 'Клиенты':box.innerHTML=button('Импортировать customers.json','importClients()')+'<p></p>'+table('Клиент|ИНН|Телефон|Адрес',s.customers.map(c=>[c.name,c.inn,c.phone,c.address].map(esc)));break;
 case 'Заявки':case 'Грузы':listCargo(box);break;
 case 'Обзор складов':
 box.innerHTML=table('Склад|Всего мест|Занято|Свободно|Загрузка|Груз, м³|Активные заявки',s.load.map(w=>[esc(w.name),w.capacity,w.occupied,w.free,w.pct+'%',w.volume,new Set(s.cargo.filter(c=>c.warehouse_id===w.id&&c.status!=='Отгружено').map(c=>c.request_id)).size]));break;
 case 'Места хранения':
 box.innerHTML=(s.role==='manager'?'<form class="row">'+select('Склад','wh',s.warehouses)+field('Зона','zone')+field('Уникальный код места','code')+'<button>Добавить место</button></form>':'')+table('Склад|Зона|Место хранения|Груз',s.places.map(p=>[esc(s.warehouses.find(w=>w.id===p.warehouse_id).name),esc(p.zone),esc(p.code),esc(s.cargo.find(c=>c.id===p.cargo)?.tracking||'Свободно')]));
 if(box.querySelector('form'))box.querySelector('form').save=d=>save('place',d);break;
 case 'Нормы и затраты':
 box.innerHTML='<p>Тариф общий для всех типов груза. Норма задаётся на одно грузовое место.</p>'+table('Тип груза|Статья|Единица|Тариф, ₽|Норма|',s.norms.map((n,i)=>[esc(n.kind),esc(n.name),esc(n.unit),n.rate,n.qty,button('Изменить','norm('+i+')')]));break;
 case 'Пользователи':
 box.innerHTML=button('Добавить пользователя','userForm()','primary')+'<p></p>'+table('Логин|ФИО|Роль|Склад|Доступ|',s.users.map(u=>[esc(u.login),esc(u.full_name),roles[u.role],esc(s.warehouses.find(w=>w.id===u.warehouse_id).name),u.outcome==='block'?'Заблокирован':'Разрешён',u.id===s.id?'':button('Изменить','userForm('+u.id+')')]));break;
 case 'Входы':box.innerHTML=table('Время|Логин|Результат',s.attempts.map(a=>[date(a.happened),esc(a.login),({fail:'Ошибка',ok:'Успешно',block:'Блокировка',unlock:'Разблокировка'})[a.outcome]]));break;
 }
}
function navigate(i){return refresh(menus[state.role][i])}
async function save(action,data){await api(action,data);await refresh();notice('Сохранено')}
async function importClients(){await save('import',{})}
function edit(title,fields,submit){
 popup('<h2>'+title+'</h2><form><div class="row">'+fields+'</div><button class="primary">Сохранить</button> '+button('Отмена','closeDialog()')+'</form>');
 $('dialog form').save=submit;
}
function userForm(id){
 const u=state.users.find(x=>x.id===id)||{};
 edit(id?'Изменить пользователя':'Новый пользователь',field('Логин','login',u.login)+field('ФИО','name',u.full_name)+field(id?'Новый пароль (по желанию)':'Пароль','password','','type="password" minlength="8" '+(id?'':'required'))+select('Роль','role',Object.entries(roles).map(([id,name])=>({id,name})),u.role)+select('Склад','wh',state.warehouses,u.warehouse_id)+(u.outcome==='block'?'<label><input type="checkbox" name="unlock">Снять блокировку</label>':''),d=>save('user',{...d,id}));
}
function norm(i){
 const n=state.norms[i];
 edit(esc(n.kind+' · '+n.name),field('Тариф, ₽','rate',n.rate,'required type="number" min="0" step=".0001"')+field('Норма','qty',n.qty,'required type="number" min=".00001" step=".00001"'),d=>save('norm',{...d,type:n.type_id,item:n.item_id}));
}
function newRequest(box,draft){
 box.innerHTML='<form id="order"><b>Откуда — '+esc(state.warehouses[0].name)+'</b><div class="row">'+field('Куда (город и адрес)','destination')+'</div><div class="row">'+field('Поиск по имени или телефону','search','','oninput="clients()"')+'<label>Клиент<select name="customer" required></select></label>'+button('Добавить клиента','addClient()')+'</div><p>Укажите размеры и вес с учётом упаковки.</p><div id="lines"></div><div class="row">'+button('+ Грузовое место','addLine()')+'<button value="draft" formnovalidate>Сохранить черновик</button><button class="primary">Принять груз</button></div></form>';
 clients();
 if(draft){
  $("[name=customer]").value=draft.customer_id;
  $("[name=destination]").value=draft.destination;
  for(const entry of JSON.parse(draft.entries)){
   addLine();
   for(const input of $("#lines").lastElementChild.elements)if(input.name)input.value=entry[input.name]??"";
  }
 }else addLine();
 $('#order').save=async (d,mode)=>{
  const lines=[...document.querySelectorAll('fieldset')].map(f=>Object.fromEntries([...f.elements].filter(x=>x.name).map(x=>[x.name,x.value])));
  const payload={draft:draft?.id,destination:d.destination,customer:d.customer,lines};
  if(mode==='draft'){await api('draft',payload);await refresh('Заявки');notice('Черновик сохранён');return}
  const r=await api('receive',payload);
  await refresh('Заявки');notice('Принят груз '+r.tracking+' · '+money(r.total));
 };
}
function clients(){
 const q=$('[name=search]').value.toLowerCase();
 $('[name=customer]').innerHTML='<option value="">Выберите клиента</option>'+opts(state.customers.filter(c=>(c.name+' '+c.phone).toLowerCase().includes(q)).map(c=>({id:c.id,name:c.name+' · '+c.phone})));
}
function addClient(){
 edit('Новый клиент',field('ФИО или организация','name')+field('Телефон','phone')+field('ИНН','inn','','')+field('Адрес','address','',''),async d=>{
 const r=await api('customer',d);state.customers.push({...d,id:r.key});closeDialog();$('[name=search]').value='';clients();$('[name=customer]').value=r.key;
 });
}
function addLine(){
 const size=(n,k)=>field(n,k,'','type="number" required step=".01" min=".01" max="9999999"');
 $('#lines').insertAdjacentHTML('beforeend','<fieldset><legend>Грузовое место</legend><div class="row">'+field('Характер груза','description')+select('Тип','type',state.types)+select('Упаковка','pack',state.packs)+'</div><div class="row">'+size('Длина, см','l')+size('Ширина, см','w')+size('Высота, см','h')+size('Вес, кг','kg')+button('Убрать','removeLine(this)')+'</div></fieldset>');
}
function removeLine(b){if($('#lines').children.length>1)b.closest('fieldset').remove()}
function listCargo(box){
 box.innerHTML='<div class="row">'+field('Поиск по индексу, клиенту, грузу, маршруту','query','','oninput="filterCargo()"')+(state.role==='manager'?select('Склад','filter',[{id:0,name:'Все склады'},...state.warehouses]):'')+button('Обновить','refresh()')+'</div><div id="results"></div>';
 if($('[name=filter]'))$('[name=filter]').onchange=filterCargo;
 if(state.drafts?.length)box.insertAdjacentHTML("afterbegin","<h2>Черновики</h2>"+table("Индекс|Клиент|Куда||",state.drafts.map((d,i)=>[esc(d.tracking),esc(d.name),esc(d.destination),button("Открыть","editDraft("+i+")"),button("Удалить","deleteDraft("+i+")")]))+"<h2>Принятые грузы</h2>");
 filterCargo();
}
function filterCargo(){
 const query=$('[name=query]').value.toLowerCase(),wh=Number($('[name=filter]')?.value);
 const rows=state.cargo.filter(c=>(!wh||wh===c.warehouse_id)&&[c.tracking,c.customer,c.description,c.origin,c.destination,c.status,c.code].join(' ').toLowerCase().includes(query));
 $('#results').innerHTML=table('Индекс / место|Груз|Состояние|Место хранения|Клиент|Откуда|Куда|Стоимость',rows.map(c=>[button(c.tracking+' / '+c.seq,'details('+c.id+')'),...[c.description,c.status,c.code||'—',c.customer,c.origin,c.destination].map(esc),money(c.cost)]));
}
function details(id){
 const c=state.cargo.find(x=>x.id===id),group=state.cargo.filter(x=>x.request_id===c.request_id);
 const free=(state.places||[]).filter(p=>!p.cargo).map(p=>({id:p.id,name:p.code}));
 const controls=state.role==='keeper'&&c.status!=='Отгружено'?'<div class="row">'+(free.length?select('Свободное место','place',free)+button(c.code?'Переместить':'Разместить','move('+id+',0)','primary'):'Нет свободных мест')+(c.status==='Зона погрузки'?'':button('На погрузку','move('+id+',1)'))+button('Отгрузить','move('+id+',2)')+'</div>':'';
 popup('<h2>'+esc(c.tracking)+' · место '+c.seq+' из '+group.length+'</h2><p>'+esc(c.origin+' → '+c.destination)+'<br>'+esc(c.customer)+' · '+date(c.created_at)+'</p><p>'+esc(c.description+' · '+c.kind+' · '+c.packing)+'<br>'+[c.length_cm,c.width_cm,c.height_cm].join(' × ')+' см · '+c.kg+' кг</p><p>Всего по заявке <b>'+money(group.reduce((sum,x)=>sum+Number(x.cost),0))+'</b></p>'+button('Подготовка и упаковка','openPacking('+c.request_id+')')+controls+table('Дата|Операция|Откуда|Куда|Сотрудник',state.history.filter(h=>h.cargo_id===id).map(h=>[date(h.happened),esc(h.action),esc(h.src||'—'),esc(h.dst||h.status),esc(h.full_name)]))+button('Закрыть','closeDialog()'));
}
async function move(id,index){
 if(index===2&&!confirm('Подтвердить отгрузку грузового места?'))return;
 const c=state.cargo.find(x=>x.id===id);
 await save('move',{cargo:id,version:c.version,place:$('[name=place]')?.value,operation:['Хранение','На погрузку','Отгрузка'][index]});
}
refresh().catch(e=>{if(!$('#login')){login();notice(e.message)}});


function editDraft(i){
 $('h1').textContent='Черновик заявки';
 newRequest($('#content'),state.drafts[i]);
}
async function deleteDraft(i){
 if(confirm('Удалить черновик заявки?'))await save('delete',{draft:state.drafts[i].id});
}
