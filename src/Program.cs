using System;
using System.Threading;
using System.Windows;
[assembly:System.Reflection.AssemblyVersion("2.0.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("2.0.0.0")]
[assembly:System.Reflection.AssemblyProduct("龙虾适配")]
namespace ClawBridge {
 static class Program {
  [STAThread] static void Main() {
   bool created;
   using(var mutex=new Mutex(true,"Local\\OpenClawClawBridgeV2",out created)) {
    if(!created) {MessageBox.Show("程序已经打开。","龙虾适配",MessageBoxButton.OK,MessageBoxImage.Information);return;}
    var app=new App();app.InitializeComponent();app.Run();
   }
  }
 }
}
