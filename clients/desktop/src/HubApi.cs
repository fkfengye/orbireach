using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace RemoteLink {
 public sealed class HubException:Exception { public int Status {get;private set;} public HubException(string msg,int status):base(msg){Status=status;} }
 public sealed class HubApi:IDisposable {
  readonly HttpClient http;
  readonly JavaScriptSerializer json=new JavaScriptSerializer(){MaxJsonLength=131072};
  public Uri BaseUri {get;private set;}
  public Credentials Identity {get;private set;}
  public HubConfig Config{get;private set;}
  public HubApi(string uri){
   Uri parsed;if(!Uri.TryCreate(uri.Trim(),UriKind.Absolute,out parsed)||(!parsed.IsLoopback&&parsed.Scheme!="https")||(parsed.Scheme!="https"&&parsed.Scheme!="http")||!String.IsNullOrEmpty(parsed.UserInfo)||parsed.AbsolutePath!="/"||!String.IsNullOrEmpty(parsed.Query)||!String.IsNullOrEmpty(parsed.Fragment))throw new ArgumentException("只允许本机 HTTP 或合法 HTTPS 服务地址（不包含路径、凭据）。");
   BaseUri=parsed;
   var h=new HttpClientHandler(){AllowAutoRedirect=false,UseCookies=false};
   if(parsed.IsLoopback)h.UseProxy=false;
   http=new HttpClient(h){Timeout=TimeSpan.FromSeconds(7)};
  }
  async Task<T> Send<T>(string path,object body=null){
   using(var req=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,new Uri(BaseUri,"api/"+path))){
    if(Identity!=null)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",Identity.token);
    if(body!=null)req.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json");
    using(var resp=await http.SendAsync(req)){
     string raw=await resp.Content.ReadAsStringAsync();
     if(!resp.IsSuccessStatusCode)throw new HubException("服务拒绝本次请求 ("+(int)resp.StatusCode+")",(int)resp.StatusCode);
     return json.Deserialize<T>(raw);
    }
   }
  }
  public async Task Register(string secret,string name,bool share){Config=await Send<HubConfig>("config");if(Config.scope!="view")throw new InvalidOperationException("服务协议版本不兼容");Identity=await Send<Credentials>("register",new{secret=secret,name=name,canShare=share});}
  public Task<PollResult> Poll(){return Send<PollResult>("poll");}
  public Task<Session> Request(string target){return Send<Session>("request",new{target=target});}
  public Task<Session> Decide(string id,bool accept){return Send<Session>("decide",new{id=id,accept=accept});}
  public Task<object> Signal(string id,string kind,string sdp){return Send<object>("signal",new{id=id,kind=kind,sdp=sdp});}
  public Task<object> End(string id){return Send<object>("end",new{id=id});}
  public async Task Logout(){if(Identity!=null){try{await Send<object>("logout",new{});}finally{Identity=null;}}}
  public void Dispose(){http.Dispose();}
 }
}