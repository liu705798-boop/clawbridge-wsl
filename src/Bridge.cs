using System;
using System.IO;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace ClawBridge {
    class Problem : Exception {
        public Problem(string message) : base(message) {}
        public static string Explain(Exception e) {
            return e is Problem ? e.Message : "无法完成操作。请检查配置格式，刷新后重试。";
        }
    }
    public class Model {
        public string id, name;
    }
    public class Provider {
        public string id, name, baseUrl, api, tag, ua, revision, warning;
        public bool hasKey, profile, extraHeaders;
        public Model[] models;
        public string Title { get { return String.IsNullOrWhiteSpace(name) ? id : name; } }
        public string Url { get { return String.IsNullOrEmpty(baseUrl) ? "地址未设置或已隐藏" : baseUrl; } }
    }
    public class Reply {
        public string error, revision, defaultModel, undo, config, archive, backup, key;
        public string ccDefaultModel;
        public int count;
        public Provider[] rows;
        public string[] reserved, users, configs, clis;
        public string user, home, python, blocked;
        internal Instance location;
    }
    public class ProviderDraft {
        public string id, name, baseUrl, api, apiKey, ua;
        public string[] models;
        public bool keepKey;
    }
    class Json {
        public static string Encode(object value) { return new JavaScriptSerializer().Serialize(value); }
        public static T Decode<T>(string json) { return new JavaScriptSerializer().Deserialize<T>(json); }
        public static string Get(Map map, string key) {
            object item;
            return map != null && map.TryGetValue(key, out item) ? item as string ?? "" : "";
        }
        public static string Hash(string s) {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").ToLowerInvariant();
        }
    }
    // The database is opened SQLITE_OPEN_READONLY, even while CC Switch is running.
    class SwitchDb {
        const string Lib = "winsqlite3.dll";
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr statement, IntPtr tail);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
        static string Text(IntPtr stmt, int col) { return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,col)) ?? ""; }
        public static string FileName = Databases.Default;
        static byte[] Utf(string value) { return Encoding.UTF8.GetBytes(value + "\0"); }
        static void Each(Action<string,string,string> callback) {
            IntPtr db = IntPtr.Zero, st = IntPtr.Zero;
            try {
                if (!Databases.Local(FileName) || !File.Exists(FileName))
                    throw new Problem("未找到 CC Switch 数据库。请在「环境设置」中选择 cc-switch.db。");
                if (sqlite3_open_v2(Utf(FileName), out db, 1, IntPtr.Zero) != 0)
                    throw new Problem("无法打开 CC Switch 数据库。请确认已在本机运行过 CC Switch。");
                sqlite3_busy_timeout(db,2500);
                const string sql = "SELECT id,name,settings_config FROM providers WHERE app_type='openclaw' ORDER BY sort_index,created_at,id";
                if (sqlite3_prepare_v2(db,Utf(sql),-1,out st,IntPtr.Zero) != 0)
                    throw new Problem("无法读取 CC Switch 的 OpenClaw 供应商表，请检查软件版本。");
                int rc;
                while ((rc = sqlite3_step(st)) == 100) callback(Text(st,0), Text(st,1), Text(st,2));
                if (rc != 101) throw new Problem("CC Switch 正忙，请稍后刷新。");
            } finally {
                if (st != IntPtr.Zero) sqlite3_finalize(st);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
        }
        public static List<Provider> List(string salt) {
            var output = new List<Provider>();
            Each((id,name,raw) => {
                var p = new Provider { id=id, name=name, revision=Json.Hash(salt+raw), models=new Model[0] };
                try {
                    var map = Json.Decode<Map>(raw);
                    string key = Json.Get(map,"apiKey"), url = Json.Get(map,"baseUrl");
                    Uri uri;
                    if (Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.UserInfo=="" && uri.Query=="" && uri.Fragment=="" && (uri.Scheme=="https" || (uri.Scheme=="http" && uri.IsLoopback))) p.baseUrl=url;
                    p.api = Json.Get(map,"api");
                    p.hasKey=key.Length>0;
                    p.tag=p.hasKey ? Json.Hash(salt+key) : "";
                    p.models=map.ContainsKey("models") ? Json.Decode<Model[]>(Json.Encode(map["models"])) ?? new Model[0] : new Model[0];
                    var headers=map.ContainsKey("headers") ? map["headers"] as Map : null;
                    p.ua=Json.Get(headers,"User-Agent");
                    if (String.IsNullOrEmpty(p.baseUrl)) p.warning="请在 CC Switch 中填写有效的 HTTPS 接口地址。";
                    else if (!p.hasKey || key.Trim()!=key || new[]{"$", "env:", "file:", "secret:", "store:"}.Any(a=>key.StartsWith(a,StringComparison.Ordinal)) || key.Contains("***") || key.Contains("••") || key.Contains("__REDACTED__"))
                        p.warning="需要 CC Switch 中直接配置的 API Key。";
                    else if (p.api=="") p.warning="缺少 API 类型。";
                    else if (headers!=null && headers.Keys.Any(x=>x!="User-Agent")) p.warning="含额外请求头，暂不支持自动导入。";
                    else if (p.models.Length==0 || p.models.Any(x=>x==null || String.IsNullOrWhiteSpace(x.id) || x.id!=x.id.Trim() || x.id.IndexOfAny(new[]{'\r','\n','\0'})>=0) || p.models.Select(x=>x.id).Distinct().Count()!=p.models.Length)
                        {p.warning="请检查 CC Switch 中的模型 ID 是否为空或重复。"; p.models=new Model[0];}
                } catch { p.warning="配置格式异常，请在 CC Switch 检查此供应商。"; p.models=new Model[0]; }
                output.Add(p);
            });
            return output;
        }
        public static string DefaultModel() {
            string result="";
            IntPtr db=IntPtr.Zero, st=IntPtr.Zero;
            try {
                if (!Databases.Local(FileName) || !File.Exists(FileName)) return "";
                if (sqlite3_open_v2(Utf(FileName), out db, 1, IntPtr.Zero)!=0) return "";
                const string sql="SELECT value FROM settings WHERE key='common_config_openclaw' LIMIT 1";
                if (sqlite3_prepare_v2(db,Utf(sql),-1,out st,IntPtr.Zero)!=0) return "";
                if (sqlite3_step(st)==100) {
                    var map=Json.Decode<Map>(Text(st,0));
                    var defaults=map.ContainsKey("agents")?map["agents"] as Map:null;
                    var inner=defaults!=null && defaults.ContainsKey("defaults")?defaults["defaults"] as Map:null;
                    var model=inner!=null && inner.ContainsKey("model")?inner["model"] as Map:null;
                    result=model==null?"":Json.Get(model,"primary");
                }
            } catch {} finally { if(st!=IntPtr.Zero)sqlite3_finalize(st); if(db!=IntPtr.Zero)sqlite3_close(db); }
            return result;
        }
        public static Map Source(Provider p, string salt, string[] ids) {
            Map source=null;
            Each((id,name,raw)=>{
                if (id!=p.id || name!=p.name || Json.Hash(salt+raw)!=p.revision) return;
                var map=Json.Decode<Map>(raw);
                var next=new Map();
                foreach(var field in new[]{"baseUrl","api","apiKey","headers"})
                    if(map.ContainsKey(field)) next[field]=map[field];
                var models=Json.Decode<Map[]>(Json.Encode(map["models"])).Where(x=>ids.Contains(Json.Get(x,"id"))).ToArray();
                if (ids.Length>0 && models.Length==ids.Length) {
                    next["models"]=models;
                    source=next;
                }
            });
            if (source==null) throw new Problem("CC Switch 配置已变化，请刷新后重新选择。");
            return source;
        }
    }

    class Plan {
        public Provider From, To, Related;
        public string Target, Note, Status;
        public Model[] Extra;
        public bool Create { get { return To==null; } }
        public bool Ready { get { return From.warning==null && Extra.Length>0; } }
        public static string Prefix(string id) {
            string clean=Regex.Replace(id.ToLowerInvariant(),"[^a-z0-9_-]+","-").Trim('-','_');
            if (clean.Length==0 || clean.Length>65) clean=Json.Hash(id).Substring(0,12);
            return "ccswitch-"+clean;
        }
        public static Plan Make(Provider p, Reply state) {
            Provider[] rows=state.rows;
            var reserved=state.reserved ?? new string[0];
            string prefix=Prefix(p.id);
            var same=rows.Where(q=>!String.IsNullOrEmpty(q.baseUrl) && !String.IsNullOrEmpty(p.baseUrl) &&
                q.baseUrl.TrimEnd('/')==p.baseUrl.TrimEnd('/')).OrderBy(q=>q.id==prefix ? 0 : q.id==prefix+"-win" ? 1 : 2).ThenBy(q=>q.id,StringComparer.Ordinal).ToList();
            Provider match=same.FirstOrDefault(q=>!q.extraHeaders && p.hasKey && !String.IsNullOrEmpty(p.tag) && q.tag==p.tag && q.api==p.api && (q.ua??"")== (p.ua??"") && Regex.IsMatch(q.id,"^[a-z0-9][a-z0-9_-]{0,100}$"));
            var plan=new Plan { From=p, To=match, Related=match ?? same.FirstOrDefault() ?? rows.FirstOrDefault(q=>q.id==prefix) };
            plan.Extra=p.models.Where(m=>m!=null && (match==null || !match.models.Any(n=>n.id==m.id))).ToArray();
            if(match!=null) {
                plan.Target=match.id;
                plan.Status=plan.Extra.Length==0 ? "已导入" : "待补充";
                plan.Note="地址、Key 和接口类型一致。只补充缺少的模型，原有模型与参数保持不变。";
            } else {
                int i=1;
                plan.Target=prefix;
                while(reserved.Contains(plan.Target) || rows.Any(q=>q.id==plan.Target)) {plan.Target=prefix+"-win"+(i==1?"":i.ToString()); i++;}
                string why=same.Count==0 ? (plan.Related==null?"WSL 中没有同地址的供应商。":"已有同名供应商，地址不同。")
                    : (same.All(q=>q.tag!=p.tag) ? "同一地址的 Key 不同或无法直接比较。" : "接口类型、请求头或供应商标识不同。");
                plan.Status=plan.Related==null?"可导入":"单独新增";
                plan.Note=why+"将新建独立供应商，原配置保留。";
            }
            if (p.warning!=null) { plan.Note=p.warning; plan.Status="需检查"; }
            return plan;
        }
    }

    class Gateway {
        
        static readonly Dictionary<string,string> messages=new Dictionary<string,string> {
            {"changed","WSL 配置在预览后有变化，请刷新后重试。"},
            {"busy","已有导入任务正在执行，请稍后刷新。"},
            {"conflict","目标供应商不匹配，已阻止覆盖。请刷新后重试。"},
            {"missing","未找到 WSL 配置文件，或文件为符号链接。"},
            {"permission","WSL 配置权限不符合要求，已取消写入。请检查 Linux 用户、配置文件及其目录权限。"},
            {"invalid_json","配置需为不含重复字段及外部引用的标准 JSON。"},
            {"path","请核对 Linux 配置文件的绝对路径。"},
            {"user","Linux 用户和所选用户不一致，请重新检测。"},
            {"python","需要在对应发行版内安装 Python 3.8 或更高版本。"},
            {"cli_path","未找到 openclaw 可执行文件，请检查 CLI 路径。"},
            {"not_claw","文件中没有识别到 OpenClaw 配置，请重新选择。"},
            {"bad_url","请在 CC Switch 中检查接口地址。"},
            {"bad_key","密钥缺失或为引用，无法直接读取。"},
            {"bad_model","模型 ID 为空或重复。"},
            {"bad_provider","请检查供应商 ID 和 API 类型。"},
            {"unsupported","此供应商含有不支持的请求头。"},
            {"invalid","OpenClaw 校验未通过，未替换原文件。"},
            {"cli","无法完成 OpenClaw 配置校验，已取消写入。"},
            {"backup","备份不可用，已取消操作。"},
            {"check_manually","配置在写入期间发生变化，请刷新并检查 WSL 中的实际内容。"},
            {"rolled_back","写入后的校验未通过，已恢复原文件。"}
            ,{"default_model","请选择 WSL 中已存在的供应商和模型。"}
            ,{"provider_exists","供应商 ID 已存在，请换一个 ID。"}
            ,{"provider_missing","未找到要修改或删除的供应商，请刷新后重试。"}
            ,{"provider_default","该供应商正在被默认模型使用，请先切换默认模型再删除。"}
            ,{"provider_invalid","供应商 ID、接口地址、API 类型、Key 或模型列表不符合要求。"}
        };
        static Reply Call(Instance instance, object request, bool probe=false) {
            if(instance==null)throw new Problem("请在「环境设置」选择一个 WSL 实例。");
            instance.Check(probe);
            var data=new {target=instance,request};
            var prefix="-d "+(instance.distro.Contains(" ")?"\""+instance.distro+"\"":instance.distro)+" "+
                (String.IsNullOrEmpty(instance.user)?"":"-u "+instance.user+" ");
            byte[] code;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("worker.py"))
            using(var buf=new MemoryStream()) { stream.CopyTo(buf); code=buf.ToArray(); }
            byte[] input=Encoding.UTF8.GetBytes(Json.Encode(data));
            var psi=new ProcessStartInfo {
                FileName=Path.Combine(Environment.SystemDirectory,"wsl.exe"),
                Arguments=prefix+"--cd / --exec python3 -I -c \"import sys;exec(compile(sys.stdin.buffer.read("+code.Length+"),'bridge','exec'))\"",
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardOutput=true,
                RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8
            };
            Reply result;
            try {
                using(var proc=Process.Start(psi)) {
                    var stdout=proc.StandardOutput.ReadToEndAsync();
                    var stderr=proc.StandardError.ReadToEndAsync();
                    var write=Task.Run(()=>{
                        using(var pipe=proc.StandardInput.BaseStream) {
                            pipe.Write(code,0,code.Length);
                            pipe.Write(input,0,input.Length);
                        }
                    });
                    if(!proc.WaitForExit(probe?18000:70000)) {
                        try { proc.Kill(); } catch {}
                        throw new Problem("WSL 超时，请刷新并检查实际配置。");
                    }
                    if(proc.ExitCode!=0) {
                        var errorText=(stdout.Result+stderr.Result).Replace("\0","");
                        if(errorText.Contains("DISTRO_NOT_FOUND"))throw new Problem("未找到所选 WSL 发行版，请重新扫描。");
                        if(errorText.Contains("USER_NOT_FOUND")||errorText.Contains("getpwnam"))throw new Problem("未找到指定的 Linux 用户，请检查用户名。");
                        if(errorText.Contains("python3") || proc.ExitCode==127)throw new Problem("无法启动 python3，请在此发行版安装 Python 3.8 或以上版本。");
                        throw new Problem("WSL 启动失败，请检查发行版状态、Linux 用户及 python3。");
                    }
                    if(!Task.WaitAll(new Task[]{stdout,stderr,write},4000))
                        throw new Problem("无法运行检测，请检查 Linux 用户和发行版内的 python3（3.8+）。");
                    result=Json.Decode<Reply>(stdout.Result);
                    if(result==null) throw new InvalidDataException();
                }
            } catch(Problem) { throw; }
              catch {throw new Problem("无法读取 WSL 返回值。请检查发行版、用户及 Linux 内的 Python 3.8+。");}
              finally {Array.Clear(input,0,input.Length);}
            string error;
            if(result.error!=null) throw new Problem(messages.TryGetValue(result.error,out error)?error:"操作未完成。请检查 WSL 文件权限、磁盘空间和配置格式。");
            return result;
        }
        public static Reply Probe(string distro,string user) {
            return Call(new Instance{distro=distro,user=user},new{op="detect"},true);
        }
        public static Reply Read(Instance instance,string salt) {
            var result=Call(instance,new{op="list",salt});
            result.location=instance;
            return result;
        }
        public static Reply ShowKey(Provider p, Reply snapshot, string salt) {
            if(!p.hasKey || String.IsNullOrEmpty(p.tag)) throw new Problem("此供应商没有可直接查看的密钥。");
            return Call(snapshot.location,new{op="show",revision=snapshot.revision,target=p.id,salt});
        }
        public static Reply Add(Plan plan, string[] ids, Reply target, string salt) {
            if(!plan.Ready || ids.Length==0 || ids.Any(id=>!plan.Extra.Any(x=>x.id==id))) throw new Problem("请选择待添加的模型。");
            var source=SwitchDb.Source(plan.From,salt,ids);
            return Call(target.location,new{op="add",sourceId=plan.From.id,sourceTitle=plan.From.Title,target=plan.Target,revision=target.revision,create=plan.Create,source});
        }
        public static Reply SetDefault(Reply state, string model) {
            return Call(state.location,new{op="set_default",revision=state.revision,model});
        }
        public static Reply SaveProvider(Reply state, ProviderDraft provider, bool create) {
            return Call(state.location,new{op="save_provider",revision=state.revision,create,provider});
        }
        public static Reply DeleteProvider(Reply state, string id) {
            return Call(state.location,new{op="delete_provider",revision=state.revision,target=id});
        }
    }
}
