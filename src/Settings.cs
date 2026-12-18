using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ClawBridge {
 public partial class MainWindow {
  Preferences prefs=Preferences.Load();
  Scan scan=new Scan();
  Instance active;
  bool changing,automatic;
  bool CanWrite {get{return state!=null && String.IsNullOrEmpty(state.blocked);}}
  void SettingsClick(object sender,RoutedEventArgs e){ShowPage(3);}
  async void RescanClick(object sender,RoutedEventArgs e){await Discover(false);}
  async Task Discover(bool first){
   Busy(true);
   overview.Text=envHeadline.Text="正在检查 WSL 发行版和 OpenClaw 安装位置…";
   conn.Text="检测环境中";
   settingsNote.Text="";
   scan=await Task.Run(()=>Scan.Find(prefs.selected));
   active=scan.Pick(prefs.selected);
   automatic=String.IsNullOrWhiteSpace(prefs.database);
   try{SwitchDb.FileName=Databases.Resolve(prefs.database);}
   catch{SwitchDb.FileName="";}
   dbBox.Text=automatic?SwitchDb.FileName:prefs.database;
   changing=true;
   distroBox.ItemsSource=scan.distros;
   changing=false;
   RefreshOptions(active);
   if(active!=null)Fill(active);
   else {
    changing=true;
    distroBox.Text="";userBox.Text="";configBox.Text="";cliBox.Text="";
    changing=false;
    if(prefs.selected!=null)settingsNote.Text="上次选择的发行版不在列表中，请重新选择。";
    else if(scan.instances.Count>1)settingsNote.Text="找到多个实例，请明确选择一个，再点「验证并应用」。";
    else if(scan.distros.Count==1)DefaultUser(scan.distros[0]);
   }
   await Reload();
   if(first && (state==null || !CanWrite || sources.Count==0))ShowPage(3);
  }
  void RefreshOptions(Instance pick) {
   changing=true;
   instancesBox.ItemsSource=null;
   var list=scan.instances.ToList();
   if(pick!=null && !list.Any(pick.Same))list.Add(pick);
   instancesBox.ItemsSource=list.Cast<object>().Concat(new object[]{"手动指定发行版、用户和路径"}).ToList();
   int idx=pick==null?-1:list.FindIndex(pick.Same);
   instancesBox.SelectedIndex=idx<0?list.Count:idx;
   changing=false;
   envHeadline.Text="已检测 "+scan.distros.Count+" 个发行版    ·    找到 "+scan.instances.Count+" 个配置文件";
   envReport.Text=String.Join("\n",scan.status);
  }
  void Fill(Instance item){
   changing=true;
   distroBox.Text=item.distro;
   Reply probe;scan.reports.TryGetValue(item.distro,out probe);
   userBox.ItemsSource=probe==null?null:probe.users;
   userBox.Text=item.user;
   bool ok=probe!=null && probe.user==item.user;
   configBox.ItemsSource=ok?probe.configs:null;
   cliBox.ItemsSource=ok?probe.clis:null;
   configBox.Text=item.config;cliBox.Text=item.cli;
   changing=false;
  }
  void DefaultUser(string distro){
   Reply r;scan.reports.TryGetValue(distro,out r);
   Fill(new Instance{distro=distro,user=r==null?"":r.user,
     config=r!=null && r.configs.Length==1?r.configs[0]:"",
     cli=r==null?"":r.clis.FirstOrDefault()??""});
  }
  void ChooseInstance(object sender,SelectionChangedEventArgs e){
   if(changing)return;
   var item=instancesBox.SelectedItem as Instance;
   if(item!=null)Fill(item);
   settingsNote.Text="核对下方的路径后，点击右上角「验证并应用」切换实例。";
  }
  void Manual(){
   changing=true;
   instancesBox.SelectedIndex=instancesBox.Items.Count-1;
   changing=false;
  }
  void ChangeDistro(object sender,SelectionChangedEventArgs e){
   if(changing || distroBox.SelectedItem==null)return;
   Manual();DefaultUser((string)distroBox.SelectedItem);
  }
  void ChangeUser(object sender,SelectionChangedEventArgs e){
   if(changing || userBox.SelectedItem==null)return;
   Manual();configBox.ItemsSource=cliBox.ItemsSource=null;
   configBox.Text=cliBox.Text="";
   settingsNote.Text="点击「检测用户」查找该用户的配置。";
  }
  async void ProbeUser(object sender,RoutedEventArgs e){
   string distro=distroBox.Text.Trim(),user=userBox.Text.Trim();
   Busy(true);
   settingsNote.Text="正在检测所选用户…";
   try {
    var r=await Task.Run(()=>Gateway.Probe(distro,user));
    scan.instances.RemoveAll(x=>x.user==r.user && x.distro==distro);
    scan.status.RemoveAll(x=>x.StartsWith(distro+"  /  "+r.user+"    ·"));
    scan.Record(distro,r);
    var options=scan.instances.Where(x=>x.distro==distro && x.user==r.user).ToList();
    RefreshOptions(options.Count==1?options[0]:null);
    DefaultUser(distro);
    settingsNote.Text=options.Count==0?"未找到配置，请填写该用户的 OpenClaw 配置路径。":options.Count>1?"找到多个配置，请在下拉框中选择。":"检测成功，请核对并点击「验证并应用」。";
   }catch(Exception ex){settingsNote.Text=Problem.Explain(ex);}
   finally{Busy(false);}
  }
  void BrowseDb(object sender,RoutedEventArgs e){
   var dialog=new OpenFileDialog{Title="选择 CC Switch 数据库",Filter="SQLite 数据库 (*.db)|*.db",CheckFileExists=true};
   if(dialog.ShowDialog(this)==true){dbBox.Text=dialog.FileName;automatic=false;dbReport.Text="点击「验证并应用」检查数据库。";}
  }
  void AutoDb(object sender,RoutedEventArgs e){
   automatic=true;dbBox.Text=Databases.Auto();
   dbReport.Text=File.Exists(dbBox.Text)?"已找到数据库，请点击「验证并应用」。":"未找到默认数据库，请点击「浏览」选择 cc-switch.db。";
  }
  async void SaveClick(object sender,RoutedEventArgs e){
   var item=new Instance{distro=distroBox.Text.Trim(),user=userBox.Text.Trim(),config=configBox.Text.Trim(),cli=cliBox.Text.Trim()};
   Busy(true);
   string previous=SwitchDb.FileName;
   settingsNote.Text="正在试读所选配置…";
   try{
    string db=Databases.Resolve(dbBox.Text);
    bool autoDb=String.IsNullOrWhiteSpace(dbBox.Text) || (automatic && String.Equals(db,Databases.Auto(),StringComparison.OrdinalIgnoreCase));
    if(!autoDb || File.Exists(db)){
     SwitchDb.FileName=db;
     await Task.Run(()=>SwitchDb.List(salt));
    }
    if(item.distro!="" && item.config!=""){
     item.Check(false);
     var next=await Task.Run(()=>Gateway.Read(item,salt));
     item.config=next.config;
     if(next.blocked!="" && item.cli!="" && next.blocked.Contains("openclaw"))throw new Problem(next.blocked);
    }else if(item.config!="" || (active!=null && item.distro!="")){
     throw new Problem("请指定目标发行版和配置文件，或先点击「检测用户」。");
    }else item=null;
    var saved=new Preferences{selected=item,database=autoDb?"":db};
    saved.Save();
    prefs=saved;automatic=autoDb;active=item;SwitchDb.FileName=db;
    dbBox.Text=db;
    RefreshOptions(active);
    if(active!=null)Fill(active);
    await Reload();
    settingsNote.Text=state==null?"已保存数据源。请选择可用的 WSL 配置。":CanWrite?"已验证并保存。可前往「供应商同步」或「WSL 配置」。":state.blocked;
    if(state!=null && CanWrite && sources.Count>0)ShowPage(0);
   }catch(Exception ex){
    SwitchDb.FileName=previous;
    settingsNote.Text=Problem.Explain(ex);
    MessageBox.Show(this,settingsNote.Text,"未切换环境",MessageBoxButton.OK,MessageBoxImage.Warning);
   }finally{Busy(false);}
  }
 }
}