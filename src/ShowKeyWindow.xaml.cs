using System;
using System.Windows;
using System.Windows.Threading;
namespace ClawBridge {
 public partial class ShowKeyWindow : Window {
  public ShowKeyWindow(string title,string key) {
   InitializeComponent();keyTitle.Text=title;keyValue.Text=key;
   var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};
   timer.Tick+=(s,e)=>Close();
   Deactivated+=HideKey;
   Closing+=(s,e)=>{Deactivated-=HideKey;timer.Stop();keyValue.Clear();};
   Loaded+=(s,e)=>timer.Start();
  }
  void HideKey(object sender,EventArgs e){if(IsVisible)Close();}
 }
}