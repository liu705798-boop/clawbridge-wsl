using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClawBridge {
 public partial class ImportWindow : Window {
  readonly string salt;
  readonly List<CheckBox> checks=new List<CheckBox>();
  readonly Reply state;
  Plan plan;
  bool writing;
  public bool Attempted {get; private set;}
  static Brush Paint(string color){return (Brush)new BrushConverter().ConvertFromString(color);}
  public ImportWindow(List<Provider> sources,Reply state,string salt,string selectedId) {
   InitializeComponent();
   Height=Math.Min(Height,SystemParameters.WorkArea.Height);
   Width=Math.Min(Width,SystemParameters.WorkArea.Width);
   this.salt=salt;this.state=state;
   Closing+=(s,e)=>{if(writing)e.Cancel=true;};
   foreach(var p in sources) {
    var b=new Button {Padding=new Thickness(10,11,9,11),Margin=new Thickness(0,0,0,5),HorizontalContentAlignment=HorizontalAlignment.Stretch,Tag=p};
    var stack=new StackPanel();
    stack.Children.Add(new TextBlock{Text=p.Title,FontSize=14,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
    stack.Children.Add(new TextBlock{Text=p.Url,FontSize=11,Foreground=Paint("#657183"),TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,4,0,0)});
    b.Content=stack;b.Click+=(s,e)=>Select(p);
    sourceList.Children.Add(b);
   }
   var initial=sources.FirstOrDefault(x=>x.id==selectedId)??sources.FirstOrDefault(x=>Plan.Make(x,state).Ready)??sources.First();
   Select(initial);
  }
  void Select(Provider source) {
   plan=Plan.Make(source,state);checks.Clear();modelsList.Children.Clear();
   foreach(Button b in sourceList.Children) {
    b.Background=ReferenceEquals(b.Tag,source)?Paint("#EEF5FF"):Brushes.White;
    b.BorderBrush=ReferenceEquals(b.Tag,source)?Paint("#78A6F5"):Brushes.Transparent;
    b.Foreground=ReferenceEquals(b.Tag,source)?Paint("#215FCA"):Paint("#222833");
   }
   targetTitle.Text=source.Title+"   →   "+plan.Target;
   targetMeta.Text=source.Url+"   ·   "+source.api+"\n"+state.location.Label+"    ·    "+state.config;
   existingTitle.Text=plan.Related==null?"WSL 中没有同地址的供应商":"WSL 现有配置    "+plan.Related.id;
   existingModels.Text=plan.Related==null?"":plan.Related.Url+"\n现有模型    "+String.Join("   ·   ",plan.Related.models.Select(m=>m.id));
   existingModels.Visibility=plan.Related==null?Visibility.Collapsed:Visibility.Visible;
   planNote.Text=plan.Note;
   planNote.Foreground=Paint(plan.Create || source.warning!=null?"#9B5717":"#19825F");
   keyInfo.Text=plan.Ready?(plan.Create?"确认后会将所选供应商的 API Key、地址及模型写入 WSL。":"只追加选中的模型，WSL 现有 Key 保持不变。")+"写入前会先备份文件并校验配置。":"";
   foreach(var model in plan.Extra) {
    var cb=new CheckBox {Content=model.id,Tag=model.id,IsChecked=true,Margin=new Thickness(0,5,0,5),IsEnabled=plan.Ready};
    cb.Checked+=(s,e)=>UpdateCount();cb.Unchecked+=(s,e)=>UpdateCount();
    checks.Add(cb);modelsList.Children.Add(cb);
   }
   if(checks.Count==0)modelsList.Children.Add(new TextBlock {Text=source.warning==null?"该供应商的模型都已导入。":"没有可导入的模型。",Foreground=Paint("#687283"),Margin=new Thickness(0,9,0,0)});
   apply.Content=plan.Create?"新增供应商":"补充模型";
   UpdateCount();
  }
  void UpdateCount(){
   int count=checks.Count(x=>x.IsChecked==true);
   bottomInfo.Text="已选 "+count+" 个模型    ·    默认模型保持不变  "+state.defaultModel;
   apply.IsEnabled=plan.Ready && count>0;
  }
  async void ApplyClick(object sender,RoutedEventArgs e) {
   var ids=checks.Where(x=>x.IsChecked==true).Select(x=>(string)x.Tag).ToArray();
   if(ids.Length==0)return;
   var message=String.Format("将「{0}」的 {1} 个模型添加到 WSL。\n\n目标供应商    {2}\n接口地址    {3}\n\n{4}\n默认模型不变。",plan.From.Title,ids.Length,plan.Target,plan.From.Url,
     plan.Create?"这会把 CC Switch 保存的 API Key 写入新的供应商。":"将保留 WSL 现有的 API Key。");
   message+="\n\n写入位置    "+state.location.Label+"\n"+state.config+"\n校验命令    "+state.location.cli;
   if(MessageBox.Show(this,message,"确认导入到 WSL",MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
   writing=Attempted=true;
   choices.IsEnabled=apply.IsEnabled=cancel.IsEnabled=false;
   bottomInfo.Text="正在备份并校验 OpenClaw 配置，请稍候…";
   bool success=false;
   try {
    var result=await Task.Run(()=>Gateway.Add(plan,ids,state,salt));
    MessageBox.Show(this,result.count==0?"已存在，没有改动配置。":String.Format("已新增 {0} 个模型，OpenClaw 配置校验通过。\n\n默认模型保持不变。之后可在「WSL 配置」继续编辑供应商。",result.count),"导入完成",MessageBoxButton.OK,MessageBoxImage.Information);
    success=true;
   } catch(Exception ex) {MessageBox.Show(this,Problem.Explain(ex),"未完成导入",MessageBoxButton.OK,MessageBoxImage.Error);}
   finally {writing=false;DialogResult=success;}
  }
 }
}
