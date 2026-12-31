(() => {
 "use strict";
 const $ = id => document.getElementById(id);
 const v = $("video"), overlay = $("overlay"), capture = $("capture"), stop = $("stop");
 const title = $("title"), detail = $("detail");
 let ctx = null, peer = null, stream = null, closed = false;
 let testInterval = null, leaseTimer = null;
 let leaseSeq = 0, leaseMono = 0, leaseWall = 0, lastWall = 0, accepted = false;

 function send(type, other = {}) {
  window.chrome.webview.postMessage({type, sessionId: ctx?.sessionId || "", ...other});
 }

 function say(heading, description) {
  title.textContent = heading;
  detail.textContent = description;
 }

 function releaseTimers() {
  if (leaseTimer) clearInterval(leaseTimer);
  leaseTimer = null;
  if (testInterval) clearInterval(testInterval);
  testInterval = null;
 }

 function releaseStreams() {
  if (peer) {
   peer.onconnectionstatechange = null;
   peer.close();
   peer = null;
  }
  if (stream) {
   stream.getTracks().forEach(track => {
    track.onended = null;
    track.stop();
   });
   stream = null;
  }
  if (v.srcObject instanceof MediaStream) {
   v.srcObject.getTracks().forEach(track => track.stop());
  }
  v.srcObject = null;
 }

 function release() {
  closed = true;
  releaseTimers();
  releaseStreams();
  v.hidden = true;
  overlay.hidden = false;
  capture.hidden = true;
  stop.hidden = true;
  say("会话已结束", "画面与本地共享资源已释放。");
 }

 function fail(error) {
  if (closed) return;
  const message = String(error?.message || error);
  release();
  send("error", {message});
 }

 function alive() {
  if (closed || !ctx || !leaseSeq) return false;
  const now = Date.now();
  if (now < lastWall || now >= leaseWall || performance.now() >= leaseMono) {
   fail("会话授权到期或信令失联");
   return false;
  }
  lastWall = now;
  return true;
 }

 function validLease(message) {
  return Number.isSafeInteger(message.leaseUntil) && Number.isInteger(message.leaseMs)
   && message.leaseMs > 0 && message.leaseMs <= 5000
   && typeof message.accepted === "boolean" && !(accepted && !message.accepted);
 }

 function updateLease(message, initial = false) {
  if (closed || (!initial && !alive())) return false;
  if (!Number.isSafeInteger(message.leaseSequence) || message.leaseSequence <= leaseSeq) return false;
  const now = Date.now();
  if (!validLease(message)) {
   fail("无效会话授权");
   return false;
  }
  const remaining = Math.min(message.leaseMs, message.leaseUntil - now, 5000);
  if (remaining <= 0 || now < lastWall) {
   fail("会话授权失效");
   return false;
  }
  leaseSeq = message.leaseSequence;
  leaseMono = performance.now() + remaining;
  leaseWall = now + remaining;
  lastWall = now;
  accepted = message.accepted;
  if (initial) leaseTimer = setInterval(() => alive(), 200);
  return true;
 }

 function show(mediaStream) {
  if (!alive()) {
   mediaStream.getTracks().forEach(track => track.stop());
   return;
  }
  v.srcObject = mediaStream;
  v.hidden = false;
  overlay.hidden = true;
  // 自动播放可能被平台策略拒绝；保持原非致命处理，不输出媒体或凭据详情。
  v.play().catch(() => console.warn("media_playback_start_deferred"));
 }

 function createPeer() {
  if (!alive() || !accepted) throw Error("会话已结束");
  if (peer) return peer;
  peer = new RTCPeerConnection({iceServers: ctx.iceServers || []});
  const current = peer;
  current.ontrack = event => {
   if (peer !== current || !alive() || !accepted) return;
   show(event.streams[0] || new MediaStream([event.track]));
  };
  current.onconnectionstatechange = () => {
   if (peer !== current || !alive()) return;
   if (current.connectionState === "connected") send("connected");
   else if (["disconnected", "failed", "closed"].includes(current.connectionState)) fail("媒体连接已断开");
  };
  return current;
 }

 async function gather(current) {
  if (current.iceGatheringState === "complete") return;
  await new Promise((resolve, reject) => {
   let timer;
   function done() {
    clearTimeout(timer);
    current.removeEventListener("icegatheringstatechange", check);
    resolve();
   }
   function check() {
    if (current.iceGatheringState === "complete") done();
   }
   current.addEventListener("icegatheringstatechange", check);
   timer = setTimeout(() => {
    current.removeEventListener("icegatheringstatechange", check);
    reject(Error("ICE 候选收集超时"));
   }, 12000);
   check();
  });
 }

 async function offer() {
  const current = createPeer();
  current.addTransceiver("video", {direction: "recvonly"});
  await current.setLocalDescription(await current.createOffer());
  await gather(current);
  if (alive() && accepted && peer === current) send("offer", {sdp: current.localDescription.sdp});
 }

 async function answer(sdp) {
  if (!stream) throw Error("尚未取得用户共享授权");
  const current = createPeer();
  stream.getVideoTracks().forEach(track => current.addTrack(track, stream));
  await current.setRemoteDescription({type: "offer", sdp});
  await current.setLocalDescription(await current.createAnswer());
  await gather(current);
  if (alive() && accepted && peer === current) send("answer", {sdp: current.localDescription.sdp});
 }

 function syntheticStream() {
  const canvas = document.createElement("canvas");
  canvas.width = 640;
  canvas.height = 360;
  const drawing = canvas.getContext("2d");
  let n = 0;
  function paint() {
   drawing.fillStyle = n++ % 2 ? "#2284aa" : "#16a085";
   drawing.fillRect(0, 0, 640, 360);
   drawing.fillStyle = "white";
   drawing.font = "25px sans-serif";
   drawing.fillText("SYNTHETIC MEDIA TEST " + n, 25, 65);
  }
  paint();
  testInterval = setInterval(paint, 100);
  return canvas.captureStream(10);
 }

 function bindSelectedStream(chosen) {
  if (!alive()) {
   chosen.getTracks().forEach(track => track.stop());
   return;
  }
  stream = chosen;
  stream.getTracks().forEach(track => {
   track.onended = () => {
    if (!closed) {
     release();
     send("ended");
    }
   };
  });
  show(stream);
  send("hostReady");
 }

 async function select() {
  if (!alive() || ctx.role !== "host" || stream) return;
  capture.disabled = true;
  try {
   let chosen;
   if (ctx.test === true) chosen = syntheticStream();
   else chosen = await navigator.mediaDevices.getDisplayMedia({video: {frameRate: {ideal: 15, max: 30}}, audio: false});
   bindSelectedStream(chosen);
  } catch (error) {
   fail(error);
  } finally {
   capture.disabled = false;
  }
 }

 function configure(message) {
  ctx = message;
  if (!updateLease(message, true)) return;
  if (ctx.role === "host") {
   say("请确认共享画面", "只有点击下方按钮并在系统选择器中确认后才开始共享。");
   capture.hidden = false;
   if (ctx.test === true) capture.textContent = "生成测试画面";
  } else {
   say("等待远程画面", "正在通过安全会话建立只读连接。");
  }
 }

 async function handleSessionMessage(message) {
  if (!ctx || message.sessionId !== ctx.sessionId) return;
  if (message.type === "stop") {
   release();
   send("stopped");
   return;
  }
  if (message.type === "lease") {
   updateLease(message);
   return;
  }
  if (!alive()) return;
  if (message.type === "viewerStart" && ctx.role === "viewer" && accepted) await offer();
  else if (message.type === "offer" && ctx.role === "host" && accepted) await answer(message.sdp);
  else if (message.type === "answer" && ctx.role === "viewer" && peer && accepted) {
   await peer.setRemoteDescription({type: "answer", sdp: message.sdp});
  } else if (message.type === "testCapture" && ctx.role === "host" && ctx.test === true) await select();
 }

 capture.addEventListener("click", select);
 stop.addEventListener("click", () => {
  release();
  send("ended");
 });
 v.addEventListener("playing", () => {
  if (alive() && accepted && ctx?.role === "viewer") send("video", {width: v.videoWidth, height: v.videoHeight});
 });
 window.chrome.webview.addEventListener("message", async event => {
  const message = event.data;
  if (!message || typeof message !== "object") return;
  try {
   if (message.type === "configure" && !ctx && !closed) {
    configure(message);
    return;
   }
   await handleSessionMessage(message);
  } catch (error) {
   fail(error);
  }
 });
 window.addEventListener("pagehide", release);
 send("ready");
})();
