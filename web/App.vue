<script setup lang="ts">
import {ref, computed} from 'vue'
const tabs=['Команды','Сессии','Журнал','Сервисы']
const labels={normal:'Штатный ответ',static:'Свой ответ',deny:'Ошибка входа',invalid:'Невалидный токен',once:'Одноразовый токен',abort:'Разрыв соединения',timeout:'Таймаут'}
const state=ref<any>({services:[],commands:[],history:[],sessions:[]})
const active=ref<any[]>([]), port=ref(8501), tab=ref(0), query=ref('')
const draft=ref<any>(), service=ref<any>(), adding=ref(false), offline=ref(false), message=ref('')
const addresses=ref<string[]>([]), host=ref('127.0.0.1')
const live=computed(()=>active.value.find(s=>s.port===port.value))
const commands=computed(()=>state.value.commands.filter(c=>c.port===port.value &&
  (c.path+c.method+c.verb).toLowerCase().includes(query.value.toLowerCase())))
const logs=computed(()=>state.value.history.filter(e=>e.port===port.value))
const defaults=(mode='static')=>({mode,status:200,body:'{}',delay:0,type:'application/json',ttl:1800})
const builtin=(c)=>c.port===8501 && c.path==='/api/clientapi/json' && c.verb==='POST' &&
  ['getSession','groupsList','getCountryList'].includes(c.method)
