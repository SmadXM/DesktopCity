using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using System.Linq;

namespace DesktopCity;
internal static class LifePreview
{
    public static void Render(string path)
    {
        Directory.CreateDirectory(path);
        var snapshots=new List<object>();
        foreach(double hour in new[]{13.0,1.0})
        {
            var world=new CityWorld(42);
            var sim=new CitySimulation(world){Hour=hour,RealTime=false,Paused=false,Speed=1};
            for(int i=0;i<600;i++){sim.Hour=hour;sim.Step(.2);}
            var before=sim.Agents.Where(a=>a.Kind==AgentKind.Car).ToArray();
            for(int i=0;i<5;i++){sim.Hour=hour;sim.Step(.2);}
            var after=sim.Agents.Where(a=>a.Kind==AgentKind.Car).ToArray();
            int moving=before.Zip(after,(a,b)=>Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y)>.03).Count(v=>v);
            sim.Hour=hour;
            var view=new CityView(world,sim); var size=new Size(1600,900);
            view.Measure(size);view.Arrange(new Rect(new Point(0,0),size));view.UpdateLayout();
            var bitmap=new RenderTargetBitmap(1600,900,96,96,PixelFormats.Pbgra32);bitmap.Render(view);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create(Path.Combine(path,hour==13?"life-day.png":"life-night.png")))encoder.Save(output);
            snapshots.Add(new {hour,sim.Population,cars=sim.TrafficCount,sim.PedestrianCount,movingCars=moving});
        }
        File.WriteAllText(Path.Combine(path,"life.json"),JsonSerializer.Serialize(snapshots,new JsonSerializerOptions{WriteIndented=true}));
    }
}
