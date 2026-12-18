using System;
using System.Linq;
namespace ClawBridge {
 class Check {
  static int Main() {
   try {
    string salt=Guid.NewGuid().ToString("N");
    var scan=Scan.Find(null);
    foreach(var line in scan.status)Console.WriteLine(line);
    var target=scan.Pick(null);
    if(target==null){Console.WriteLine("Manual selection required");return 2;}
    Console.WriteLine("Selected: "+target+" CLI="+target.cli);
    SwitchDb.FileName=Databases.Auto();
    var providers=SwitchDb.List(salt);
    var state=Gateway.Read(target,salt);
    Console.WriteLine("Windows={0} WSL={1} Models={2} Ready={3} Restore={4}",providers.Count,state.rows.Length,state.rows.Sum(p=>p.models.Length),String.IsNullOrEmpty(state.blocked),!String.IsNullOrEmpty(state.undo));
    Console.WriteLine("Matched providers: "+providers.Count(p=>!Plan.Make(p,state).Create));
    return 0;
   }catch(Exception e){Console.WriteLine(e.GetType().Name+" "+Problem.Explain(e)); return 1;}
  }
 }
}