function modes(c){
  return [...(builtin(c)?['normal','invalid',...(c.method==='getSession'?['deny','once']:[])]:[]),'static','abort','timeout']
}
let ticket=0
async function refresh(){
  const n=++ticket
  try{
    const data=await (await fetch('/api/state')).json()
    if(n===ticket){addresses.value=data.addresses; state.value=data.state; active.value=data.active; offline.value=false}
  } catch {offline.value=true}
}
refresh()
setInterval(refresh,2000)
function close(){draft.value=service.value=null; message.value=''}
async function post(path:string,body?:any){
  try{
    const res=await fetch('/api/'+path,{method:'POST',headers:{'Content-Type':'application/json','X-MockLab':'1'},body:JSON.stringify(body)})
    if(!res.ok) throw Error()
    close()
    await refresh()
  }catch{message.value='Не удалось применить. Проверьте поля, уникальность команды и соединение.'}
}
function edit(c?:any){
  adding.value=!c
  draft.value=c?JSON.parse(JSON.stringify(c)):{port:port.value,verb:'GET',path:'/',method:'',default:defaults()}
}
function preset(mode:string){
  draft.value.default=mode==='500'?{...defaults(),status:500,body:'{"error":"Internal Server Error"}'}:defaults(mode)
}
function copy(c){
  const url='http://'+(live.value?.lan?host.value:'127.0.0.1')+':'+port.value+c.path
  navigator.clipboard.writeText(url).then(()=>message.value='Скопировано '+url,()=>message.value=url)
}
</script>
<template>
<header><b>◩　MockLab</b><select v-model="port" @change="close">
<option v-for="s in state.services" :value="s.port">{{s.name}}　:{{s.port}}</option></select>
<span :class="{bad:offline||!live}">●　{{offline?'Нет связи':live?(live.lan?'Доступен в сети':'Локально'):'Остановлен'}}</span>
<button @click="tab=3;close()">Настройки</button></header>
<main>
<nav><button v-for="(t,i) in tabs" :class="{on:i===tab}" @click="tab=i;close()">{{t}}</button></nav>
<section><h1>{{tabs[tab]}}</h1>
<select v-if="!tab&&live?.lan" v-model="host" title="Адрес для копирования"><option>127.0.0.1</option><option v-for="ip in addresses">{{ip}}</option></select>
<input v-if="!tab" v-model="query" placeholder="Поиск по имени или пути">
<button v-if="!tab" class="primary" @click="edit()">＋ Команда</button>
<button v-if="tab===3" class="primary" @click="service={name:'HTTP',port:Math.max(...state.services.map(s=>s.port))+1,enabled:true,lan:false,routeHost:''};adding=true">＋ Сервис</button>
<button v-if="tab===1" @click="post('revoke/*')">Отозвать все</button></section>
<p v-if="message" @click="message=''">{{message}} ×</p>
<table v-if="!tab"><thead><tr><th>Команда</th><th>Постоянный ответ</th><th>Следующий вызов</th><th>URL</th></tr></thead>
<tbody><tr v-for="c in commands" :key="c.key">
<td @click="edit(c)"><strong>{{c.method||c.path}}</strong><small>{{c.verb}} {{c.path}}</small></td>
<td><select :value="c.default.mode" @change="post('commands/save',{...c,default:{...c.default,mode:$event.target.value}})">
<option v-for="m in modes(c)" :value="m">{{labels[m]}}</option></select>
<small>{{c.default.mode==='static'?'HTTP '+c.default.status+' · ':''}}{{c.default.delay}} мс</small></td>
<td><em v-if="c.next">{{labels[c.next.mode]}} {{c.next.mode==='static'?c.next.status:''}}</em><span v-else>—</span></td>
<td><button @click="copy(c)">Копировать</button> <button @click="edit(c)">Изменить</button></td></tr></tbody></table>
<template v-if="tab===1"><p>Trivio · 8501 · {{state.sessions.length}} активных сессий</p>
<article v-for="s in state.sessions"><b>{{s.login}}</b><code>{{s.token}}</code>
до {{new Date(s.expires).toLocaleTimeString()}} · {{s.once?'одноразовая':s.calls+' выз.'}}
<button @click="post('revoke/'+s.token)">Отозвать</button></article></template>
<template v-if="tab===2"><p>Последние обращения к порту {{port}} · {{logs.length}}</p>
<article v-for="e in logs">{{new Date(e.time).toLocaleTimeString()}} <b>{{e.command}}</b>{{labels[e.mode]}} <code>{{e.status||'—'}} · {{e.outcome}}</code>{{e.ms}} мс</article></template>
<template v-if="tab===3"><p>Порты и сетевой доступ применяются после перезапуска. Панель остаётся локальной.</p>
<article v-for="s in state.services"><b>{{s.name}}</b> :{{s.port}} · {{s.enabled?s.lan?'LAN':'Локально':'Выключен'}}
<button @click="service={...s};adding=false">Настроить</button></article></template>
</main>
<div class="shade" v-if="draft||service" @click.self="close">
<aside><button style="float:right" @click="close">✕</button>
<template v-if="draft"><h2>{{adding?'Новая команда':draft.method||draft.path}}</h2>
<template v-if="adding">
<label>HTTP-метод<input v-model="draft.verb"></label>
<label>Путь<input v-model="draft.path"></label>
<label>Поле method в JSON (необязательно)<input v-model="draft.method"></label></template>
<label>Поведение<select v-model="draft.default.mode"><option v-for="m in modes(draft)" :value="m">{{labels[m]}}</option></select></label>
<button @click="preset('500')">HTTP 500</button> <button v-if="builtin(draft)" @click="preset('normal')">Сбросить</button>
<template v-if="draft.default.mode==='static'">
<label>Статус HTTP<input type="number" v-model="draft.default.status"></label>
<label>Content-Type<input v-model="draft.default.type"></label>
<label>Тело ответа<textarea rows="7" v-model="draft.default.body"/></label></template>
<label v-if="draft.method==='getSession'">Срок сессии, с<input type="number" v-model="draft.default.ttl"></label>
<label>Задержка, мс (для таймаута 0 означает 60 с)<input type="number" v-model="draft.default.delay"></label>
<button class="primary" @click="post('commands/'+(adding?'add':'save'),draft)">Сохранить</button>
<button v-if="!adding" @click="post('commands/next',draft)">Только один раз</button>
<button v-if="!adding&&!builtin(draft)" @click="post('commands/delete',draft)">Удалить</button>
<p>Сохранение постоянного ответа отменяет разовое правило.</p>
</template>
<template v-else><h2>Сервис</h2>
<label>Название<input v-model="service.name"></label>
<label>Порт<input :disabled="!adding" type="number" v-model="service.port"></label>
<label v-if="service.port===8501">route_host (по умолчанию из Host)<input v-model="service.routeHost"></label>
<label><input type="checkbox" v-model="service.enabled"> Запускать</label>
<label><input type="checkbox" v-model="service.lan"> Открыть в локальной сети</label>
<p>HTTP без авторизации. Используйте изолированную сеть и вымышленные данные.</p>
<button class="primary" :disabled="adding&&state.services.some(s=>s.port===service.port)" @click="post('services',service)">Сохранить</button></template>
<p class="bad">{{message}}</p></aside></div>
</template>
<style>
:root{font:15px system-ui;color:#19283b;background:#f4f6fa}*{box-sizing:border-box}
header,section,article,nav{display:flex;align-items:center;gap:16px;flex-wrap:wrap}
header{background:#12243a;color:white;padding:18px 5%}header b{font-size:21px;margin-right:3vw}header span{color:#65dfbd;margin-right:auto}
main{width:90%;max-width:1180px;margin:auto;overflow:auto;padding-bottom:30px}
nav{border-bottom:1px solid #d6dee7;margin:24px 0}nav button{background:none;border:none;border-radius:0;padding:14px}
.on{box-shadow:inset 0 -3px #087968;color:#087968}
h1,article b{margin-right:auto}button,select,input,textarea{font:inherit;color:inherit;background:white;border:1px solid #d5dfe9;border-radius:7px;padding:9px 13px;color:#253851}
button,select,strong{cursor:pointer;font-weight:550}button:hover,strong:hover{color:#00977d;background:#eefbf7}
.primary{background:#087968;color:white;border-color:#087968}
table,article{background:white;border-radius:10px;width:100%;border-spacing:0}
article,td,th{padding:18px;border-bottom:1px solid #edf1f7;text-align:left}
th,small,p{color:#607189;font-weight:450}small{display:block;margin-top:6px}em,.bad{color:#da7041}
.shade{position:fixed;inset:0;background:#14284160}aside{margin-left:auto;background:white;width:min(480px,100%);height:100%;overflow:auto;padding:28px}
label{display:block;margin:20px 0}label :is(input:not([type=checkbox]),textarea,select){display:block;width:100%;margin-top:5px}textarea,code{font:14px monospace}aside button{margin:3px}
</style>
