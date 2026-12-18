using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace ClawBridge {
 public class Instance {
  public string distro="",user="",config="",cli="";
  public string Label {get{return user+" @ "+distro;}}
  public bool Same(Instance b){return b!=null && b.distro==distro && b.user==user && b.config==config;}
  public override string ToString(){return Label+"    ·    "+config;}
  public void Check(bool probe) {
   if(String.IsNullOrWhiteSpace(distro) || !Regex.IsMatch(distro,@"\A[\p{L}\p{N}_][\p{L}\p{N}_ .-]*\z"))
    throw new Problem("请选择有效的 WSL 发行版。");
   if((!probe || !String.IsNullOrEmpty(user)) && !Regex.IsMatch(user??"", @"\A[\p{L}\p{N}_][\p{L}\p{N}_.-]*\$?\z"))
    throw new Problem("Linux 用户名无效，请选择实际的 WSL 用户。");
   if(probe)return;
   foreach(var path in new[]{config,cli}) {
    if(String.IsNullOrEmpty(path) && !String.IsNullOrEmpty(config))continue;
    if(String.IsNullOrWhiteSpace(path) || !(path.StartsWith("/") || path.StartsWith("~/")) ||
      path.StartsWith("//") || path.Split('/').Contains("..") || path.Any(Char.IsControl))
     throw new Problem("请填写以 / 或 ~/ 开头的 Linux 路径。");
   }
   if(!config.EndsWith(".json",StringComparison.Ordinal))throw new Problem("请填写配置文件完整路径，包含 .json 文件名。");
   if(!String.IsNullOrEmpty(cli) && !cli.EndsWith("/openclaw",StringComparison.Ordinal))
    throw new Problem("CLI 路径需要指向名为 openclaw 的可执行文件。");
  }
 }
 class Preferences {
  public Instance selected=null;
  public string database="";
  static readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClawBridge","settings-v2.json");
  public static Preferences Load(){return Read(file);}
  internal static Preferences Read(string file){
   try {
    if(File.Exists(file)){
     var p=Json.Decode<Preferences>(File.ReadAllText(file));
     if(p!=null)return p;
    }
   } catch {}
   return new Preferences();
  }
  public void Save(){Write(file);}
  internal void Write(string file){
   Directory.CreateDirectory(Path.GetDirectoryName(file));
   var s=selected;
   var setting=new {database,selected=s==null?null:new {s.distro,s.user,s.config,s.cli}};
   var temp=file+"."+Guid.NewGuid().ToString("N");
   File.WriteAllText(temp,Json.Encode(setting),new UTF8Encoding(false));
   if(File.Exists(file))File.Replace(temp,file,null);
   else File.Move(temp,file);
  }
 }
 static class Databases {
  public static readonly string Default=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".cc-switch\cc-switch.db");
  public static bool Local(string path){
   return !String.IsNullOrEmpty(path) && Regex.IsMatch(path,@"\A[A-Za-z]:[\\/]") &&
    path.IndexOf(':',2)<0 && path.EndsWith(".db",StringComparison.OrdinalIgnoreCase);
  }
  public static string Resolve(string path){
   if(String.IsNullOrWhiteSpace(path))return Auto();
   path=Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
   if(!Regex.IsMatch(path,@"\A[A-Za-z]:[\\/]"))throw new Problem("请使用本地盘符下的 CC Switch 数据库路径。");
   if(Directory.Exists(path))path=Path.Combine(path,"cc-switch.db");
   if(!Local(path))throw new Problem("请指定 CC Switch 的 .db 文件或所在目录。");
   return Path.GetFullPath(path);
  }
  public static string Auto(){
   string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
   string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
   foreach(string root in new[]{roaming,local}){
    try {
     var file=Path.Combine(root,@"com.ccswitch.desktop\app_paths.json");
     if(!File.Exists(file))continue;
     var settings=Json.Decode<Map>(File.ReadAllText(file));
     foreach(string key in new[]{"app_config_dir","appConfigDir","app_config_dir_override","appConfigDirOverride","config_dir","configDir","data_dir","dataDir"}){
      string value=Json.Get(settings,key);
      if(String.IsNullOrWhiteSpace(value))continue;
      var path=Resolve(value);
      if(File.Exists(path))return path;
     }
    } catch {}
   }
   foreach(var file in new[]{Default,Path.Combine(roaming,@"com.ccswitch.desktop\cc-switch.db"),
       Path.Combine(local,@"com.ccswitch.desktop\cc-switch.db"),Path.Combine(roaming,@"cc-switch\cc-switch.db")})
    if(File.Exists(file))return file;
   return Default;
  }
 }
 class Scan {
  public List<Instance> instances=new List<Instance>();
  public List<string> distros=new List<string>();
  public Dictionary<string,Reply> reports=new Dictionary<string,Reply>();
  public List<string> status=new List<string>();
  public static string[] Names(byte[] bytes){
   var enc=bytes.Length>1 && ((bytes[0]==255 && bytes[1]==254)||bytes[1]==0 || bytes.Contains((byte)0))?Encoding.Unicode:Encoding.UTF8;
   return enc.GetString(bytes).TrimStart('\uFEFF').Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
    .Select(x=>x.Trim()).Where(x=>x!="" && !x.StartsWith("docker-desktop",StringComparison.OrdinalIgnoreCase) &&
      !x.StartsWith("rancher-desktop",StringComparison.OrdinalIgnoreCase) && !x.StartsWith("podman-machine",StringComparison.OrdinalIgnoreCase))
    .Distinct().ToArray();
  }
  static string[] List(){
   var exe=Path.Combine(Environment.SystemDirectory,"wsl.exe");
   if(!File.Exists(exe))throw new Problem("未找到 WSL，请安装 Windows 子系统和 Linux 发行版。");
   using(var proc=Process.Start(new ProcessStartInfo(exe,"--list --quiet"){
     UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true}))
   using(var mem=new MemoryStream()){
    proc.StandardInput.Close();
    var stdout=proc.StandardOutput.BaseStream.CopyToAsync(mem);
    var stderr=proc.StandardError.ReadToEndAsync();
    if(!proc.WaitForExit(15000)){try{proc.Kill();}catch{}throw new Problem("列出 WSL 发行版超时，请检查 WSL 服务。");}
    if(proc.ExitCode!=0 || !Task.WaitAll(new Task[]{stdout,stderr},3000))
     throw new Problem("WSL 未就绪，请检查 Windows 的 WSL 功能和 Linux 发行版。");
    return Names(mem.ToArray());
   }
  }
  public static Scan Find(Instance saved){
   var result=new Scan();
   try{
    result.distros.AddRange(List());
    if(result.distros.Count==0)result.status.Add("没有检测到常规 WSL 发行版，请先安装 Linux。");
    foreach(var name in result.distros){
     try {
      var reply=Gateway.Probe(name,"");
      result.Record(name,reply);
      if(saved!=null && saved.distro==name && saved.user!=reply.user && reply.users.Contains(saved.user))
       result.Record(name,Gateway.Probe(name,saved.user));
     }catch(Exception e){result.status.Add(name+"    ·    "+Problem.Explain(e));}
    }
   }catch(Exception e){result.status.Add(e is Problem?e.Message:"无法列出发行版，请检查 WSL 服务。");}
   return result;
  }
  public void Record(string name,Reply reply){
   reports[name]=reply;
   var hasCli=reply.clis.Length>0;
   status.Add(name+"  /  "+reply.user+"    ·    Python "+reply.python+"    ·    "+
      (reply.configs.Length==0?"常用位置没有配置":reply.configs.Length+" 个配置")+"    ·    "+
      (hasCli?"已找到 CLI":"未找到 openclaw 命令"));
   foreach(var path in reply.configs){
    var item=new Instance{distro=name,user=reply.user,config=path,cli=reply.clis.FirstOrDefault()??""};
    if(!instances.Any(item.Same))instances.Add(item);
   }
  }
  public Instance Pick(Instance saved){
   if(saved!=null)return distros.Contains(saved.distro)?saved:null;
   return instances.Count==1?instances[0]:null;
  }
 }
}