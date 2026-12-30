using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCity;
internal static class ProfilePreview
{
    public static void Run(string output)
    {
        Directory.CreateDirectory(output);string sandbox=Path.Combine(output,"synthetic-store-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(sandbox);
        var profiles=new List<object>();var worlds=new List<CityWorld>();
        foreach(string layout in new[]{"riverside","garden","harbor"})
        {
            var world=new CityWorld(42,layout);worlds.Add(world);
            var roads=new HashSet<(int x,int y)>();int water=0;
            for(int y=0;y<18;y++)for(int x=0;x<18;x++){var t=world.GetTile(x,y);if(t.Kind==TileKind.Road)roads.Add((x,y));if(t.Kind==TileKind.Water)water++;}
            var seen=new HashSet<(int x,int y)>();var queue=new Queue<(int x,int y)>();if(roads.Count>0){var first=roads.First();seen.Add(first);queue.Enqueue(first);}while(queue.TryDequeue(out var a)){foreach(var d in new[]{(1,0),(-1,0),(0,1),(0,-1)}){var b=(a.x+d.Item1,a.y+d.Item2);if(roads.Contains(b)&&seen.Add(b))queue.Enqueue(b);}}
            bool connected=roads.Count>0&&seen.Count==roads.Count;
            string? id=SettingsStore.CreateProfile(new CitySettings{Name="Synthetic "+layout,Layout=layout,Seed=42,Tiles=world.SnapshotTiles()},sandbox);
            bool loaded=id!=null&&SettingsStore.TryLoadProfile(id,out var loadedSettings,sandbox)&&loadedSettings.Layout==layout&&loadedSettings.Tiles!.AsSpan().SequenceEqual(world.SnapshotTiles());
            if(id is null||!loaded||!connected)throw new InvalidOperationException("Profile/topology witness failed: "+layout);
            // Edit a buildable tile inside this profile only, persist, load exact changed layout.
            var edit=Enumerable.Range(0,324).Select(i=>(x:i%18,y:i/18)).First(a=>world.CanCycleVariant(a.x,a.y));
            world.TryCycleVariant(edit.x,edit.y);
            var changed=world.SnapshotTiles();
            bool saved=SettingsStore.SaveProfile(id,new CitySettings{Name="Synthetic "+layout,Layout=layout,Seed=42,Tiles=changed},sandbox)
                &&SettingsStore.TryLoadProfile(id,out var restored,sandbox)&&restored.Tiles!.AsSpan().SequenceEqual(changed);
            bool wrongRejected=!SettingsStore.SaveProfile(id,new CitySettings{Name="Wrong layout",Layout=layout=="garden"?"harbor":"garden",Seed=42,Tiles=null},sandbox);
            if(!saved||!wrongRejected)throw new InvalidOperationException("Profile isolation witness failed "+layout);
            profiles.Add(new {layout,roads=roads.Count,water,connected,loaded,saved,wrongRejected});
        }
        var listed=SettingsStore.ListProfiles(sandbox);bool independent=listed.Count==4&&listed.Select(p=>p.Id).Distinct().Count()==4&&!File.Exists(Path.Combine(sandbox,"city.json"));
        if(!independent)throw new InvalidOperationException("Named profiles modified legacy or duplicate identity");
        string harborPack=WallpaperExporter.ExportPack(worlds[2],output);
        using var packMeta=JsonDocument.Parse(File.ReadAllText(Path.Combine(harborPack,"world.json")));
        bool exportLayout=packMeta.RootElement.GetProperty("layout").GetString()=="harbor";
        if(!exportLayout)throw new InvalidOperationException("Harbor wallpaper layout failed");
        File.WriteAllText(Path.Combine(output,"harbor-pack-path.txt"),harborPack);
        File.WriteAllText(Path.Combine(output,"profiles-probe.json"),JsonSerializer.Serialize(new{independent,exportLayout,profiles},new JsonSerializerOptions{WriteIndented=true}));
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(233,228,215)),null,new Rect(0,0,1600,430));
            var names=new[]{"НАБЕРЕЖНАЯ","САДОВЫЙ ГОРОД","ГАВАНЬ"};
            var labels=new[]{"riverside","garden","harbor"};
            var ink=new SolidColorBrush(Color.FromRgb(48,61,55));
            var title=new FormattedText("ТРИ ГОРОДА · DESKTOP CITY",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Georgia"),30,ink,1);dc.DrawText(title,new Point(28,18));
            for(int i=0;i<3;i++){double x=24+i*522;var img=DistrictThumbnail.Render(labels[i],42,14,508,305);dc.DrawImage(img,new Rect(x,70,508,305));var t=new FormattedText(names[i],System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),19,ink,1);dc.DrawText(t,new Point(x+10,389));}
        }
        var bitmap=new RenderTargetBitmap(1600,430,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var fs=File.Create(Path.Combine(output,"districts.png"));encoder.Save(fs);
    }
}


