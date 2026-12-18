using System;
using System.Windows;

namespace ClawBridge {
 public partial class App : Application {
  protected override void OnStartup(StartupEventArgs e) {
   base.OnStartup(e);
   ShutdownMode=ShutdownMode.OnMainWindowClose;
   var window=new MainWindow();
   MainWindow=window;
   window.Show();
  }
 }
}
