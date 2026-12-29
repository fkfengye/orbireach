(()=>{"use strict";const $=id=>document.getElementById(id);const v=$("video"),overlay=$("overlay"),capture=$("capture"),stop=$("stop"),title=$("title"),detail=$("detail");
let ctx=null,peer=null,stream=null,closed=false,testInterval=null;
const send=(type,other={})=>window.chrome.webview.postMessage({type,sessionId:ctx?.sessionId||"",...other});
const say=(a,b)=>{title.textContent=a;detail.textContent=b;};
function release(){closed=true;if(testInterval)clearInterval(testInterval);if(peer){peer.onconnectionstatechange=null;peer.close();peer=null;}if(stream){stream.getTracks().forEach(t=>{t.onended=null;t.stop()});stream=null;}v.srcObject=null;v.hidden=true;overlay.hidden=false;capture.hidden=true;stop.hidden=true;say("会话已结束","画面与本地共享资源已释放。");}
function fail(e){if(closed)return;const message=String(e?.message||e);release();send("error",{message});}
function show(s){v.srcObject=s;v.hidden=false;overlay.hidden=true;v.play().catch(()=>{});}
function createPeer(){if(closed||!ctx)throw Error("会话已结束");if(peer)return peer;peer=new RTCPeerConnection({iceServers:ctx.iceServers||[]});const p=peer;
p.ontrack=e=>{if(peer!==p)return;show(e.streams[0]||new MediaStream([e.track]));};
p.onconnectionstatechange=()=>{if(peer!==p||closed)return;if(p.connectionState==="connected")send("connected");else if(["disconnected","failed","closed"].includes(p.connectionState))fail("媒体连接已断开");};return p;}
async function gather(p){if(p.iceGatheringState==="complete")return;await new Promise((resolve,reject)=>{let timer;function done(){clearTimeout(timer);p.removeEventListener("icegatheringstatechange",check);resolve()}function check(){if(p.iceGatheringState==="complete")done()}p.addEventListener("icegatheringstatechange",check);timer=setTimeout(()=>{p.removeEventListener("icegatheringstatechange",check);reject(Error("ICE 候选收集超时"))},12000);check()});}
async function offer(){const p=createPeer();p.addTransceiver("video",{direction:"recvonly"});await p.setLocalDescription(await p.createOffer());await gather(p);if(!closed&&peer===p)send("offer",{sdp:p.localDescription.sdp});}
async function answer(sdp){if(!stream)throw Error("尚未取得用户共享授权");const p=createPeer();stream.getVideoTracks().forEach(t=>p.addTrack(t,stream));await p.setRemoteDescription({type:"offer",sdp});await p.setLocalDescription(await p.createAnswer());await gather(p);if(!closed&&peer===p)send("answer",{sdp:p.localDescription.sdp});}
async function select(){if(!ctx||ctx.role!=="host"||closed||stream)return;capture.disabled=true;try{
let chosen;
if(ctx.test===true){const canvas=document.createElement("canvas");canvas.width=640;canvas.height=360;const c=canvas.getContext("2d");let n=0;const paint=()=>{c.fillStyle=n++%2?"#2284aa":"#16a085";c.fillRect(0,0,640,360);c.fillStyle="white";c.font="25px sans-serif";c.fillText("SYNTHETIC MEDIA TEST "+n,25,65);};paint();testInterval=setInterval(paint,100);chosen=canvas.captureStream(10);}
else {chosen=await navigator.mediaDevices.getDisplayMedia({video:{frameRate:{ideal:15,max:30}},audio:false});}
if(closed){chosen.getTracks().forEach(t=>t.stop());return;}stream=chosen;stream.getTracks().forEach(t=>t.onended=()=>{if(!closed){release();send("ended");}});
show(stream);send("hostReady");}catch(e){fail(e);}finally{capture.disabled=false;}}
capture.addEventListener("click",select);stop.addEventListener("click",()=>{release();send("ended");});
v.addEventListener("playing",()=>{if(!closed&&ctx?.role==="viewer")send("video",{width:v.videoWidth,height:v.videoHeight})});
window.chrome.webview.addEventListener("message",async e=>{const m=e.data;if(!m||typeof m!=="object")return;try{
if(m.type==="configure"&&!ctx){ctx=m;closed=false;if(ctx.role==="host"){say("请确认共享画面","只有点击下方按钮并在系统选择器中确认后才开始共享。");capture.hidden=false;if(ctx.test===true)capture.textContent="生成测试画面";}else{say("等待远程画面","正在通过安全会话建立只读连接。");}return;}
if(!ctx||m.sessionId!==ctx.sessionId)return;if(m.type==="stop"){release();send("stopped");return;}if(closed)return;
if(m.type==="viewerStart"&&ctx.role==="viewer")await offer();else if(m.type==="offer"&&ctx.role==="host")await answer(m.sdp);else if(m.type==="answer"&&ctx.role==="viewer"&&peer)await peer.setRemoteDescription({type:"answer",sdp:m.sdp});else if(m.type==="testCapture"&&ctx.role==="host"&&ctx.test===true)await select();
}catch(err){fail(err);}});
window.addEventListener("pagehide",release);send("ready");})();
