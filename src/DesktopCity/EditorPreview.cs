using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCity;
internal static class EditorPreview
{
    public static void Render(string path)
    {
        Directory.CreateDirectory(path);
        var world=new CityWorld(42);
        var start=world.GetTile(2,2);
        var history=new CityEditHistory(world);
        bool placed=world.TrySetTile(2,2,TileKind.Office)&&history.Capture();
        bool upgraded=world.TryUpgrade(2,2)&&history.Capture();
        Tile beforeStyle=world.GetTile(2,2);
        bool changed=world.TryCycleVariant(2,2)&&history.Capture();
        Tile afterStyle=world.GetTile(2,2);
        bool identity=beforeStyle.Kind==afterStyle.Kind&&beforeStyle.Level==afterStyle.Level&&beforeStyle.Variant!=afterStyle.Variant;
        bool undo=history.Undo()&&world.GetTile(2,2)==beforeStyle;
        bool redo=history.Redo()&&world.GetTile(2,2)==afterStyle;
        bool protectedRoad=!world.TryCycleVariant(3,3)&&world.GetTile(3,3).Kind==TileKind.Road;
        bool protectedWater=!world.TryCycleVariant(17,17)&&world.GetTile(17,17).Kind==TileKind.Water;
        bool branch=history.Undo()&&world.TryCycleVariant(2,2,2)&&history.Capture()&&!history.CanRedo;
        var evidence=new {placed,upgraded,changed,identity,undo,redo,protectedRoad,protectedWater,branch};
        File.WriteAllText(Path.Combine(path,"editor-probe.json"),JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true}));
        if(!(placed&&upgraded&&changed&&identity&&undo&&redo&&protectedRoad&&protectedWater&&branch))throw new InvalidOperationException("Editor witness failed.");
        // Each two-row building class is drawn by actual CityArt with exact variant values 0..7, not a reconstruction.
        var gallery=new DrawingVisual();
        using(var dc=gallery.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22,35,48)),null,new Rect(0,0,1600,790));
            var title=new FormattedText("АРХИТЕКТУРНЫЕ ВАРИАНТЫ · DESKTOP CITY",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),28,Brushes.White,1);
            dc.DrawText(title,new Point(42,22));
            var kinds=new[]{TileKind.Home,TileKind.Shop,TileKind.Office};
            var labels=new[]{"ДОМА","МАГАЗИНЫ","ОФИСЫ"};
            for(int row=0;row<3;row++)
            {
                var label=new FormattedText(labels[row],System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),19,Brushes.LightGray,1);
                dc.DrawText(label,new Point(44,103+row*225));
                for(int v=0;v<8;v++)
                {
                    var sample=new CityWorld(42); sample.TrySetTile(2,2,kinds[row]);
                    sample.TryUpgrade(2,2); sample.TryUpgrade(2,2);
                    var current=sample.GetTile(2,2); sample.TryCycleVariant(2,2,v-current.Variant);
                    var c=new IsoCamera(180+v*173,225+row*225-64,1.35);
                    CityArt.DrawGround(dc,sample,c,2,2,18.5); CityArt.DrawObjects(dc,sample,c,2,2,18.5,false);
                    var num=new FormattedText((v+1).ToString(),System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),16,Brushes.White,1);
                    dc.DrawText(num,new Point(174+v*173,300+row*225));
                }
            }
        }
        var bitmap=new RenderTargetBitmap(1600,790,96,96,PixelFormats.Pbgra32); bitmap.Render(gallery);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var fs=File.Create(Path.Combine(path,"variants.png"));encoder.Save(fs);
    }
}

