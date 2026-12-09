using WindowFocus;

static void Assert(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
var left=new Area(-1920,0,0,1080);
var right=new Area(0,0,2560,1440);
var upper=new Area(0,-1200,1920,0);
var work=new Area(-1920,0,0,1040);
var screens=new[]{left,right,upper};
Assert(!Geometry.IsLost(new(-1800,100,-900,700),screens),"Negative monitor coordinates");
Assert(!Geometry.IsLost(new(40,-1100,800,-400),screens),"Monitor above primary");
Assert(Geometry.IsLost(new(3000,100,3800,800),screens),"Disconnected monitor");
Assert(Geometry.IsLost(new(2555,100,3000,500),screens),"Only a few pixels visible");
Assert(!Geometry.IsLost(new(10,10,30,30),screens),"Small fully visible window");
Assert(!Geometry.IsLost(default,screens),"Unknown bounds are not lost");
Assert(Geometry.Center(new(3000,0,4000,800),work)==new Area(-1460,120,-460,920),"Center in negative work area");
Assert(Geometry.Center(new(0,0,4000,3000),work)==work,"Oversized window fits work area");
Assert(Geometry.Transfer(new(1560,640,2560,1440),right,work)==new Area(-1000,240,0,1040),"Relative transfer");
Assert(Geometry.Transfer(new(0,0,800,600),default,work)==Geometry.Center(new(0,0,800,600),work),"Missing source monitor");
var item=new SearchItem("Sub Router","GitHub – Google Chrome","chrome","Development","M2 · Left","Desktop 3",2,3,true,true,false,false,true,true);
Assert(Search.Score(item,"sub router",true).HasValue,"Alias multi-token search");
Assert(Search.Score(item,"chrome m2 d3 named favorites",true).HasValue,"Combined filters");
Assert(!Search.Score(item,"chrome m1",true).HasValue,"Wrong monitor excluded");
Assert(!Search.Score(item,"lost",true).HasValue,"Visible window excluded from lost filter");
Assert(Search.Score(item,"group:dev",true).HasValue,"Group filter");
Assert(!Search.Score(item,"group:personal",true).HasValue,"Wrong group excluded");
Assert(Search.Score(item,"sub",true)>Search.Score(item,"sub",false),"Named priority");
Assert(Search.Score(item,"sub",true)>Search.Score(item,"chrome",true),"Alias outranks process match");
Console.WriteLine("All Window Focus core tests passed.");
