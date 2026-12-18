using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClawBridge {
 public partial class MainWindow : Window {
  readonly string salt=Guid.NewGuid().ToString("N");
  Reply state;
  List<Provider> sources=new List<Provider>();
  int current;
  bool writing;
  static Brush ColorOf(string color) {return (Brush)new BrushConverter().ConvertFromString(color);}
  static readonly Brush Blue=ColorOf("#2867CF"), Muted=ColorOf("#677183"), Ink=ColorOf("#202632"),
    Green=ColorOf("#19825F"), Amber=ColorOf("#AD5E11"), Line=ColorOf("#DFE3E9");
  public MainWindow() {
   InitializeComponent();
   Width=Math.Min(Width,SystemParameters.WorkArea.Width);
   Height=Math.Min(Height,SystemParameters.WorkArea.Height);
   ShowPage(0);
   Loaded+=async(s,e)=>await Discover(true);
   Closing+=(s,e)=>{if(writing)e.Cancel=true;};
  }
  static TextBlock Label(string text,double size=13,bool bold=false,Brush color=null) {
   return new TextBlock{Text=text??"",FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
    Foreground=color??Ink,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
  }
  static Border Chip(string text,Brush color,string bg) {
   return new Border{Child=Label(text,12,false,color),Background=ColorOf(bg),Padding=new Thickness(8,3,8,3),
    CornerRadius=new CornerRadius(5),Margin=new Thickness(0,0,7,4),VerticalAlignment=VerticalAlignment.Center};
  }
  static Button ActionButton(string title,RoutedEventHandler handler) {
   var button=new Button{Content=title,VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(13,7,13,7)};
   button.Click+=handler;return button;
  }
  void ShowPage(int page) {
   current=page;
   var buttons=new[]{navProviders,navClaw,navAbout,navSettings};
   for(int i=0;i<buttons.Length;i++) {
    buttons[i].Background=i==page?ColorOf("#E1EBFD"):Brushes.Transparent;
    buttons[i].Foreground=i==page?Blue:ColorOf("#515968");
    buttons[i].FontWeight=i==page?FontWeights.SemiBold:FontWeights.Normal;
   }
   providersPage.Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
   clawPage.Visibility=page==1?Visibility.Visible:Visibility.Collapsed;
   aboutPage.Visibility=page==2?Visibility.Visible:Visibility.Collapsed;
   import.Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
   settingsPage.Visibility=saveButton.Visibility=scanButton.Visibility=page==3?Visibility.Visible:Visibility.Collapsed;
   refresh.Visibility=page<2?Visibility.Visible:Visibility.Collapsed;
   undo.Visibility=page==1 && CanWrite && !String.IsNullOrEmpty(state.undo)?Visibility.Visible:Visibility.Collapsed;
   pageTitle.Text=page==0?"供应商同步":page==1?"WSL 配置":page==3?"环境设置":"关于";
   pageSubtitle.Text=page==3?"选定目标后验证并保存，仅在当前 Windows 用户下生效":page==2?"龙虾适配  ·  本地配置管理":active==null?"请先在环境设置中选择实例":(page==0?"CC Switch   →   ":"当前实例    ")+active.Label;
  }
  void ProvidersClick(object sender,RoutedEventArgs e){ShowPage(0);}
  void ClawClick(object sender,RoutedEventArgs e){ShowPage(1);}
  void AboutClick(object sender,RoutedEventArgs e){ShowPage(2);}
  async void RefreshClick(object sender,RoutedEventArgs e){await Reload();}
  void Busy(bool busy) {
   saveButton.IsEnabled=scanButton.IsEnabled=pages.IsEnabled=refresh.IsEnabled=undo.IsEnabled=!busy;
   import.IsEnabled=!busy && CanWrite && sources.Count>0;
   progress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
  }
  async Task Reload() {
   Busy(true);
   overview.Text=clawDefault.Text="正在读取本机配置…";
   string wslError=null,dbError=null;
   state=null;sources.Clear();
   try {
    try {state=await Task.Run(()=>Gateway.Read(active,salt));}
    catch(Exception ex) {wslError=Problem.Explain(ex);}
    try {sources=await Task.Run(()=>SwitchDb.List(salt));}
    catch(Exception ex) {dbError=Problem.Explain(ex);}
    providerList.Children.Clear();clawList.Children.Clear();
    conn.Text=state==null?"WSL 未连接":"WSL 已连接";
    signal.Fill=state==null?Amber:Green;
    clawPath.Text=state==null?"请在「环境设置」检查发行版、用户和 Linux 配置路径。":state.config;
    clawDefault.Text=defaultText.Text=state==null?"WSL 未连接":String.IsNullOrEmpty(state.defaultModel)?"未设置默认模型":"默认模型  "+state.defaultModel;
    defaultText.ToolTip=defaultText.Text;
    dbReport.Text=dbError??("已读取 "+sources.Count+" 家 OpenClaw 供应商"+(automatic?"    ·    自动查找":"    ·    手动指定"));
    activeName.Text=active==null?"未选择实例":active.Label;
    activeName.ToolTip=active==null?"":active.config;
    aboutVersion.Text="龙虾适配  2.0.0    ·    "+activeName.Text+"\n数据源    "+SwitchDb.FileName+"\n备份目录    "+(state==null?"未连接":state.archive);
    if(state!=null && !CanWrite)clawPath.Text+="\n"+state.blocked;
    if(state==null && active!=null)settingsNote.Text=wslError;
    if(state!=null && !CanWrite)settingsNote.Text=state.blocked;
    overview.Text=dbError??wslError??(state==null?null:state.blocked==""?null:state.blocked)??String.Format("CC Switch  {0} 家供应商     →     WSL  {1} 家供应商 · {2} 个模型",sources.Count,state.rows.Length,state.rows.Sum(p=>p.models.Length));
    if(sources.Count==0)providerList.Children.Add(Label(dbError??"请先在 CC Switch 的 OpenClaw 页面添加供应商，再点击刷新。",13,false,Muted));
    foreach(var p in sources)providerList.Children.Add(Card(p,false));
    if(state==null)clawList.Children.Add(Label(wslError,13,false,Amber));
    else {
     if(state.rows.Length==0)clawList.Children.Add(Label("WSL 文件中尚无自定义供应商。"));
     foreach(var p in state.rows.OrderByDescending(x=>IsDefault(x)))clawList.Children.Add(Card(p,true));
    }
   } catch(Exception ex) {overview.Text=Problem.Explain(ex);}
   finally {ShowPage(current);Busy(false);}
  }
  bool IsDefault(Provider p) {return state!=null && (state.defaultModel??"").StartsWith(p.id+"/",StringComparison.Ordinal);}
  Border Card(Provider p,bool isWsl) {
   bool active=isWsl && IsDefault(p);
   Plan plan=isWsl || state==null?null:Plan.Make(p,state);
   var body=new StackPanel();
   var card=new Border{Child=body,Background=active?ColorOf("#F7FAFF"):Brushes.White,
    BorderBrush=active?ColorOf("#76A8FA"):Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),
    Padding=new Thickness(17,14,17,10),Margin=new Thickness(0,0,4,12)};
   var header=new DockPanel();
   Button button;
   if(isWsl) {
    button=ActionButton("查看 Key",(s,e)=>Reveal(p));
    button.IsEnabled=p.hasKey && !String.IsNullOrEmpty(p.tag);
   } else {
    button=ActionButton(plan!=null&&plan.Ready?"预览导入":"查看差异",(s,e)=>OpenImport(p.id));
    button.IsEnabled=CanWrite;
   }
   DockPanel.SetDock(button,Dock.Right);header.Children.Add(button);
   var name=new WrapPanel();
   var title=Label(p.Title,16,true);title.Margin=new Thickness(0,0,11,4);name.Children.Add(title);
   if(active)name.Children.Add(Chip("默认",Blue,"#E2EDFF"));
   if(isWsl && p.profile)name.Children.Add(Chip("另有认证配置",Muted,"#EDF0F5"));
   if(plan!=null) {
    if(p.warning!=null)name.Children.Add(Chip("需检查",Amber,"#FFF1E1"));
    else if(!plan.Ready)name.Children.Add(Chip("已导入",Green,"#E3F6ED"));
    else name.Children.Add(Chip(plan.Status+"  ·  "+plan.Extra.Length+" 个模型",plan.Create && plan.Related!=null?Amber:Blue,plan.Create && plan.Related!=null?"#FFF1E1":"#EDF3FF"));
   }
   header.Children.Add(name);body.Children.Add(header);
   var detail=Label(p.Url+"    ·    "+p.api+"    ·    API Key  "+(!p.hasKey?"未配置":(isWsl && String.IsNullOrEmpty(p.tag)?"引用":"••••••••••••")),12,false,Muted);
   detail.Margin=new Thickness(0,3,0,10);body.Children.Add(detail);
   if(p.warning!=null)body.Children.Add(Label(p.warning,12,false,Amber));
   if(plan!=null && plan.Related!=null && p.warning==null) {
    string hint=plan.Create ? (p.tag!=plan.Related.tag && p.baseUrl.TrimEnd('/')==plan.Related.Url.TrimEnd('/')?"同地址的 Key 不同，单独新增  ":"单独新增  "):"已匹配  ";
    var status=Label(hint+plan.Target,12,false,plan.Create?Amber:Green);
    status.Margin=new Thickness(0,0,0,9);body.Children.Add(status);
   }
   var chips=new WrapPanel();
   foreach(var m in p.models) {
    bool primary=isWsl && state.defaultModel==p.id+"/"+m.id;
    chips.Children.Add(Chip(m.id,primary?Blue:ColorOf("#4D586B"),primary?"#DFEAFF":"#F1F3F6"));
   }
   if(p.models.Length==0)chips.Children.Add(Label("未配置模型",12,false,Muted));
   body.Children.Add(chips);
   return card;
  }
  async void Reveal(Provider p) {
   Busy(true);
   try {
    var result=await Task.Run(()=>Gateway.ShowKey(p,state,salt));
    if(!IsActive || current!=1)return;
    var win=new ShowKeyWindow("API Key · "+p.Title,result.key){Owner=this};
    result.key=null;win.ShowDialog();
   } catch(Exception ex) {MessageBox.Show(this,Problem.Explain(ex),"查看 API Key",MessageBoxButton.OK,MessageBoxImage.Warning);}
   finally {Busy(false);}
  }
  async void OpenImport(string id) {
   if(!CanWrite)return;
   try {
    var win=new ImportWindow(sources,state,salt,id){Owner=this};
    win.ShowDialog();
    if(win.Attempted)await Reload();
   } catch(Exception ex) {MessageBox.Show(this,Problem.Explain(ex),"导入预览",MessageBoxButton.OK,MessageBoxImage.Warning);}
  }
  void ImportClick(object sender,RoutedEventArgs e){OpenImport(null);}
  async void UndoClick(object sender,RoutedEventArgs e) {
   if(!CanWrite || String.IsNullOrEmpty(state.undo))return;
   if(MessageBox.Show(this,"实例    "+active.Label+"\n"+state.config+"\n\n将完整恢复上次导入前的配置，该次新增的供应商或模型会被移除。恢复前会再次备份当前文件。\n\n确认撤销上一次导入吗？","撤销导入",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
   Busy(true); writing=true;
   try {
    await Task.Run(()=>Gateway.Restore(state));
    MessageBox.Show(this,"已恢复导入前的配置，OpenClaw 校验通过。","撤销完成");
   } catch(Exception ex) {MessageBox.Show(this,Problem.Explain(ex),"撤销失败",MessageBoxButton.OK,MessageBoxImage.Warning);}
   finally {writing=false;}
   await Reload();
  }
 }
}
