using System;
using System.Linq;
using System.Windows;

namespace ClawBridge {
 public partial class ProviderEditWindow : Window {
  readonly Provider existing;
  public ProviderDraft Draft {get; private set;}
  public bool Attempted {get; private set;}
  public ProviderEditWindow(Provider provider) {
   InitializeComponent(); existing=provider;
   Height=Math.Min(Height,SystemParameters.WorkArea.Height);
   Width=Math.Min(Width,SystemParameters.WorkArea.Width);
   if(provider==null) {
    title.Text="新增供应商"; subtitle.Text="在当前 WSL OpenClaw 配置中添加一家供应商。";
    changeKey.IsChecked=true;
   } else {
    title.Text="编辑供应商"; subtitle.Text="修改当前 WSL 配置中的供应商。保存前会自动备份并运行 OpenClaw 校验。";
    idBox.Text=provider.id; idBox.IsReadOnly=true; nameBox.Text=provider.name;
    urlBox.Text=provider.baseUrl; apiBox.Text=provider.api; uaBox.Text=provider.ua;
    modelsBox.Text=String.Join(Environment.NewLine,provider.models==null?new string[0]:provider.models.Select(x=>x.id));
    keyBox.IsEnabled=false; keyHint.Text=provider.hasKey?"当前已配置 API Key。勾选“修改 API Key”后输入新 Key，留空不会覆盖旧 Key。":"当前没有可直接读取的 API Key，请输入新 Key。";
    changeKey.IsChecked=false;
   }
   Closing+=(s,e)=>{if(Attempted && DialogResult==null)e.Cancel=true;};
  }
  void ChangeKeyClick(object sender,RoutedEventArgs e) {
   keyBox.IsEnabled=changeKey.IsChecked==true;
   if(keyBox.IsEnabled)keyBox.Focus();
  }
  static string[] ModelIds(string value) {
   return (value??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();
  }
  void SaveClick(object sender,RoutedEventArgs e) {
   var ids=ModelIds(modelsBox.Text);
   if(String.IsNullOrWhiteSpace(idBox.Text)||String.IsNullOrWhiteSpace(urlBox.Text)||String.IsNullOrWhiteSpace(apiBox.Text)||ids.Length==0) {info.Text="请填写供应商 ID、Base URL、API 类型和至少一个模型。";return;}
   if(ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length) {info.Text="模型 ID 不能重复。";return;}
   var changing=changeKey.IsChecked==true;
   if(existing==null && !changing) {info.Text="新增供应商必须填写 API Key。";return;}
   if(changing && String.IsNullOrWhiteSpace(keyBox.Password)) {info.Text="请输入新的 API Key，或取消勾选以保留现有 Key。";return;}
   Draft=new ProviderDraft {id=idBox.Text.Trim(),name=nameBox.Text.Trim(),baseUrl=urlBox.Text.Trim(),api=apiBox.Text.Trim(),ua=uaBox.Text,models=ids,apiKey=changing?keyBox.Password:null,keepKey=existing!=null&&!changing};
   Attempted=true; DialogResult=true;
  }
 }
}
