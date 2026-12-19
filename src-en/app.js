'use strict';
const $ = id => document.getElementById(id);
const main = document.querySelector('main');
let key, pending = [], running = false, last = '';
try {key=sessionStorage.getItem('key');}catch{}
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
function units(n) {
  const u=['B','KB','MB','GB','TB','PB','EB'];
  let i=0;
  while(n>=1024 && i<u.length-1){i++;n/=1024;}
  return '\u200e'+Number(n.toFixed(2))+' '+u[i]+'\u200e';
}
async function request(path, headers={}, body, timeout=7000) {
  const controller = new AbortController();
  const timer = timeout && setTimeout(()=>controller.abort(),timeout);
  try {
    if(key) headers['X-Key']=key;
    const res=await fetch('/'+path,{method:body===undefined?'GET':'POST',headers,body,signal:controller.signal});
    const data=await res.json();
    if(!res.ok) throw Object.assign(new Error(data),{code:res.status});
    return data;
  } catch(e) {
    if(e.code>=400) throw e;
    throw new Error('Connection lost. Check the network, Windows session and file status.');
  } finally {clearTimeout(timer);}
}
function row(container,file,status) {
  const block=document.createElement('div'), line=document.createElement('div');
  const name=document.createElement('bdi'), info=document.createElement('small');
  block.className='row'; line.className='line'; name.textContent=file.name;
  line.append(name); block.append(line,info); container.append(block);
  const set=text=>info.textContent=units(file.size)+' · '+text;
  set(status);
  const bar=document.createElement('progress');
  bar.max=1;bar.hidden=true;block.append(bar);
  return {line,set,progress:(value)=>{bar.hidden=value==null;if(value!=null)bar.value=value;}};
}
$('pick').onchange=()=>{
  for(const file of $('pick').files) {
    const id=Array.from(crypto.getRandomValues(new Uint8Array(16)),b=>b.toString(16).padStart(2,'0')).join('');
    pending.push({file,id,...row($('uploads'),file,'Queued')});
  }
  $('pick').value=''; $('send').disabled=running||!pending.length;
};
function chunk(job,start,data) {
  return new Promise((resolve,reject)=>{
    const xhr=new XMLHttpRequest();
    xhr.open('POST','/upload');
    xhr.setRequestHeader('X-Key',key);
    xhr.setRequestHeader('X-Id',job.id);
    xhr.setRequestHeader('X-Offset',String(start));
    xhr.responseType='json';
    let last=performance.now(), before=0;
    const stall=setInterval(()=>{if(performance.now()-last>95000)xhr.abort();},5000);
    xhr.onloadend=()=>clearInterval(stall);
    xhr.onabort=xhr.onerror=()=>reject(new Error('Connection lost'));
    xhr.onload=()=>{
      if(xhr.status===200 && xhr.response)resolve(xhr.response);
      else reject(Object.assign(new Error(xhr.response||'No transfer response'),{code:xhr.status}));
    };
    xhr.upload.onprogress=e=>{
      const now=performance.now(),dt=now-last;
      const fraction=job.file.size?(start+e.loaded)/job.file.size:0;
      job.progress(fraction);
      if(dt>400) {
        job.set('Transferring · '+Math.floor(fraction*100)+'% · '+units((e.loaded-before)*1000/dt)+'/s');
        last=now;before=e.loaded;
      }
      if(start+e.loaded===job.file.size)job.set('Waiting for Windows to save');
    };
    xhr.send(data);
  });
}
async function upload(job) {
  const {file,set,progress}=job;
  let retries=0;
  const began=performance.now();
  const step=16*1024*1024;
  // Keep just the current buffer and one read ahead. Direct Blob sends on
  // WebKit may otherwise repeat the first range instead of sending the slice.
  const read=offset=>file.slice(offset,offset+step).arrayBuffer().catch(()=>null);
  for(;;){
    try {
      set('Checking destination…');
      let state=await request('begin',{'X-Id':job.id,'X-Name':encodeURIComponent(file.name),'X-Size':String(file.size)},null,15000);
      let next=state.done?null:read(state.offset);
      while(!state.done){
        const start=state.offset;
        set('Transferring · '+Math.floor(100*start/(file.size||1))+'%');
        const data=await next;
        if(!data || data.byteLength!==Math.min(step,file.size-start))throw Object.assign(new Error('Cannot read file. Select it again from Files.'),{code:400});
        next=start+step<file.size?read(start+step):null;
        state=await chunk(job,start,data);
        retries=0;
      }
      const seconds=(performance.now()-began)/1000;
      progress(null);set('Saved'+(seconds<.5?'':' · Average '+units(file.size/seconds)+'/s'));return true;
    } catch(e){
      if(e.code===403||e.code===410) {set(e.message);return false;}
      if(e.code && e.code<500 && e.code!==423) {progress(null);set(e.message);return true;}
      if(++retries>32){set('Paused. Tap Resume');return false;}
      set('Waiting for network · Retry '+retries);
      await delay(Math.min(5000,1000*retries));
    }
  }
}
$('send').onclick=async()=>{
  running=true; $('send').disabled=true; $('pick').disabled=true;
  try {
    while(pending.length) {
      if(!await upload(pending[0]))break;
      pending.shift();
    }
  } finally {
    running=false; $('pick').disabled=false;
    $('send').textContent=pending.length?'Resume':'Send';
    $('send').disabled=!pending.length;
  }
};
function render(files) {
  const state=JSON.stringify(files);
  if(last===state)return;
  last=state;
  $('list').textContent=files.length?'':'No files selected yet.';
  for(const f of files) {
    const {line,set,progress}=row($('list'),f,f.status);
    if(f.busy&&f.size)progress(f.done/f.size);
    const button=document.createElement('button');
    button.textContent='Download'; button.disabled=files.some(x=>x.busy);
    line.append(button);
    button.onclick=async()=>{
      for(const b of $('list').querySelectorAll('button')) b.disabled=true;
      try {
        const {url}=await request('ticket',{'X-Id':f.id},null);
        const a=document.createElement('a');
        a.href=url; a.download=f.name; document.body.append(a); a.click(); a.remove();
        set('Download requested. Check Files.');
      } catch(e){set(e.message);}
      setTimeout(()=>{last='';},1000);
    };
  }
}
async function poll() {
  try {
    const state=await request('state');
    $('err').textContent='';
    $('badge').textContent=state.ready?'Connected':'Verify';
    if(state.ready){$('join').hidden=true;main.hidden=false;render(state.files);}
    else $('pin').textContent=state.pin;
  } catch(e){
    $('badge').textContent='Offline';
    $('err').textContent=e.code===403||e.code===410?e.message:'Connection lost. Keep this tab open while we retry…';
  }
  setTimeout(poll,1600);
}
(async()=>{
  const token=location.hash.slice(1);
  history.replaceState(null,'','/');
  try {
    if(token) {
      const data=await request('pair',{'X-Pair':token},null);
      key=data.key; try {sessionStorage.setItem('key',key);}catch{}
      $('pin').textContent=data.pin;
    }
    if(!key)throw new Error('Scan a new QR code.');
    poll();
  } catch(e){$('join').hidden=true;$('err').textContent=e.message;}
})();
