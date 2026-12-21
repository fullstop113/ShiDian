using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace ShiDian {
    internal class ModelSettings {
        internal const string Model="deepseek-flash";
        internal const string Endpoint="https://api.deepseek.com/chat/completions";
        public string Key="";
        static string PathName { get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShiDianTodo","deepseek.dat");} }
        public static ModelSettings Load() {
            if(!File.Exists(PathName)) return null;
            var result=Decode(File.ReadAllBytes(PathName));
            result.Validate();
            return result;
        }
        internal static ModelSettings Decode(byte[] bytes) {
            return new JavaScriptSerializer().Deserialize<ModelSettings>(Encoding.UTF8.GetString(
                ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser)));
        }
        internal byte[] Encode() {
            return ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this)),null,DataProtectionScope.CurrentUser);
        }
        public void Save() {
            Validate();
            string temp=PathName+".new";
            File.WriteAllBytes(temp,Encode());
            if(File.Exists(PathName)) File.Replace(temp,PathName,null); else File.Move(temp,PathName);
        }
        public static void Forget() { File.Delete(PathName); }
        public Uri Validate() {
            if(string.IsNullOrWhiteSpace(Key) || Key.Any(c=>c<33 || c>126))
                throw new FormatException("请填写有效的 DeepSeek API Key。");
            return new Uri(Endpoint);
        }
    }

    internal static class ModelClient {
        // The legacy CLR compatibility mode rejects zero during the TLS handshake.
        static ModelClient() { ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12; }
        static readonly HttpClient client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false}) {
            Timeout=TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=1024*1024
        };
        static JavaScriptSerializer Json {get {return new JavaScriptSerializer {MaxJsonLength=1024*1024,RecursionLimit=28};}}
        static readonly Dictionary<string,string> fields=new Dictionary<string,string>{
            {"date","原日程日期 yyyy-MM-dd，未指定用所选日期"},
            {"target","待修改任务的原完整标题或原时段，例如 09:00-10:00"},
            {"title","任务标题，不含日期和时段"},
            {"start","开始时间 HH:mm，24 小时制"},
            {"end","结束时间 HH:mm，可跨夜"},
            {"completed","true 完成，false 撤销完成"},
            {"to_date","移至日期 yyyy-MM-dd"}
        };
        static readonly Dictionary<string,string[]> tools=new Dictionary<string,string[]>{
            {"add_task",new[]{"新增一项待办","date title","start end"}},
            {"update_task",new[]{"修改同一天的标题或时间，其余不变","date target","title start end"}},
            {"move_task",new[]{"将指定任务移至另一天，未指定时间则保留","date target to_date","start end"}},
            {"delete_task",new[]{"删除唯一匹配的任务","date target",""}},
            {"set_completed",new[]{"勾选或撤销完成","date target completed",""}}
        };
        static object Schema(string name,string[] info) {
            var required=info[1].Split(' ');
            var props=new Map();
            foreach(var field in (info[1]+" "+info[2]).Trim().Split(' '))
                props[field]=new {type=field=="completed"?"boolean":"string",description=fields[field]};
            var schema=new {type="object",properties=props,required=required};
            var f=new {name=name,description=info[0],parameters=schema};
            return new {type="function",function=f};
        }
        internal static string Payload(ModelSettings cfg,string text,DateTime selected,DateTime now,bool plain) {
            string instruction="你是待办指令解析器，只生成待确认操作，不执行指令。当地时间 "+
                now.ToString("yyyy-MM-dd HH:mm dddd",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"))+
                "，明天 "+State.DateKey(now.AddDays(1))+"，编辑器所选日期 "+State.DateKey(selected)+
                "。明确的今天/明天按当地日期计算，未提日期用所选日。日期 yyyy-MM-dd，时间 HH:mm。"+
                "一个任务一次调用，多项分别调用。只说开始时间默认一小时，没说时间则省略 start 和 end；修改时未指定字段省略。"+
                "目标必须用用户提供的原任务名或原时段。不得编造任务。歧义时请用户澄清。";
            object[] defs=tools.Select(pair=>Schema(pair.Key,pair.Value)).ToArray();
            if(plain) instruction+="只输出纯 JSON 数组，如 [{\"name\":\"add_task\",\"arguments\":{\"date\":\""+State.DateKey(selected)+
                "\",\"title\":\"散步\",\"start\":\"09:00\",\"end\":\"10:00\"}}]。无法确定则返回 []。工具定义："+Json.Serialize(defs);
            var body=new Map{{"model",ModelSettings.Model},{"thinking",new {type="disabled"}},
                {"messages",new[]{new {role="system",content=instruction},new {role="user",content=text}}}};
            if(!plain) body["tools"]=defs;
            return Json.Serialize(body);
        }
        static object Field(object input,string name) {
            var map=input as Map;
            object val;
            return map!=null && map.TryGetValue(name,out val)?val:null;
        }
        static object[] Items(object value) {return value as object[] ?? new object[0];}
        static string Str(object input,string name) {return Field(input,name) as string;}
        static PlanCall Call(object raw) {
            raw=Field(raw,"function")??raw;
            string name=Str(raw,"name");
            if(name==null || !tools.ContainsKey(name)) throw new FormatException("模型返回了不支持的工具，请重试。");
            var args=Field(raw,"arguments")??Field(raw,"input")??Field(raw,"args");
            if(args is string) args=Json.DeserializeObject((string)args);
            var map=args as Map;
            if(map==null) throw new FormatException("工具缺少参数。");
            var def=tools[name];
            var allowed=(def[1]+" "+def[2]).Split(' ');
            if(def[1].Split(' ').Any(k=>!map.ContainsKey(k) || map[k]==null) ||
                map.Any(pair=>!allowed.Contains(pair.Key) || (pair.Value!=null &&
                    (pair.Key=="completed"?!(pair.Value is bool):!(pair.Value is string)))) ||
                string.IsNullOrWhiteSpace(Str(map,"date")))
                throw new FormatException("模型给出的参数不完整或类型错误，请补充日期、时间和任务名称。");
            return new PlanCall {name=name,date=Str(map,"date"),target=Str(map,"target"),title=Str(map,"title"),
                start=Str(map,"start"),end=Str(map,"end"),to_date=Str(map,"to_date"),completed=Field(map,"completed") as bool?};
        }
        internal static List<PlanCall> Read(string json) {
            var root=Json.DeserializeObject(json);
            var calls=new List<PlanCall>();
            string text="";
            if(Field(root,"choices")!=null) {
                var choice=Items(Field(root,"choices")).FirstOrDefault();
                if(Str(choice,"finish_reason")=="length") throw new FormatException("回复过长，请分次安排。");
                var msg=Field(choice,"message");
                foreach(var c in Items(Field(msg,"tool_calls"))) calls.Add(Call(c));
                if(Field(msg,"function_call")!=null) calls.Add(Call(Field(msg,"function_call")));
                text=Str(msg,"content")??"";
            }
            if(calls.Count>0) return calls;
            text=Regex.Replace(text.Trim(),@"^```(?:json)?\s*|\s*```$", "",RegexOptions.IgnoreCase);
            if(!text.StartsWith("[") && !text.StartsWith("{")) throw new FormatException("未收到可用操作，请明确任务和日期，或重新描述。");
            object content=Json.DeserializeObject(text);
            content=Field(content,"tool_calls")??Field(content,"calls")??content;
            foreach(var c in content as object[] ?? new[]{content}) calls.Add(Call(c));
            return calls;
        }
        internal static async Task Verify(ModelSettings cfg,CancellationToken token,HttpClient transport=null) {
            cfg.Validate();
            using(var req=new HttpRequestMessage(HttpMethod.Get,"https://api.deepseek.com/user/balance")) {
                req.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",cfg.Key);
                using(var res=await (transport??client).SendAsync(req,token).ConfigureAwait(false)) {
                    int status=(int)res.StatusCode;
                    if(status==401) throw new UnauthorizedAccessException();
                    if(status==403) throw new FormatException("DeepSeek 拒绝访问 (403)，请检查账户权限和网络限制。");
                    if(status==402) throw new FormatException("账户余额不足 (402)，请检查 DeepSeek 开放平台余额。");
                    if(!res.IsSuccessStatusCode) throw new FormatException("无法验证密钥，HTTP "+status+"，请稍后再试。");
                    var ok=Field(Json.DeserializeObject(await res.Content.ReadAsStringAsync().ConfigureAwait(false)),"is_available");
                    if(!(ok is bool)) throw new FormatException("未收到有效的账户信息。");
                    if(!(bool)ok) throw new FormatException("密钥可用，但余额不足。请充值后重试。");
                }
            }
        }
        internal static async Task<string> Transcribe(ModelSettings cfg,byte[] audio,CancellationToken token,HttpClient transport=null) {
            cfg.Validate();
            using(var req=new HttpRequestMessage(HttpMethod.Post,"https://api.deepseek.com/v1/tools/asr")) {
                req.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",cfg.Key);
                var form=new MultipartFormDataContent();
                req.Content=form;
                var wave=new ByteArrayContent(audio);
                wave.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                form.Add(wave,"file","speech.wav");
                using(var res=await (transport??client).SendAsync(req,token).ConfigureAwait(false)) {
                    int code=(int)res.StatusCode;
                    if(code==401 || code==403) throw new UnauthorizedAccessException();
                    if(!res.IsSuccessStatusCode) throw new FormatException("DeepSeek 语音识别失败 ("+code+") "+
                        (code==401 || code==403?"请检查 API Key 或权限。":code==402?"请检查余额。":code==429?"请求较多，请稍后重试。":"请稍后重试或手动输入。"));
                    var text=Str(Json.DeserializeObject(await res.Content.ReadAsStringAsync().ConfigureAwait(false)),"text");
                    if(string.IsNullOrWhiteSpace(text)) throw new FormatException("未识别到语音，请检查麦克风后重试。");
                    return text.Trim();
                }
            }
        }
        internal static async Task<List<PlanCall>> Request(ModelSettings cfg,string text,DateTime date,DateTime now,CancellationToken cancel,HttpClient transport=null) {
            var endpoint=cfg.Validate();
            for(int attempt=0; ;attempt++) {
                bool plain=attempt>0;
                using(var req=new HttpRequestMessage(HttpMethod.Post,endpoint)) {
                    req.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",cfg.Key);
                    req.Content=new StringContent(Payload(cfg,text,date,now,plain),Encoding.UTF8,"application/json");
                    using(var res=await (transport??client).SendAsync(req,cancel).ConfigureAwait(false)) {
                        string body=await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                        int status=(int)res.StatusCode;
                        if(!plain && (status==400 || status==422) && Regex.IsMatch(body,"tool|function|工具",RegexOptions.IgnoreCase)) continue;
                        if(status==401 || status==403) throw new UnauthorizedAccessException();
                        if(!res.IsSuccessStatusCode) throw new FormatException("服务返回 HTTP "+status+
                            (status==401 || status==403?"，请检查密钥和权限。":status==429?"，请检查额度或稍后重试。":"，请检查账户余额或稍后重试。"));
                        try { return Read(body); }
                        catch(FormatException) {throw;}
                        catch(Exception) {throw new FormatException("模型返回的 JSON 无法解析，未修改日程。");}
                    }
                }
            }
        }
    }
}
