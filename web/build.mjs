import {execFileSync} from 'node:child_process'
import {rmSync,readFileSync,writeFileSync} from 'node:fs'
import {create} from 'tar'
import {zipSync} from 'fflate'
import {build} from 'vite'

await build({root:'web'})
const targets=['linux-x64','win-x64']
if(process.argv[2] && !targets.includes(process.argv[2])) throw Error('Unsupported RID')
for(const rid of process.argv[2] ? [process.argv[2]] : targets){
  const dir='artifacts/'+rid
  const bundle='artifacts/MockLab-'+rid
  // Only clear compiler output. Never delete an existing tester's data directory.
  rmSync(dir+'/MockLab'+(rid==='win-x64'?'.exe':''),{force:true})
  execFileSync('dotnet',['publish','MockLab.csproj','-c','Release','-r',rid,
    '--self-contained','true','-o',dir],{stdio:'inherit'})
  if(rid==='win-x64'){
    writeFileSync(bundle+'.zip',zipSync({'MockLab.exe':readFileSync(dir+'/MockLab.exe')},{level:1}))
  }else{
    await create({cwd:dir,file:bundle+'.tar.gz',gzip:true,filter:(_,stat)=>{
      stat.mode |= 0o755
      return true
    }},['MockLab'])
  }
}
