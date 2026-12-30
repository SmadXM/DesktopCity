using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCity;
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
        if(args.Length==2&&args[0]=="--weather-preview")
        {
            try{WeatherPreview.Render(args[1]); Environment.ExitCode=0;}
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(Path.Combine(args[1],"weather-error.txt"),e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length==2&&(args[0]=="--render-weather"||args[0]=="--render-export"))
        {
            try
            {
                var view=(FrameworkElement)new MainWindow(preview:true,previewWeather:"snow",previewExport:args[0]=="--render-export").Content;
                const int width=1600,height=900;
                view.Measure(new Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
                var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                target.Render(view);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
                using var stream=File.Create(args[1]);encoder.Save(stream);Environment.ExitCode=0;
            }
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(args[1]+".error.txt",e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length==2&&args[0]=="--profile-probe")
        {
            try{ProfilePreview.Run(args[1]); Environment.ExitCode=0;}
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(Path.Combine(args[1],"profile-probe-error.txt"),e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length==2&&args[0]=="--editor-probe")
        {
            try{EditorPreview.Render(args[1]); Environment.ExitCode=0;}
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(Path.Combine(args[1],"editor-probe-error.txt"),e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length==2&&args[0]=="--render-life")
        {
            try{LifePreview.Render(args[1]); Environment.ExitCode=0;}
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(Path.Combine(args[1],"life-error.txt"),e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length==2&&args[0]=="--export-framed")
        {
            try
            {
                Directory.CreateDirectory(args[1]);
                string path=WallpaperExporter.ExportPack(new CityWorld(42,"harbor"),args[1],"rain","right",.9,50);
                File.WriteAllText(Path.Combine(args[1],"framed-pack-path.txt"),path);
                using var meta=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(path,"world.json")));
                var r=meta.RootElement;
                if(r.GetProperty("framing").GetString()!="right"||r.GetProperty("wallpaperZoom").GetDouble()!=.9||r.GetProperty("density").GetInt32()!=50||r.GetProperty("weather").GetString()!="rain")throw new InvalidOperationException("Framing metadata mismatch");
                Environment.ExitCode=0;
            }
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(Path.Combine(args[1],"framed-error.txt"),e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }

        if(args.Length==2&&args[0]=="--export-demo")
        {
            try
            {
                // Synthetic editor-built example, never read the user's save.
                var world=new CityWorld(42);
                world.TrySetTile(2,2,TileKind.Office);
                for(int i=0;i<3;i++)world.TryUpgrade(2,2);
                world.TrySetTile(4,4,TileKind.Plaza);
                world.TrySetTile(5,4,TileKind.Park);
                world.TrySetTile(6,4,TileKind.Shop);
                world.TryUpgrade(6,4);
                string exported=WallpaperExporter.ExportPack(world,args[1]);
                File.WriteAllText(Path.Combine(args[1],"demo-export-path.txt"),exported);
                Environment.ExitCode=0;
            }
            catch(Exception e){Environment.ExitCode=1;try{File.WriteAllText(Path.Combine(args[1],"export-demo-error.txt"),e.ToString());}catch{}}
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length==2&&args[0]=="--export-wallpaper")
        {
            try { WallpaperExporter.Export(args[1]); Environment.ExitCode=0; }
            catch(Exception e)
            {
                Environment.ExitCode=1;
                try { File.WriteAllText(Path.Combine(args[1],"export-error.txt"),e.ToString()); } catch { }
            }
            app.Shutdown(Environment.ExitCode);return;
        }
        if(args.Length>=2&&(args[0]=="--render"||args[0]=="--render-ui"||args[0]=="--render-editor"||args[0]=="--render-profiles"))
        {
            try
            {
                var world=new CityWorld(42);
                var sim=new CitySimulation(world){Hour=18.5,RealTime=false,Paused=false,Speed=1};
                for(int i=0;i<120;i++)sim.Step(1.0/30);
                sim.Hour=18.5;
                FrameworkElement view=args[0]!="--render" ? (FrameworkElement)new MainWindow(preview:true,previewEditor:args[0]=="--render-editor",previewProfiles:args[0]=="--render-profiles").Content : new CityView(world,sim);
                double width=1600,height=900;
                view.Measure(new Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
                var target=new RenderTargetBitmap((int)width,(int)height,96,96,PixelFormats.Pbgra32);
                target.Render(view);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
                using var stream=File.Create(args[1]);encoder.Save(stream);
                Environment.ExitCode=0;
            }
            catch(Exception e)
            {
                Environment.ExitCode=1;
                try { File.WriteAllText(args[1]+".error.txt",e.ToString()); } catch { }
            }
            app.Shutdown(Environment.ExitCode);return;
        }
        app.Run(new MainWindow());
    }
}
