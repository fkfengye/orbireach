const $ = id => document.getElementById(id);
const ui = Object.fromEntries(["status","error","login","workspace","register","deviceName","secret","canShare","logout","self","devices","sessionTitle","sessionText","route","incoming","requestText","accept","decline","end","quality","video","empty"].map(id=>[id,$(id)]));
let credential=null, active=null, peer=null, stream=null, polling=false, pollTimer=null, iceServers=[], generation=0, names=new Map(), closing=false;
let supported=Boolean(window.isSecureContext&&navigator.mediaDevices?.getDisplayMedia&&window.RTCPeerConnection);
if(!supported){ui.canShare.checked=false;ui.canShare.disabled=true;}
const error = message => {ui.error.textContent=message;ui.error.hidden=!message};
const text=(node,value)=>node.textContent=value;
async function api(path,body){
 const options={headers:{},cache:"no-store",credentials:"same-origin",signal:AbortSignal.timeout(8000)};
 if(credential)options.headers.Authorization="Bearer "+credential.token;
 if(body!==undefined){options.method="POST";options.headers["Content-Type"]="application/json";options.body=JSON.stringify(body);}
 const response=await fetch("/api/"+path,options);
 const data=await response.json();
 if(!response.ok){const e=new Error(data.error||"请求失败");e.status=response.status;throw e}
 return data;
}
function stopMedia(){
 generation++;
 const old=peer;peer=null;if(old){old.onconnectionstatechange=null;old.ontrack=null;old.close()}
 if(stream){for(const track of stream.getTracks()){track.onended=null;track.stop()}stream=null}
 ui.video.srcObject=null;ui.video.hidden=true;ui.empty.hidden=false;
 text(ui.quality,"未连接");text(ui.route,"连接路径：—");
}
function renderSession(message){
 ui.incoming.hidden=true;ui.end.disabled=!active;
 if(!active){text(ui.sessionTitle,"等待连接");text(ui.sessionText,message||"点击在线设备的「请求观看」。");return}
 const host=active.host===credential?.device.id;
 text(ui.sessionTitle,active.state==="requested"?(host?"收到共享邀请":"等待对方确认"):"已授权 · 只读会话");
 text(ui.sessionText,message||(host?"您是共享端，可随时停止。":"您是观看端，不允许系统控制。"));
 if(active.state==="requested"&&host){ui.incoming.hidden=false;text(ui.requestText,(names.get(active.viewer)||"已登记设备")+" 请求观看您的共享画面。");ui.accept.disabled=!supported;}
}
function adopt(session){
 if(active&&active.id!==session.id){stopMedia();}
 active=session;renderSession();
}
async function end(reason="会话已结束",notify=true){
 if(closing)return;closing=true;const id=active?.id;
 active=null;stopMedia();renderSession(reason);
 try{if(id&&credential&&notify)await api("end",{id});}
 catch(e){error("本地共享已停止；服务端结束请求未确认。")}
 finally{closing=false;}
}
function logoutLocal(reason){
 clearTimeout(pollTimer);credential=null;active=null;stopMedia();ui.workspace.hidden=true;ui.login.hidden=false;text(ui.status,"未登记");error(reason||"");
}
function drawDevices(devices){
 if(!credential)return;
 names=new Map(devices.map(d=>[d.id,d.name]));
 ui.devices.replaceChildren();
 for(const d of devices.sort((a,b)=>a.name.localeCompare(b.name,"zh-CN"))){
  const row=document.createElement("div"),info=document.createElement("div"),title=document.createElement("b"),sub=document.createElement("small"),button=document.createElement("button");
  row.className="device";title.textContent=d.name+(d.id===credential.device.id?"（本机）":"");
  sub.textContent=d.canShare?"在线 · 可收到共享邀请":"在线 · 仅观看端";info.append(title,sub);
  button.textContent=d.id===credential.device.id?"本机":d.canShare?"请求观看":"不可共享";
  button.disabled=d.id===credential.device.id||!d.canShare||Boolean(active)||closing||!window.RTCPeerConnection;
  button.addEventListener("click",async()=>{button.disabled=true;try{adopt(await api("request",{target:d.id}));error("")}catch(e){error(e.message)}});
  row.append(info,button);ui.devices.append(row);
 }
}
async function ensurePeer(id){
 if(!active||active.id!==id)throw new Error("会话无效");
 if(peer)return peer;
 const p=new RTCPeerConnection({iceServers});
 peer=p;const epoch=generation;
 p.ontrack=event=>{
  if(peer!==p||epoch!==generation||active?.id!==id)return;
  ui.video.srcObject=event.streams[0]||new MediaStream([event.track]);ui.video.hidden=false;ui.empty.hidden=true;
  ui.video.play().catch(()=>{});text(ui.quality,"实时画面");};
 p.onconnectionstatechange=()=>{
  if(peer!==p||epoch!==generation)return;
  const state=p.connectionState;text(ui.quality,state==="connected"?"已连接":state);
  if(state==="connected"){renderSession("连接已建立 · 只读");inspectRoute(p);}
  if(state==="failed"||state==="closed"||state==="disconnected"){void end("网络中断，已停止共享。请重新发起会话。");}
 };
 return p;
}
async function inspectRoute(p){
 try{const report=await p.getStats();if(p!==peer)return;
 let pair;report.forEach(v=>{if(v.type==="transport"&&v.selectedCandidatePairId)pair=report.get(v.selectedCandidatePairId)});
 if(pair){const local=report.get(pair.localCandidateId),remote=report.get(pair.remoteCandidateId);const route=[local?.candidateType,remote?.candidateType].includes("relay")?"中继":local?.candidateType==="host"&&remote?.candidateType==="host"?"本地候选直连":"ICE 直连";text(ui.route,"连接路径："+route);}
 }catch{}
}
async function gather(p){
 if(p.iceGatheringState==="complete")return;
 await new Promise((resolve,reject)=>{
  let timer;const done=()=>{clearTimeout(timer);p.removeEventListener("icegatheringstatechange",check);resolve()};
  const check=()=>{if(p.iceGatheringState==="complete")done()};
  p.addEventListener("icegatheringstatechange",check);timer=setTimeout(()=>{p.removeEventListener("icegatheringstatechange",check);reject(new Error("ICE 候选收集超时"))},12000);check();
 });
}
async function sendSDP(p,id,kind){
 await gather(p);if(peer!==p||active?.id!==id)throw new Error("会话已停止");
 await api("signal",{id,kind,sdp:p.localDescription.sdp});
}
async function onEvent(event){
 const ss=event.session,id=ss.id;
 switch(event.type){
 case "requested":
  if(!active){adopt(ss)}break;
 case "accepted":
  if(active?.id!==id||ss.viewer!==credential?.device.id)return;
  adopt(ss);{
   const p=await ensurePeer(id);p.addTransceiver("video",{direction:"recvonly"});
   await p.setLocalDescription(await p.createOffer());await sendSDP(p,id,"offer");
  }break;
 case "offer":
  if(active?.id!==id||ss.host!==credential?.device.id||!stream){return}
  {const p=await ensurePeer(id);for(const track of stream.getVideoTracks())p.addTrack(track,stream);
   await p.setRemoteDescription({type:"offer",sdp:event.sdp});
   await p.setLocalDescription(await p.createAnswer());await sendSDP(p,id,"answer");}break;
 case "answer":
  if(active?.id===id&&peer&&ss.viewer===credential?.device.id)await peer.setRemoteDescription({type:"answer",sdp:event.sdp});break;
 case "closed":
  if(active?.id===id)await end("会话已结束："+ss.reason,false);break;
 }
}
async function poll(){
 if(!credential||polling)return;polling=true;
 try{
  const data=await api("poll");
  if(!credential)return;
  // Event queue carries signaling. Snapshots remain authoritative on expiration/revocation.
  names=new Map(data.devices.map(d=>[d.id,d.name]));
  if(active){const ss=data.sessions.find(s=>s.id===active.id);if(!ss||ss.state==="closed"){await end("会话已失效或结束。",false);}}
  for(const ev of data.events){if(!credential)break;await onEvent(ev);}
  if(!active){const incoming=data.sessions.find(s=>s.state==="requested"&&s.host===credential.device.id);if(incoming)adopt(incoming)}
  drawDevices(data.devices);
 }catch(e){
  // A lost authorization/control plane may not leave the screen streaming.
  if(active)await end("连接服务异常，已停止共享。",false);
  if(e.status===401){logoutLocal("登记已过期，请重新登记。");}else error("服务连接异常："+e.message);
 }finally{polling=false;if(credential)pollTimer=setTimeout(poll,800);}
}
ui.register.addEventListener("submit",async event=>{
 event.preventDefault();error("");
 try{
  if(!window.RTCPeerConnection)throw new Error("此浏览器不支持 WebRTC");
  const config=await api("config");iceServers=config.iceServers||[];
  credential=await api("register",{secret:ui.secret.value,name:ui.deviceName.value,canShare:ui.canShare.checked&&supported});
  ui.secret.value="";ui.login.hidden=true;ui.workspace.hidden=false;text(ui.status,"已登记 · 在线");text(ui.self,"当前设备："+credential.device.name);
  renderSession();void poll();
 }catch(e){error("登记失败："+e.message)}
});
ui.accept.addEventListener("click",async()=>{
 if(!active||active.state!=="requested"||active.host!==credential?.device.id||!supported)return;
 const id=active.id;ui.accept.disabled=true;
 try{
  // User gesture must directly trigger the OS/browser chooser.
  const chosen=await navigator.mediaDevices.getDisplayMedia({video:{frameRate:{ideal:15,max:30}},audio:false});
  if(!active||active.id!==id){chosen.getTracks().forEach(t=>t.stop());return;}
  stream=chosen;
  for(const t of stream.getTracks())t.onended=()=>{void end("已通过系统停止共享。")};
  ui.video.srcObject=stream;ui.video.hidden=false;ui.empty.hidden=true;text(ui.quality,"本地预览 · 正在共享");
  const accepted=await api("decide",{id,accept:true});if(active?.id!==id){await api("end",{id});stopMedia();return;}adopt(accepted);
 }catch(e){error("未开始共享："+e.message);await end("共享未授权或已结束。");}
 finally{ui.accept.disabled=!supported;}
});
ui.decline.addEventListener("click",async()=>{if(!active)return;const id=active.id;try{await api("decide",{id,accept:false})}catch(e){error(e.message)}await end("已拒绝邀请。",false)});
ui.end.addEventListener("click",()=>void end());
ui.logout.addEventListener("click",async()=>{await end();try{await api("logout",{})}catch{}logoutLocal("")});
window.addEventListener("pagehide",()=>{stopMedia();if(credential)fetch("/api/logout",{method:"POST",headers:{Authorization:"Bearer "+credential.token,"Content-Type":"application/json"},body:"{}",keepalive:true}).catch(()=>{})});
ui.deviceName.value="设备-"+Math.random().toString(36).slice(2,6);
if(!supported)error("当前浏览器/连接不支持本地屏幕采集；只能作为观看端。请使用支持的浏览器及 HTTPS 或 localhost。");
