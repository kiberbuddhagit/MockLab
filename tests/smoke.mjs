import assert from 'node:assert/strict'
import {spawn} from 'node:child_process'
import {once} from 'node:events'
import {mkdtempSync,rmSync} from 'node:fs'
import {tmpdir} from 'node:os'
import {join,resolve} from 'node:path'
import {setTimeout as wait} from 'node:timers/promises'

const exe=resolve(process.argv[2]??(process.platform==='win32'?'artifacts/win-x64/MockLab.exe':'artifacts/linux-x64/MockLab'))
const cwd=mkdtempSync(join(tmpdir(),'mocklab-'))
const root='http://127.0.0.1:8500/'
const rpc='http://127.0.0.1:8501/api/clientapi/json'
const ping='http://127.0.0.1:8502/ping'
let child
async function start(){
  child=spawn(exe,['--no-browser'],{cwd,env:{...process.env,MOCKLAB_DATA:cwd},stdio:['ignore','pipe','inherit']})
  await new Promise((ok,fail)=>{
    const timer=setTimeout(()=>fail(Error('Startup timeout')),15000)
    child.on('error',fail)
    child.on('exit',()=>{clearTimeout(timer);fail(Error('Unexpected exit'))})
    child.stdout.on('data',buf=>{if(buf.toString().includes(root)){clearTimeout(timer);ok()}})
  })
}
async function stop(){
  if(child?.pid && child.exitCode===null && !child.signalCode){
    const done=once(child,'exit')
    child.kill()
    await done
  }
}
function post(url,data){
  return fetch(url,{method:'POST',headers:{'Content-Type':'application/json','X-MockLab':'1'},body:JSON.stringify(data)})
}
async function call(method,params){
  const res=await post(rpc,{id:7,method,params})
  const body=await res.json()
  assert.equal(body.id,7)
  return body.result
}
const login=async()=> (await call('getSession',{login:'qa',password:'fake'})).session.session_id
const countries=sessionId=>call('getCountryList',{sessionId})
const snapshot=async()=> (await (await fetch(root+'api/state')).json()).state
try{
  await start()
  const html=await (await fetch(root)).text()
  assert.match(html,/MockLab/)
  for(const [,url] of html.matchAll(/(?:src|href)="([^"]+)"/g)) assert.equal((await fetch(new URL(url,root))).status,200)
  assert.equal((await fetch('http://127.0.0.1:8502/api/state')).status,404)
  assert.equal((await fetch(ping)).status,200)
  const cmds=(await snapshot()).commands
  async function set(name,mode,extra={},action='next'){
    const cmd=cmds.find(c=>c.method===name)
    assert.equal((await post(root+'api/commands/'+action,{...cmd,default:{...cmd.default,mode,...extra}})).status,200)
  }
  const token=await login()
  assert.equal(token.length,32)
  assert.equal((await countries(token)).countries[0].country_code,'RU')
  assert.deepEqual((await call('groupsList',{sessionId:token,companyId:[1]})).groups,[])
  await set('getCountryList','invalid')
  assert.equal((await countries(token)).result,false)
  assert.equal((await countries(token)).result,false)
  await set('getSession','invalid')
  assert.equal((await countries(await login())).result,false)
  await set('getSession','once')
  const single=await login()
  assert.equal((await countries(single)).result,true)
  assert.equal((await countries(single)).result,false)
  await set('getSession','normal',{ttl:1})
  const expired=await login()
  await wait(1100)
  assert.equal((await countries(expired)).result,false)
  await set('','static',{status:503,delay:150})
  const t=Date.now()
  const responses=await Promise.all(Array.from({length:8},()=>fetch(ping)))
  assert.equal(responses.filter(r=>r.status===503).length,1)
  assert.ok(Date.now()-t>=140)
  await set('','abort')
  await assert.rejects(fetch(ping,{method:'GET',headers:{connection:'close'}}))
  await set('','static',{status:409,body:'mock'},'save')
  await stop()
  await start()
  assert.equal(await (await fetch(ping)).text(),'mock')
  console.log('MockLab smoke passed')
}finally{
  await stop()
  rmSync(cwd,{recursive:true,force:true})
}
