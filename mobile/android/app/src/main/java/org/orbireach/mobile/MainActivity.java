package org.orbireach.mobile;

import android.app.*;
import android.os.Bundle;
import android.content.*;
import android.graphics.Color;
import android.view.*;
import android.widget.*;
import android.net.Uri;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.security.KeyPair;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.HashSet;
import org.json.*;
import org.orbireach.mobile.core.*;

/** Installed, native Android candidate. Foreground directory and pairing only;
 * no WebView, MediaProjection, accessibility or background service. */
public final class MainActivity extends Activity {
 private static final int EXPORT=1,IMPORT=2,BLUE=0xff4654ce,INK=0xff18213c,MUTED=0xff626e89;
 private final AndroidIdentity identity=new AndroidIdentity();
 private final ExecutorService worker=Executors.newSingleThreadExecutor();
 private final AtomicInteger generation=new AtomicInteger();
 private final ArrayBlockingQueue<DirectoryCommand> commands=new ArrayBlockingQueue<>(1);
 private volatile PrivateDirectoryClient client;
 private boolean connected;
 private byte[] pendingCsr;
 private TextView code,status;
 private LinearLayout peers;
 private Button connect,disconnect,prepare,importProfile;
 private JSONArray pending;
 private String fingerprint;
 @Override public void onCreate(Bundle state){
  super.onCreate(state);getWindow().setStatusBarColor(Color.WHITE);getWindow().setNavigationBarColor(Color.WHITE);
  ScrollView scroll=new ScrollView(this);LinearLayout page=new LinearLayout(this);page.setOrientation(LinearLayout.VERTICAL);page.setPadding(dp(24),dp(30),dp(24),dp(24));page.setBackgroundColor(0xfff4f6fb);scroll.addView(page);setContentView(scroll);
  page.addView(text("OrbiReach",28,INK));page.addView(text("我的设备",19,INK));page.addView(text("本机设备码",14,MUTED));code=text("— — —",34,BLUE);page.addView(code);
  status=text("尚未连接",15,MUTED);page.addView(status);
  connect=button("连接我的电脑");disconnect=button("断开");prepare=button("首次添加 · 获取设备申请");importProfile=button("导入电脑连接配置");
  page.addView(connect);page.addView(disconnect);page.addView(prepare);page.addView(importProfile);
  page.addView(text("在线设备",19,INK));peers=new LinearLayout(this);peers.setOrientation(LinearLayout.VERTICAL);page.addView(peers);
  page.addView(text("此开发版仅连接和添加设备，暂不发送或观看屏幕。",13,MUTED));
  Button compatibility=button("设备检测");page.addView(compatibility);compatibility.setOnClickListener(v->deviceCheck());
  connect.setOnClickListener(v->startConnection());disconnect.setOnClickListener(v->stop("已断开"));
  prepare.setOnClickListener(v->prepareEnrollment());importProfile.setOnClickListener(v->{Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT);i.setType("*/*");i.addCategory(Intent.CATEGORY_OPENABLE);startActivityForResult(i,IMPORT);});
  updateButtons(false);
 }
 private void deviceCheck(){
  boolean tls13=false;
  try{javax.net.ssl.SSLContext ctx=javax.net.ssl.SSLContext.getInstance("TLSv1.3");ctx.init(null,null,null);for(String protocol:ctx.getSupportedSSLParameters().getProtocols())if("TLSv1.3".equals(protocol))tls13=true;}catch(Exception ignored){}
  String note="Android API: "+android.os.Build.VERSION.SDK_INT+"\nABI: "+android.text.TextUtils.join(", ",android.os.Build.SUPPORTED_ABIS)+"\nTLS 1.3: "+(tls13?"系统提供支持":"待适配")+"\n这是本机检测，尚未与电脑建立连接。";
  new AlertDialog.Builder(this).setTitle("设备适配检测").setMessage(note).setPositiveButton("关闭",null).show();
 }
 private int dp(int n){return (int)(getResources().getDisplayMetrics().density*n+0.5f);}
 private TextView text(String s,int size,int color){TextView t=new TextView(this);t.setText(s);t.setTextSize(size);t.setTextColor(color);t.setPadding(0,dp(10),0,dp(8));return t;}
 private Button button(String label){Button b=new Button(this);b.setText(label);b.setTextColor(INK);return b;}
 private String stored(){return getPreferences(MODE_PRIVATE).getString("publicProfile",null);}
 private void updateButtons(boolean busy){connect.setEnabled(!busy&&stored()!=null);disconnect.setEnabled(busy);prepare.setVisibility(stored()==null?View.VISIBLE:View.GONE);prepare.setEnabled(!busy);importProfile.setEnabled(!busy);}
 private static String format(String code){return code!=null&&code.matches("[1-9][0-9]{8}")?code.substring(0,3)+" "+code.substring(3,6)+" "+code.substring(6):"—";}
 private void prepareEnrollment(){
  prepare.setEnabled(false);worker.execute(()->{try{
   byte[] csr=DeviceCsr.create(identity.createExplicit());runOnUiThread(()->{pendingCsr=csr;Intent i=new Intent(Intent.ACTION_CREATE_DOCUMENT);i.setType("application/octet-stream");i.putExtra(Intent.EXTRA_TITLE,"OrbiReach-device.csr");startActivityForResult(i,EXPORT);updateButtons(false);});
  }catch(Exception e){runOnUiThread(()->{status.setText("设备申请未完成");updateButtons(false);});}});
 }
 @Override protected void onActivityResult(int request,int result,Intent data){
  super.onActivityResult(request,result,data);if(result!=RESULT_OK||data==null||data.getData()==null)return;
  Uri uri=data.getData();
  if(request==EXPORT&&pendingCsr!=null){
   byte[] csr=pendingCsr;pendingCsr=null;
   worker.execute(()->{try(OutputStream out=getContentResolver().openOutputStream(uri)){if(out==null)throw new IOException();out.write(csr);runOnUiThread(()->status.setText("已生成设备申请，请交给自己的电脑"));}catch(Exception e){runOnUiThread(()->status.setText("保存设备申请失败"));}});
  }else if(request==IMPORT){
   new AlertDialog.Builder(this).setTitle("添加自己的电脑").setMessage("确认此连接配置来自你自己的电脑，再继续。").setNegativeButton("取消",null).setPositiveButton("确认",(d,w)->worker.execute(()->{
    try(InputStream in=getContentResolver().openInputStream(uri)){
     if(in==null)throw new IOException();ByteArrayOutputStream out=new ByteArrayOutputStream();byte[] buf=new byte[4096];int n;
     while((n=in.read(buf))!=-1){if(out.size()+n>32768)throw new IOException();out.write(buf,0,n);}
     String raw=new String(out.toByteArray(),StandardCharsets.UTF_8);MobileProfile.parse(raw,identity.read());
     if(!getPreferences(MODE_PRIVATE).edit().putString("publicProfile",raw).commit())throw new IOException();
     runOnUiThread(()->{status.setText("已添加电脑，点击连接即可");updateButtons(false);});
    }catch(Exception e){runOnUiThread(()->status.setText("未能添加电脑，请重新选择连接配置"));}})).show();
  }
 }
 private void startConnection(){
  String raw=stored();if(raw==null)return;stop("正在连接…");int run=generation.incrementAndGet();updateButtons(true);
  worker.execute(()->{
   try{
    KeyPair key=identity.read();MobileProfile profile=MobileProfile.parse(raw,key);
    try(PrivateDirectoryClient active=PrivateDirectoryClient.connect(profile.transport,key)){
     if(run!=generation.get())return;client=active;
     while(run==generation.get()&&!Thread.currentThread().isInterrupted()){
      DirectoryCommand cmd=commands.poll();if(cmd==null)cmd=DirectoryCommand.list();
      JSONObject receipt=new JSONObject(active.exchange(cmd));
      if(!cmd.op.equals(receipt.getString("operation"))||(!"ok".equals(receipt.getString("result"))&&!"rejected".equals(receipt.getString("result"))))throw new IOException();
      JSONObject snapshot=receipt.getJSONObject("snapshot");
      if(!profile.fingerprint.equals(snapshot.getString("selfFingerprint"))||!snapshot.getString("selfCode").matches("[1-9][0-9]{8}")||snapshot.getBoolean("receiveEnabled")||snapshot.has("view"))throw new IOException();
      JSONArray devices=snapshot.getJSONArray("peers"),proposals=snapshot.getJSONArray("proposals");
      if(devices.length()>23||proposals.length()>23)throw new IOException();
      HashSet<String> fingerprints=new HashSet<>(),ids=new HashSet<>();
      for(int i=0;i<devices.length();i++){JSONObject p=devices.getJSONObject(i);if(!DirectoryCommand.hex(p.getString("deviceId"),32)||!DirectoryCommand.hex(p.getString("fingerprint"),64)||!p.getString("code").matches("[1-9][0-9]{8}")||!fingerprints.add(p.getString("fingerprint"))||!ids.add(p.getString("deviceId")))throw new IOException();}
      final String result=receipt.getString("result");runOnUiThread(()->{if(run==generation.get()){connected=true;fingerprint=profile.fingerprint;render(snapshot,devices,proposals,result);}});
      Thread.sleep(1000);
     }
    }
   }catch(Exception ignored){}finally{if(run==generation.get()){client=null;runOnUiThread(()->{if(run==generation.get())stop("连接已结束，请重试");});}}
  });
 }
 private void render(JSONObject snapshot,JSONArray devices,JSONArray proposals,String result){
  try{
   code.setText(format(snapshot.getString("selfCode")));status.setText("ok".equals(result)?"已连接电脑服务":"请求已失效或未通过");peers.removeAllViews();pending=proposals;
   for(int i=0;i<devices.length();i++){JSONObject p=devices.getJSONObject(i);boolean paired=p.getBoolean("paired");String id=p.getString("deviceId"),fp=p.getString("fingerprint");Button item=button(format(p.getString("code"))+(paired?"  已添加":"  添加设备"));peers.addView(item);item.setOnClickListener(v->{if(!paired)queue(DirectoryCommand.begin(id,fp));else status.setText("已添加，画面互联将在下一阶段接入");});}
   for(int i=0;i<proposals.length();i++){JSONObject p=proposals.getJSONObject(i);String fp=p.getString("peerFingerprint"),id=p.getString("id");if(!DirectoryCommand.hex(fp,64)||!DirectoryCommand.hex(id,32))throw new IOException();if(p.getBoolean("localApproved"))continue;Button review=button("待确认的添加请求");peers.addView(review);review.setOnClickListener(v->review(id,fp));}
   if(devices.length()==0)peers.addView(text("暂无其他在线设备",14,MUTED));
  }catch(Exception e){stop("设备列表不可用");}
 }
 private void review(String id,String fp){
  try{String pair=PairingCode.compare(id,fingerprint,fp);CheckBox checked=new CheckBox(this);checked.setText("我已与对方核对配对码一致");LinearLayout box=new LinearLayout(this);box.setPadding(dp(22),dp(8),dp(22),dp(8));box.setOrientation(LinearLayout.VERTICAL);box.addView(text(pair,26,BLUE));box.addView(checked);
   AlertDialog dialog=new AlertDialog.Builder(this).setTitle("确认添加设备").setView(box).setNegativeButton("拒绝",(d,w)->queue(DirectoryCommand.decide(id,fp,false))).setPositiveButton("确认添加",(d,w)->{if(checked.isChecked()&&currentProposal(id,fp))queue(DirectoryCommand.decide(id,fp,true));}).create();
   dialog.setOnShowListener(d->{dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(false);checked.setOnCheckedChangeListener((v,on)->dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(on&&currentProposal(id,fp)));});dialog.show();
  }catch(Exception e){status.setText("添加请求已失效");}
 }
 private boolean currentProposal(String id,String fp){try{if(!connected||pending==null)return false;for(int i=0;i<pending.length();i++){JSONObject p=pending.getJSONObject(i);if(id.equals(p.getString("id"))&&fp.equals(p.getString("peerFingerprint"))&&java.time.Instant.parse(p.getString("expires")).isAfter(java.time.Instant.now()))return true;}}catch(Exception ignored){}return false;}
 private void queue(DirectoryCommand command){if(!connected||!commands.offer(command))status.setText("暂不能操作，请稍后重试");}
 private void stop(String note){
  generation.incrementAndGet();connected=false;commands.clear();pending=null;PrivateDirectoryClient active=client;client=null;if(active!=null)try{active.close();}catch(IOException ignored){}
  if(status!=null){status.setText(note);code.setText("— — —");peers.removeAllViews();updateButtons(false);}
 }
 @Override protected void onStop(){stop("已断开");super.onStop();}
 @Override protected void onDestroy(){stop("已断开");worker.shutdownNow();super.onDestroy();}
}
