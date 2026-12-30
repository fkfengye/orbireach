(()=>{"use strict";const $=id=>document.getElementById(id);const v=$("video"),overlay=$("overlay"),capture=$("capture"),stop=$("stop"),title=$("title"),detail=$("detail");
let ctx=null,peer=null,stream=null,closed=false,testInterval=null,leaseTimer=null,leaseSeq=0,leaseMono=0,leaseWall=0,lastWall=0,accepted=false;
const send=(type,other={})=>window.chrome.webview.postMessage({type,sessionId:ctx?.sessionId||"",...other});
const say=(a,b)=>{title.textContent=a;detail.textContent=b;};
function release(){closed=true;if(leaseTimer)clearInterval(leaseTimer);leaseTimer=null;if(testInterval)clearInterval(testInterval);testInterval=null;if(peer){peer.onconnectionstatechange=null;peer.close();peer=null;}if(stream){stream.getTracks().forEach(t=>{t.onended=null;t.stop()});stream=null;}if(v.srcObject instanceof MediaStream)v.srcObject.getTracks().forEach(t=>t.stop());v.srcObject=null;v.hidden=true;overlay.hidden=false;capture.hidden=true;stop.hidden=true;say("会话已结束","画面与本地共享资源已释放。");}
function fail(e){if(closed)return;const message=String(e?.message||e);release();send("error",{message});}
function alive(){
 if(closed||!ctx||!leaseSeq)return false;
 const now=Date.now();
 if(now<lastWall||now>=leaseWall||performance.now()>=leaseMono){fail("会话授权到期或信令失联");return false;}
 lastWall=now;return true;
}
function updateLease(m,initial=false){
 if(closed||(!initial&&!alive()))return false;
 if(!Number.isSafeInteger(m.leaseSequence)||m.leaseSequence<=leaseSeq)return false;
 const now=Date.now();
 if(!Number.isSafeInteger(m.leaseUntil)||!Number.isInteger(m.leaseMs)||m.leaseMs<=0||m.leaseMs>5000||typeof m.accepted!=="boolean"||(accepted&&!m.accepted)){
  fail("无效会话授权");return false;
 }
 const remaining=Math.min(m.leaseMs,m.leaseUntil-now,5000);
 if(remaining<=0||now<lastWall){fail("会话授权失效");return false;}
 leaseSeq=m.leaseSequence;leaseMono=performance.now()+remaining;leaseWall=now+remaining;lastWall=now;accepted=m.accepted;
 if(initial)leaseTimer=setInterval(()=>alive(),200);
 return true;
}
function show(s){if(!alive()){s.getTracks().forEach(t=>t.stop());return;}v.srcObject=s;v.hidden=false;overlay.hidden=true;v.play().catch(()=>{});}
function createPeer(){if(!alive()||!accepted)throw Error("会话已结束");if(peer)return peer;peer=new RTCPeerConnection({iceServers:ctx.iceServers||[]});const p=peer;
p.ontrack=e=>{if(peer!==p||!alive()||!accepted)return;show(e.streams[0]||new MediaStream([e.track]));};
p.onconnectionstatechange=()=>{if(peer!==p||!alive())return;if(p.connectionState==="connected")send("connected");else if(["disconnected","failed","closed"].includes(p.connectionState))fail("媒体连接已断开");};return p;}
async function gather(p){if(p.iceGatheringState==="complete")return;await new Promise((resolve,reject)=>{let timer;function done(){clearTimeout(timer);p.removeEventListener("icegatheringstatechange",check);resolve()}function check(){if(p.iceGatheringState==="complete")done()}p.addEventListener("icegatheringstatechange",check);timer=setTimeout(()=>{p.removeEventListener("icegatheringstatechange",check);reject(Error("ICE 候选收集超时"))},12000);check()});}
async function offer(){const p=createPeer();p.addTransceiver("video",{direction:"recvonly"});await p.setLocalDescription(await p.createOffer());await gather(p);if(alive()&&accepted&&peer===p)send("offer",{sdp:p.localDescription.sdp});}
async function answer(sdp){if(!stream)throw Error("尚未取得用户共享授权");const p=createPeer();stream.getVideoTracks().forEach(t=>p.addTrack(t,stream));await p.setRemoteDescription({type:"offer",sdp});await p.setLocalDescription(await p.createAnswer());await gather(p);if(alive()&&accepted&&peer===p)send("answer",{sdp:p.localDescription.sdp});}
async function select(){if(!alive()||ctx.role!=="host"||stream)return;capture.disabled=true;try{
let chosen;
if(ctx.test===true){const canvas=document.createElement("canvas");canvas.width=640;canvas.height=360;const c=canvas.getContext("2d");let n=0;const paint=()=>{c.fillStyle=n++%2?"#2284aa":"#16a085";c.fillRect(0,0,640,360);c.fillStyle="white";c.font="25px sans-serif";c.fillText("SYNTHETIC MEDIA TEST "+n,25,65);};paint();testInterval=setInterval(paint,100);chosen=canvas.captureStream(10);}
else {chosen=await navigator.mediaDevices.getDisplayMedia({video:{frameRate:{ideal:15,max:30}},audio:false});}
if(!alive()){chosen.getTracks().forEach(t=>t.stop());return;}stream=chosen;stream.getTracks().forEach(t=>t.onended=()=>{if(!closed){release();send("ended");}});
show(stream);send("hostReady");}catch(e){fail(e);}finally{capture.disabled=false;}}
capture.addEventListener("click",select);stop.addEventListener("click",()=>{release();send("ended");});
v.addEventListener("playing",()=>{if(alive()&&accepted&&ctx?.role==="viewer")send("video",{width:v.videoWidth,height:v.videoHeight})});
window.chrome.webview.addEventListener("message",async e=>{const m=e.data;if(!m||typeof m!=="object")return;try{
if(m.type==="configure"&&!ctx&&!closed){ctx=m;if(!updateLease(m,true))return;if(ctx.role==="host"){say("请确认共享画面","只有点击下方按钮并在系统选择器中确认后才开始共享。");capture.hidden=false;if(ctx.test===true)capture.textContent="生成测试画面";}else{say("等待远程画面","正在通过安全会话建立只读连接。");}return;}
if(!ctx||m.sessionId!==ctx.sessionId)return;if(m.type==="stop"){release();send("stopped");return;}if(m.type==="lease"){updateLease(m);return;}if(!alive())return;
if(m.type==="viewerStart"&&ctx.role==="viewer"&&accepted)await offer();else if(m.type==="offer"&&ctx.role==="host"&&accepted)await answer(m.sdp);else if(m.type==="answer"&&ctx.role==="viewer"&&peer&&accepted)await peer.setRemoteDescription({type:"answer",sdp:m.sdp});else if(m.type==="testCapture"&&ctx.role==="host"&&ctx.test===true)await select();
}catch(err){fail(err);}});
window.addEventListener("pagehide",release);send("ready");})();
