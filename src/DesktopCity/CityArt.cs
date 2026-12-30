using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace DesktopCity;

/// <summary>Quiet, architectural miniature styling. Geometry is in world tiles and
/// vertical screen-pixels, so every detail stays aligned at any camera zoom.</summary>
public static class CityArt
{
    [ThreadStatic] private static Dictionary<Color, SolidColorBrush>? _brushes;
    private static Dictionary<Color, SolidColorBrush> Brushes => _brushes ??= new();
    [ThreadStatic] private static Dictionary<(Color, double), Pen>? _pens;
    private static Dictionary<(Color, double), Pen> Pens => _pens ??= new();
    private enum WeatherMode { Clear, Rain, Snow }
    [ThreadStatic] private static WeatherMode _weather;
    [ThreadStatic] private static double _weatherDay;
    private static WeatherMode ParseWeather(string weather) => weather switch
    { "rain" => WeatherMode.Rain, "snow" => WeatherMode.Snow, _ => WeatherMode.Clear };
    private static Color SurfaceWeather(Color original, double snow = .85, double wet = .23)
        => _weather switch
        {
            WeatherMode.Snow => Blend(original, Lit(C(232,239,235),_weatherDay),snow),
            WeatherMode.Rain => Blend(original, Lit(C(72,101,110),_weatherDay),wet),
            _ => original
        };
    private static readonly Color Ink = C(26,42,52);
    private static readonly Color[] Plaster = { C(229,201,158), C(214,157,127), C(229,222,193), C(172,187,172), C(195,167,151), C(218,190,154) };
    private static readonly Color[] Roofs = { C(131,64,62), C(86,109,117), C(158,90,64), C(92,92,111), C(126,77,69), C(65,92,101) };
    private static readonly Color[] OfficeFaces = { C(133,167,174), C(161,173,170), C(143,149,162), C(185,178,158) };
    private static Color C(byte r, byte g, byte b, byte a=255) => Color.FromArgb(a,r,g,b);
    private static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v),0,255);
    private static Color Blend(Color a,Color b,double t) => C(Byte(a.R+(b.R-a.R)*t),Byte(a.G+(b.G-a.G)*t),Byte(a.B+(b.B-a.B)*t),Byte(a.A+(b.A-a.A)*t));
    private static Color Mul(Color c,double f) => C(Byte(c.R*f),Byte(c.G*f),Byte(c.B*f),c.A);
    private static double Day(double h)
    {
        if (!double.IsFinite(h)) h=12;
        var d = (1 + Math.Cos((h-12)*Math.PI/12))/2;
        return Math.Round(d*24)/24;
    }
    private static Color Lit(Color c,double day)
        => C(Byte(c.R*(.67+.33*day)),Byte(c.G*(.76+.24*day)),Byte(c.B*(.91+.09*day)),c.A);
    private static bool IsNight(double d) => d < .48;
    private static SolidColorBrush Brush(Color c)
    {
        if (Brushes.TryGetValue(c,out var b)) return b;
        var result=new SolidColorBrush(c); result.Freeze();
        if (Brushes.Count>8000) Brushes.Clear();
        Brushes[c]=result;
        return result;
    }
    private static Pen LinePen(Color c,double w)
    {
        w=Math.Max(.15,Math.Round(w*8)/8);
        var key=(c,w);
        if(Pens.TryGetValue(key,out var p))return p;
        p=new Pen(Brush(c),w) { StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round, LineJoin=PenLineJoin.Round };
        p.Freeze(); if(Pens.Count>4000)Pens.Clear(); Pens[key]=p;
        return p;
    }
    private static int Hash(int x,int y,int k=0) => unchecked((int)((uint)(x*73856093 ^ y*19349663 ^ k*83492791)&0x7fffffffu));
    private static int Pick(int value,int n) => (int)((uint)value%(uint)n);
    private static void Poly(DrawingContext dc,Color fill,Color? line,double width,params Point[] points)
    {
        if(points.Length<3)return;
        var g=new StreamGeometry();
        using(var path=g.Open())
        {
            path.BeginFigure(points[0],true,true);
            for (int i=1;i<points.Length;i++)path.LineTo(points[i],true,false);
        }
        g.Freeze(); dc.DrawGeometry(Brush(fill),line.HasValue?LinePen(line.Value,width):null,g);
    }
    private static void Line(DrawingContext dc,Point a,Point b,Color color,double w)
        =>dc.DrawLine(LinePen(color,w),a,b);
    private static void Ellipse(DrawingContext dc,Point p,double rx,double ry,Color col,Color? border=null,double w=1)
        =>dc.DrawEllipse(Brush(col),border.HasValue?LinePen(border.Value,w):null,p,Math.Max(.1,rx),Math.Max(.1,ry));
    private static Point P(IsoCamera c,int x,int y,double u,double v,double z=0) => c.Project(x+u,y+v,z);
    private static void Quad(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double z,Color col,Color? border=null,double width=.5)
        => Poly(dc,col,border,width*c.Zoom,P(c,x,y,a,b,z),P(c,x,y,e,b,z),P(c,x,y,e,f,z),P(c,x,y,a,f,z));
    private static void Box(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double lo,double hi,Color col,Color? roof=null)
    {
        var edge=Mul(col,.62);
        Poly(dc,Mul(col,.79),edge,.5*c.Zoom,P(c,x,y,e,b,lo),P(c,x,y,e,f,lo),P(c,x,y,e,f,hi),P(c,x,y,e,b,hi));
        Poly(dc,Mul(col,.92),edge,.5*c.Zoom,P(c,x,y,a,f,lo),P(c,x,y,e,f,lo),P(c,x,y,e,f,hi),P(c,x,y,a,f,hi));
        var top=roof??Blend(col,C(244,235,208),.13);
        if(hi>2.5 && e-a>.055 && f-b>.055)top=SurfaceWeather(top,.89,.23);
        Quad(dc,c,x,y,a,b,e,f,hi,top,edge,.5);
    }
    private static bool Road(CityWorld w,int x,int y) => x>=0&&y>=0&&x<w.Width&&y<w.Height&&w.GetTile(x,y).Kind==TileKind.Road;
    private static bool Water(CityWorld w,int x,int y) => x>=0&&y>=0&&x<w.Width&&y<w.Height&&w.GetTile(x,y).Kind==TileKind.Water;

    public static void DrawGround(DrawingContext dc,CityWorld world,IsoCamera camera,int x,int y,double hour,string weather="clear")
    {
        var old=_weather; var oldDay=_weatherDay;
        _weather=ParseWeather(weather); _weatherDay=Day(hour);
        try { DrawGroundCore(dc,world,camera,x,y,hour); }
        finally { _weather=old; _weatherDay=oldDay; }
    }

    private static void DrawGroundCore(DrawingContext dc,CityWorld world,IsoCamera camera,int x,int y,double hour)
    {
        var t=world.GetTile(x,y);
        var d=Day(hour); var h=Hash(x,y,t.Variant+2);
        var z=camera.Zoom;
        var grout=Lit(C(66,86,86),d);
        if(t.Kind==TileKind.Water)
        {
            var water=SurfaceWeather(Lit(Blend(C(60,125,145),C(35,104,126),Pick(h,5)/8.0),d),.18,.36);
            Quad(dc,camera,x,y,0,0,1,1,-1,water);
            // Slender, staggered lines running down the canal; avoid a tile-grid water surface.
            var wave=Blend(water,Lit(C(155,205,202),d),.36);
            if(Pick(h,4)!=0)
            {
                double offset=.16+Pick(h,37)*.012;
                Line(dc,P(camera,x,y,.13,offset,-.6),P(camera,x,y,.64,offset,-.6),wave,.8*z);
                if(Pick(h,3)==0)Line(dc,P(camera,x,y,.50,offset+.17,-.6),P(camera,x,y,.88,offset+.17,-.6),wave,.55*z);
            }
            // Stone quay on genuine adjacent land; no arbitrary checkerboard water border.
            var quay=SurfaceWeather(Lit(C(158,166,153),d),.93,.27); var dark=Mul(quay,.73);
            if(x>0&&!Water(world,x-1,y)) Quad(dc,camera,x,y,0,0,.09,1,1,quay,dark,.45);
            if(x<world.Width-1&&!Water(world,x+1,y)) Quad(dc,camera,x,y,.91,0,1,1,1,quay,dark,.45);
            if(y>0&&!Water(world,x,y-1))Quad(dc,camera,x,y,0,0,1,.09,1,quay,dark,.45);
            if(y<world.Height-1&&!Water(world,x,y+1))Quad(dc,camera,x,y,0,.91,1,1,1,quay,dark,.45);
            return;
        }
        if(t.Kind==TileKind.Road)
        {
            DrawRoad(dc,world,camera,x,y,d);
            return;
        }
        if(t.Kind==TileKind.Plaza || t.Kind==TileKind.Shop || t.Kind==TileKind.Office)
        {
            var stone=SurfaceWeather(Lit(Blend(C(168,173,159),C(184,177,154),Pick(h,5)/5.0),d),.66,.35);
            Quad(dc,camera,x,y,0,0,1,1,0,stone,grout,.24);
            var fine=Mul(stone,.91);
            for(int i=1;i<4;i++)
            {
                var j=i*.25;
                Line(dc,P(camera,x,y,j,0,.1),P(camera,x,y,j,1,.1),fine,.42*z);
                Line(dc,P(camera,x,y,0,j,.1),P(camera,x,y,1,j,.1),fine,.42*z);
            }
            return;
        }
        var grass=SurfaceWeather(Lit(Blend(C(100,145,111),C(127,157,109),Pick(h,6)/6.0),d),.94,.37);
        Quad(dc,camera,x,y,0,0,1,1,0,grass,grout,.19);
        if(t.Kind==TileKind.Home)
        {
            var stone=SurfaceWeather(Lit(C(181,176,154),d),.78,.30);
            Quad(dc,camera,x,y,.08,.08,.92,.92,.7,stone,Mul(stone,.86),.4);
            Quad(dc,camera,x,y,.16,.16,.84,.84,.85,SurfaceWeather(Lit(C(142,156,128),d),.89,.32));
        }
        else if(t.Kind==TileKind.Park)
        {
            var path=SurfaceWeather(Lit(C(205,186,145),d),.56,.35);
            Quad(dc,camera,x,y,.40,0,.60,1,.6,path,Mul(path,.88),.35);
            Quad(dc,camera,x,y,0,.43,1,.57,.6,path);
        }
        else if(Pick(h,3)==0)
        {
            var tuft=Mul(grass,1.10);
            Ellipse(dc,P(camera,x,y,.27,.68,.4),2.3*z,1*z,tuft);
            Ellipse(dc,P(camera,x,y,.82,.22,.4),1.8*z,.8*z,tuft);
        }
        if(_weather==WeatherMode.Snow && t.Kind!=TileKind.Home)
        {
            // Patchy accumulation remains off the maintained center footpaths.
            var bank=Lit(C(243,246,240),d);
            Ellipse(dc,P(camera,x,y,.20,.25,.3),5.2*z,2.1*z,bank);
            if(Pick(h,3)!=1)Ellipse(dc,P(camera,x,y,.78,.70,.3),4.8*z,2.2*z,bank);
            if(Pick(h,3)==0)Line(dc,P(camera,x,y,.08,.76,.4),P(camera,x,y,.21,.76,.4),Lit(C(158,181,173),d),.5*z);
        }
    }

    private static void DrawRoad(DrawingContext dc,CityWorld w,IsoCamera c,int x,int y,double d)
    {
        var curb=SurfaceWeather(Lit(C(163,172,161),d),.93,.35);var asphalt=Lit(C(65,79,88),d);
        if(_weather==WeatherMode.Rain)asphalt=Lit(C(45,65,77),d);
        else if(_weather==WeatherMode.Snow)asphalt=Lit(C(77,94,102),d);
        var stripe=Lit(C(224,215,179),d);var curbEdge=Mul(curb,.77);
        double z=c.Zoom;
        Quad(dc,c,x,y,0,0,1,1,0,curb,curbEdge,.25);
        bool west=Road(w,x-1,y),east=Road(w,x+1,y),north=Road(w,x,y-1),south=Road(w,x,y+1);
        Quad(dc,c,x,y,.16,.16,.84,.84,.2,asphalt);
        if(west)Quad(dc,c,x,y,0,.16,.50,.84,.2,asphalt);
        if(east)Quad(dc,c,x,y,.50,.16,1,.84,.2,asphalt);
        if(north)Quad(dc,c,x,y,.16,0,.84,.50,.2,asphalt);
        if(south)Quad(dc,c,x,y,.16,.50,.84,1,.2,asphalt);
        if(!west&&!east&&!north&&!south)Quad(dc,c,x,y,.16,0,.84,1,.2,asphalt);
        if(_weather==WeatherMode.Rain)
        {
            // Bounded asphalt pools, never on a sidewalk or over road paint.
            int wetHash=Hash(x,y,89);
            double u=.30+Pick(wetHash,5)*.045,v=.29+Pick(wetHash/7,7)*.055;
            if(Pick(wetHash,4)!=0)
            {
                var p=P(c,x,y,u,v,.24);
                Ellipse(dc,p,7.2*z,2.15*z,C(106,153,167,54));
                Ellipse(dc,p+new Vector(-1.3*z,-.45*z),4.3*z,.69*z,C(188,214,220,43));
            }
        }
        else if(_weather==WeatherMode.Snow)
        {
            // Thin compacted snow at edges, open dark tire lanes in each connected direction.
            var slush=Lit(C(178,199,199),d);
            if(west||east)
            {
                Quad(dc,c,x,y,west?0:.18,.165,east?1:.82,.215,.32,slush);
                Quad(dc,c,x,y,west?0:.18,.785,east?1:.82,.835,.32,slush);
            }
            if(north||south)
            {
                Quad(dc,c,x,y,.165,north?0:.18,.215,south?1:.82,.32,slush);
                Quad(dc,c,x,y,.785,north?0:.18,.835,south?1:.82,.32,slush);
            }
        }
        int dirs=(west?1:0)+(east?1:0)+(north?1:0)+(south?1:0);
        if((west||east)&&!(north||south))
        {
            Line(dc,P(c,x,y,.12,.19,.4),P(c,x,y,.88,.19,.4),Mul(stripe,.72),.6*z);
            Line(dc,P(c,x,y,.12,.81,.4),P(c,x,y,.88,.81,.4),Mul(stripe,.72),.6*z);
            Line(dc,P(c,x,y,.30,.50,.5),P(c,x,y,.70,.50,.5),stripe,1.1*z);
        }
        else if((north||south)&&!(west||east))
        {
            Line(dc,P(c,x,y,.19,.12,.4),P(c,x,y,.19,.88,.4),Mul(stripe,.72),.6*z);
            Line(dc,P(c,x,y,.81,.12,.4),P(c,x,y,.81,.88,.4),Mul(stripe,.72),.6*z);
            Line(dc,P(c,x,y,.50,.30,.5),P(c,x,y,.50,.70,.5),stripe,1.1*z);
        }
        else if(dirs>=3 || ((west||east)&&(north||south)))
        {
            // Crossings stop before the center, avoiding cross-hatched asphalt everywhere.
            for(int i=0;i<5;i++)
            {
                double s=.23+i*.117;
                if(west)Quad(dc,c,x,y,.045,s,.15,s+.055,.45,stripe);
                if(east)Quad(dc,c,x,y,.85,s,.955,s+.055,.45,stripe);
                if(north)Quad(dc,c,x,y,s,.045,s+.055,.15,.45,stripe);
                if(south)Quad(dc,c,x,y,s,.85,s+.055,.955,.45,stripe);
            }
        }
        // Sidewalk seams and a storm grate at the lowest corner.
        var seam=Mul(curb,.84);
        Line(dc,P(c,x,y,.03,.87,.7),P(c,x,y,.13,.87,.7),seam,.5*z);
        if(Pick(Hash(x,y),6)==0)Quad(dc,c,x,y,.88,.68,.97,.83,.5,Mul(asphalt,.65),curbEdge,.35);
    }

    public static void DrawObjects(DrawingContext dc,CityWorld world,IsoCamera camera,int x,int y,double hour,bool selected,string weather="clear")
    {
        var old=_weather; var oldDay=_weatherDay;
        _weather=ParseWeather(weather); _weatherDay=Day(hour);
        try { DrawObjectsCore(dc,world,camera,x,y,hour,selected); }
        finally { _weather=old; _weatherDay=oldDay; }
    }

    private static void DrawObjectsCore(DrawingContext dc,CityWorld world,IsoCamera camera,int x,int y,double hour,bool selected)
    {
        var t=world.GetTile(x,y); var d=Day(hour); var h=Hash(x,y,t.Variant+11);
        switch(t.Kind)
        {
            case TileKind.Home: DrawHome(dc,camera,x,y,t,h,d); break;
            case TileKind.Shop: DrawShop(dc,camera,x,y,t,h,d); break;
            case TileKind.Office: DrawOffice(dc,camera,x,y,t,h,d); break;
            case TileKind.Park: DrawPark(dc,camera,x,y,t.Variant,h,d); break;
            case TileKind.Plaza: DrawPlaza(dc,camera,x,y,t.Variant,h,d); break;
            case TileKind.Grass:
                if(Pick(h,5)==0)DrawTree(dc,camera,x,y,.58,.55,13+Pick(h,5),h,d);
                else if(Pick(h,7)==0)DrawBush(dc,camera,x,y,.75,.30,h,d);
                break;
            case TileKind.Road:
                if(Pick(h,5)==0)StreetLamp(dc,camera,x,y,.10,.10,d);
                if(Pick(h,19)==0)StreetLamp(dc,camera,x,y,.90,.90,d);
                break;
        }
        if(selected)
        {
            var a=P(camera,x,y,.045,.045,2); var b=P(camera,x,y,.955,.045,2);
            var c=P(camera,x,y,.955,.955,2); var e=P(camera,x,y,.045,.955,2);
            var accent=C(225,252,205,238);
            Line(dc,a,b,accent,2*camera.Zoom); Line(dc,b,c,accent,2*camera.Zoom);
            Line(dc,c,e,accent,2*camera.Zoom); Line(dc,e,a,accent,2*camera.Zoom);
        }
    }

    private static void Shadow(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double rw,double rh)
        =>Ellipse(dc,P(c,x,y,u,v,.25),rw*c.Zoom,rh*c.Zoom,C(20,40,47,56));

    // A window on either visible facade. Coordinates q and q+w lie along the
    // side itself; z is the (pixel) height above the ground.
    private static Point FacePoint(IsoCamera c,int x,int y,bool sideX,double fixedAxis,double q,double z)
        => sideX ? P(c,x,y,fixedAxis,q,z) : P(c,x,y,q,fixedAxis,z);
    private static void FaceRect(DrawingContext dc,IsoCamera c,int x,int y,bool sideX,double fixedAxis,double q,double q2,double z,double z2,Color col,Color? edge=null,double width=.45)
    {
        var a=FacePoint(c,x,y,sideX,fixedAxis,q,z);
        var b=FacePoint(c,x,y,sideX,fixedAxis,q2,z);
        var f=FacePoint(c,x,y,sideX,fixedAxis,q2,z2);
        var e=FacePoint(c,x,y,sideX,fixedAxis,q,z2);
        Poly(dc,col,edge,width*c.Zoom,a,b,f,e);
    }
    private static void Window(DrawingContext dc,IsoCamera c,int x,int y,bool sideX,double axis,double q,double width,double bottom,double height,double d,int salt,bool modern=false,bool storefront=false)
    {
        var frame=Lit(modern?C(65,86,97):C(86,91,90),d);
        var inFrame=Lit(modern?C(161,182,183):C(229,219,182),d);
        bool lamplit=d<.68 && Pick(Hash(x,y,salt),6)<(d<.35?4:2);
        Color glass = lamplit ? (Pick(salt,3)==0?C(255,209,127):C(255,226,164)) :
            Lit(modern?C(65,119,145):C(62,95,111),d);
        FaceRect(dc,c,x,y,sideX,axis,q,q+width,bottom,bottom+height,frame);
        var inset=Math.Min(width*.14,.028);
        FaceRect(dc,c,x,y,sideX,axis,q+inset,q+width-inset,bottom+.75,bottom+height-.65,glass);
        if(!lamplit)
        {
            var glint=Blend(glass,Lit(C(159,197,200),d),.55);
            FaceRect(dc,c,x,y,sideX,axis,q+inset+.012,q+inset+.035,bottom+1.1,bottom+height-1.05,glint);
        }
        double mid=q+width*.50; 
        if(!modern || storefront)
        {
            Line(dc,FacePoint(c,x,y,sideX,axis,mid,bottom+.8),FacePoint(c,x,y,sideX,axis,mid,bottom+height-.65),inFrame,.65*c.Zoom);
            if(!storefront)Line(dc,FacePoint(c,x,y,sideX,axis,q+inset,bottom+height*.48),FacePoint(c,x,y,sideX,axis,q+width-inset,bottom+height*.48),inFrame,.55*c.Zoom);
        }
        Line(dc,FacePoint(c,x,y,sideX,axis,q-.012,bottom-.15),FacePoint(c,x,y,sideX,axis,q+width+.012,bottom-.15),inFrame,.85*c.Zoom);
    }
    private static void Door(DrawingContext dc,IsoCamera c,int x,int y,bool sideX,double axis,double q,double width,double d,Color col)
    {
        FaceRect(dc,c,x,y,sideX,axis,q-.02,q+width+.02,1.8,14.4,Lit(C(69,82,82),d));
        FaceRect(dc,c,x,y,sideX,axis,q,q+width,2,13.3,col);
        FaceRect(dc,c,x,y,sideX,axis,q+.025,q+width-.025,8.5,12,Lit(C(74,114,124),d));
        var point=FacePoint(c,x,y,sideX,axis,q+width*.80,6.6);
        Ellipse(dc,point,.65*c.Zoom,.65*c.Zoom,C(232,202,134));
    }
    private static void FacadeFloors(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double height,int floors,double day,int h,bool modern)
    {
        int count=modern?3:2;
        double floorH=(height-6)/Math.Max(1,floors);
        for(int floor=0;floor<floors;floor++)
        {
            double bottom=4+floor*floorH+Math.Min(3,floorH*.20);
            double wh=Math.Min(modern?10:9,Math.Max(4,floorH*.60));
            for(int i=0;i<count;i++)
            {
                double q=b+(f-b)*(i+.20)/(count+.03), q2=(f-b)*(.57/(count+.05));
                if(floor==0 && !modern && i==0)continue;
                Window(dc,c,x,y,true,e,q,q2,bottom,wh,day,h+floor*19+i*7,modern);
            }
            for(int i=0;i<count;i++)
            {
                double q=a+(e-a)*(i+.20)/(count+.03), w=(e-a)*(.58/(count+.05));
                if(floor==0 && !modern && i==count-1)continue;
                Window(dc,c,x,y,false,f,q,w,bottom,wh,day,h+floor*31+i*11+23,modern);
            }
            if(floor>0)
            {
                var trim=Lit(modern?C(117,138,143):C(232,212,182),day);
                var zz=bottom-Math.Min(2.4,floorH*.15);
                Line(dc,FacePoint(c,x,y,true,e,b,zz),FacePoint(c,x,y,true,e,f,zz),trim,.8*c.Zoom);
                Line(dc,FacePoint(c,x,y,false,f,a,zz),FacePoint(c,x,y,false,f,e,zz),trim,.8*c.Zoom);
            }
        }
    }

    // Architecture keys are stable per Variant. World projections stay inside
    // the 128x192 atlas cell at (64,148); tallest ornament is below 125px.
    private static void RoofGable(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,
        double z,double pitch,Color roof,Color wall,bool alongX)
    {
        var edge=Mul(roof,.58);roof=SurfaceWeather(roof,.92,.28);var far=Blend(roof,C(219,180,148),_weather==WeatherMode.Snow ? .03 : .13);
        Box(dc,c,x,y,a,b,e,f,z-.65,z+.9,Mul(roof,.72),roof);
        if(alongX)
        {
            double m=(b+f)/2;
            Poly(dc,wall,Mul(wall,.67),.65*c.Zoom,P(c,x,y,e,b,z),P(c,x,y,e,f,z),P(c,x,y,e,m,z+pitch));
            Poly(dc,far,edge,.65*c.Zoom,P(c,x,y,a,b,z+.8),P(c,x,y,e,b,z+.8),P(c,x,y,e,m,z+pitch),P(c,x,y,a,m,z+pitch));
            Poly(dc,roof,edge,.65*c.Zoom,P(c,x,y,a,m,z+pitch),P(c,x,y,e,m,z+pitch),P(c,x,y,e,f,z+.8),P(c,x,y,a,f,z+.8));
            for(int i=1;i<5;i++){double t=i/5d,v=m+(f-m)*t,zz=z+pitch-(pitch-.8)*t;Line(dc,P(c,x,y,a,v,zz),P(c,x,y,e,v,zz),Mul(roof,.79),.55*c.Zoom);}
            Line(dc,P(c,x,y,a,m,z+pitch+.2),P(c,x,y,e,m,z+pitch+.2),Blend(roof,C(224,190,161),_weather==WeatherMode.Snow ? .02 : .22),1.25*c.Zoom);
        }
        else
        {
            double m=(a+e)/2;
            Poly(dc,wall,Mul(wall,.67),.65*c.Zoom,P(c,x,y,a,f,z),P(c,x,y,e,f,z),P(c,x,y,m,f,z+pitch));
            Poly(dc,far,edge,.65*c.Zoom,P(c,x,y,a,b,z+.8),P(c,x,y,a,f,z+.8),P(c,x,y,m,f,z+pitch),P(c,x,y,m,b,z+pitch));
            Poly(dc,roof,edge,.65*c.Zoom,P(c,x,y,m,b,z+pitch),P(c,x,y,m,f,z+pitch),P(c,x,y,e,f,z+.8),P(c,x,y,e,b,z+.8));
            for(int i=1;i<5;i++){double t=i/5d,u=m+(e-m)*t,zz=z+pitch-(pitch-.8)*t;Line(dc,P(c,x,y,u,b,zz),P(c,x,y,u,f,zz),Mul(roof,.79),.55*c.Zoom);}
            Line(dc,P(c,x,y,m,b,z+pitch+.2),P(c,x,y,m,f,z+pitch+.2),Blend(roof,C(224,190,161),_weather==WeatherMode.Snow ? .02 : .22),1.25*c.Zoom);
        }
    }
    private static void RoofHip(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double z,double pitch,Color roof)
    {
        double m=(b+f)/2,r0=a+(e-a)*.31,r1=e-(e-a)*.31;
        var edge=Mul(roof,.58);roof=SurfaceWeather(roof,.92,.28);
        Box(dc,c,x,y,a,b,e,f,z-.6,z+.8,Mul(roof,.70),roof);
        Poly(dc,Blend(roof,C(224,185,158),_weather==WeatherMode.Snow ? .03 : .16),edge,.6*c.Zoom,P(c,x,y,a,b,z+.7),P(c,x,y,e,b,z+.7),P(c,x,y,r1,m,z+pitch),P(c,x,y,r0,m,z+pitch));
        Poly(dc,Mul(roof,.92),edge,.6*c.Zoom,P(c,x,y,a,b,z+.7),P(c,x,y,a,f,z+.7),P(c,x,y,r0,m,z+pitch));
        Poly(dc,roof,edge,.6*c.Zoom,P(c,x,y,r0,m,z+pitch),P(c,x,y,r1,m,z+pitch),P(c,x,y,e,f,z+.7),P(c,x,y,a,f,z+.7));
        Poly(dc,Mul(roof,.75),edge,.6*c.Zoom,P(c,x,y,e,b,z+.7),P(c,x,y,e,f,z+.7),P(c,x,y,r1,m,z+pitch));
        for(int i=1;i<4;i++){double t=i/4d,v=m+(f-m)*t,zz=z+pitch-(pitch-.7)*t;Line(dc,P(c,x,y,r0+(a-r0)*t,v,zz),P(c,x,y,r1+(e-r1)*t,v,zz),Mul(roof,.81),.55*c.Zoom);}
        Line(dc,P(c,x,y,r0,m,z+pitch+.15),P(c,x,y,r1,m,z+pitch+.15),Blend(roof,C(224,190,161),_weather==WeatherMode.Snow ? .02 : .19),1*c.Zoom);
    }
    private static void RoofMansard(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double z,double pitch,Color roof,Color wall,double d,int h)
    {
        double ax=a+(e-a)*.19,bx=b+(f-b)*.19,ex=e-(e-a)*.19,fx=f-(f-b)*.19,zz=z+pitch*.72;
        var edge=Mul(roof,.56);var bareRoof=roof;roof=SurfaceWeather(roof,.93,.28);
        Box(dc,c,x,y,a,b,e,f,z-.7,z+.6,Mul(roof,.66),roof);
        Poly(dc,Blend(roof,C(218,184,147),_weather==WeatherMode.Snow ? .02 : .10),edge,.6*c.Zoom,P(c,x,y,a,b,z),P(c,x,y,e,b,z),P(c,x,y,ex,bx,zz),P(c,x,y,ax,bx,zz));
        Poly(dc,Mul(roof,.88),edge,.6*c.Zoom,P(c,x,y,a,b,z),P(c,x,y,a,f,z),P(c,x,y,ax,fx,zz),P(c,x,y,ax,bx,zz));
        Poly(dc,Mul(roof,.73),edge,.6*c.Zoom,P(c,x,y,e,b,z),P(c,x,y,e,f,z),P(c,x,y,ex,fx,zz),P(c,x,y,ex,bx,zz));
        Poly(dc,roof,edge,.6*c.Zoom,P(c,x,y,a,f,z),P(c,x,y,e,f,z),P(c,x,y,ex,fx,zz),P(c,x,y,ax,fx,zz));
        RoofHip(dc,c,x,y,ax,bx,ex,fx,zz,pitch*.28+1,bareRoof);
        for(int i=0;i<2;i++)
        {
            double u=a+(e-a)*(.23+.35*i),w=(e-a)*.18,v=fx+(f-fx)*.58;
            Box(dc,c,x,y,u,v-.09,u+w,v+.035,z+2.4,z+8.8,wall);
            Window(dc,c,x,y,false,v+.035,u+.025,w-.05,z+3.45,4.35,d,h+i+117);
            RoofGable(dc,c,x,y,u-.012,v-.105,u+w+.012,v+.045,z+8.8,4,bareRoof,wall,false);
        }
    }
    private static void FlatRoof(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double z,Color trim,Color surface)
    {
        Box(dc,c,x,y,a,b,e,f,z-1,z+.8,trim,surface);
        Quad(dc,c,x,y,a+.045,b+.04,e-.045,f-.04,z+1,SurfaceWeather(surface,.97,.32),Mul(surface,.75),.42);
        Box(dc,c,x,y,a,b,e,b+.035,z+.8,z+2.1,trim);
        Box(dc,c,x,y,a,b,a+.035,f,z+.8,z+2.1,trim);
        Box(dc,c,x,y,e-.035,b,e,f,z+.8,z+2.1,trim);
        Box(dc,c,x,y,a,f-.035,e,f,z+.8,z+2.1,trim);
    }
    private static void Chimney(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double z,double d)
    {
        var brick=Lit(C(145,102,83),d);
        Box(dc,c,x,y,u,v,u+.105,v+.11,z-2.2,z+5.4,brick);
        Box(dc,c,x,y,u-.016,v-.016,u+.12,v+.125,z+5.2,z+6.6,Mul(brick,.70));
    }
    private static void Porch(DrawingContext dc,IsoCamera c,int x,int y,double a,double e,double f,double front,double z,Color post,Color roof)
    {
        double v=Math.Min(.96,front),left=Math.Max(.035,a),right=Math.Min(.965,e);
        Box(dc,c,x,y,left,f,right,v,0,2.2,post);
        Box(dc,c,x,y,left,v-.03,left+.025,v,2.2,z,post);
        Box(dc,c,x,y,right-.025,v-.03,right,v,2.2,z,post);
        Poly(dc,SurfaceWeather(roof,.90,.28),Mul(roof,.70),.55*c.Zoom,P(c,x,y,left-.015,f,z+2),P(c,x,y,right+.015,f,z+2),P(c,x,y,right+.015,v,z),P(c,x,y,left-.015,v,z));
    }
    private static void Balcony(DrawingContext dc,IsoCamera c,int x,int y,double a,double e,double f,double z,double d)
    {
        var stone=Lit(C(186,187,172),d);var rail=Lit(C(76,101,103),d);double front=Math.Min(.96,f+.11);
        Box(dc,c,x,y,a,f,e,front,z-.75,z+.7,stone);
        Line(dc,P(c,x,y,a,front,z+5.3),P(c,x,y,e,front,z+5.3),rail,.95*c.Zoom);
        for(int i=0;i<=5;i++){double q=a+(e-a)*i/5;Line(dc,P(c,x,y,q,front,z+.7),P(c,x,y,q,front,z+5.3),rail,.67*c.Zoom);}
    }
    private static void Planter(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double z,double d)
    {
        Box(dc,c,x,y,u,v,u+.13,v+.12,z,z+2,Lit(C(160,139,112),d),Lit(C(83,107,81),d));
        Ellipse(dc,P(c,x,y,u+.065,v+.06,z+4),3.7*c.Zoom,2.8*c.Zoom,Lit(C(91,141,100),d));
    }
    private static void MassWindows(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,
        double lo,double hi,int floors,double d,int h,bool modern,int frontCols,int sideCols)
    {
        double step=(hi-lo)/Math.Max(1,floors);
        for(int i=0;i<floors;i++)
        {
            double z=lo+i*step+Math.Clamp(step*.20,2.1,3.8);
            double wh=Math.Min(modern?11:9,Math.Max(3.2,step*.60));
            if(z+wh>hi-.8)wh=Math.Max(2,hi-z-.8);
            for(int j=0;j<sideCols;j++)
            {
                double pitch=(f-b)/sideCols,q=b+j*pitch+pitch*.16;
                if(i==0 && !modern && j==0 && sideCols>1)continue;
                Window(dc,c,x,y,true,e,q,pitch*.68,z,wh,d,h+i*17+j*7,modern);
            }
            for(int j=0;j<frontCols;j++)
            {
                double pitch=(e-a)/frontCols,q=a+j*pitch+pitch*.16;
                if(i==0 && !modern && j==frontCols-1)continue;
                Window(dc,c,x,y,false,f,q,pitch*.68,z,wh,d,h+i*31+j*11+23,modern);
            }
            if(i>0)Cornice(dc,c,x,y,a,b,e,f,lo+i*step,Lit(modern?C(125,149,151):C(227,208,178),d));
        }
    }
    private static void Cornice(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double z,Color trim)
    {
        Line(dc,P(c,x,y,e,b,z),P(c,x,y,e,f,z),Mul(trim,.82),.9*c.Zoom);
        Line(dc,P(c,x,y,a,f,z),P(c,x,y,e,f,z),trim,.9*c.Zoom);
    }

    private static void DrawHome(DrawingContext dc,IsoCamera c,int x,int y,Tile t,int h,double d)
    {
        int style=Pick(t.Variant,8),floors=Math.Clamp(t.Level+1,2,5);
        var plaster=Lit(Plaster[Pick(h,Plaster.Length)],d);
        var roof=Lit(Roofs[style%Roofs.Length],d);
        var stone=Lit(C(140,145,132),d);var trim=Lit(C(222,207,181),d);
        Shadow(dc,c,x,y,.54,.56,24,10.5);
        if(style==7)
        {
            // Courtyard duplex: two distinct roof heights and a narrow shared entrance.
            double low=12.8*floors+1,high=15*floors+2;
            Box(dc,c,x,y,.07,.11,.48,.89,0,3,stone);
            Box(dc,c,x,y,.07,.11,.48,.83,3,low,plaster);
            MassWindows(dc,c,x,y,.07,.11,.48,.83,3,low,floors,d,h,false,1,2);
            RoofGable(dc,c,x,y,.045,.085,.505,.855,low,11,roof,plaster,false);
            var second=Blend(plaster,Lit(C(198,166,135),d),.38);
            Box(dc,c,x,y,.49,.20,.89,.82,0,3,stone);
            Box(dc,c,x,y,.49,.20,.89,.82,3,high,second);
            MassWindows(dc,c,x,y,.49,.20,.89,.82,3,high,floors,d,h+61,false,1,2);
            RoofGable(dc,c,x,y,.466,.175,.915,.845,high,10,Mul(roof,.87),second,true);
            Door(dc,c,x,y,false,.83,.21,.17,d,Lit(C(118,81,69),d));
            Door(dc,c,x,y,false,.82,.59,.17,d,Lit(C(83,111,105),d));
            Box(dc,c,x,y,.45,.86,.54,.96,0,2.1,stone);
            DrawBush(dc,c,x,y,.86,.93,h+8,d);
            return;
        }
        // Real width/setback/floor height differences instead of eight painted cubes.
        var (a,b,e,f,storey)=style switch
        {
            0=>(.16,.11,.82,.86,15.2), 1=>(.11,.16,.89,.75,12.9),
            2=>(.13,.14,.87,.85,15.1), 3=>(.12,.19,.87,.72,12.5),
            4=>(.22,.10,.80,.85,14.4), 5=>(.13,.12,.87,.78,15.1),
            6=>(.08,.12,.89,.78,16.0), _=>(.13,.13,.86,.86,14.5)
        };
        double height=storey*floors+2,baseZ=3;
        bool modern=style is 3 or 6;
        if(style==3)plaster=Lit(Blend(Plaster[Pick(h,Plaster.Length)],C(205,213,196),.48),d);
        if(style==5)plaster=Lit(Blend(Plaster[Pick(h,Plaster.Length)],C(177,113,89),.30),d);
        Box(dc,c,x,y,a-.035,b-.035,e+.035,f+.035,0,baseZ,stone);
        Box(dc,c,x,y,a,b,e,f,baseZ,height,plaster);
        MassWindows(dc,c,x,y,a,b,e,f,baseZ,height,floors,d,h,modern,style==6?3:2,2);
        double doorQ=style is 1 or 3?(a+e)*.5-.085:a+(e-a)*.63;
        Door(dc,c,x,y,false,f,doorQ,.17,d,Lit(style==3?C(91,112,112):C(122,82,71),d));
        Box(dc,c,x,y,doorQ-.025,f,doorQ+.19,Math.Min(.985,f+.13),0,2.1,stone);
        double ra=a-.035,rb=b-.035,re=e+.035,rf=f+.035;
        switch(style)
        {
            case 0:
                RoofGable(dc,c,x,y,ra,rb,re,rf,height,12,roof,plaster,true);
                Chimney(dc,c,x,y,ra+.15,(rb+rf)*.5+.035,height+9,d);
                break;
            case 1:
                RoofHip(dc,c,x,y,ra,rb,re,rf,height,11,roof);
                Porch(dc,c,x,y,doorQ-.12,doorQ+.28,f,.94,13.3,trim,roof);
                DrawBush(dc,c,x,y,.21,.90,h,d);DrawBush(dc,c,x,y,.77,.89,h+1,d);
                break;
            case 2:
                RoofMansard(dc,c,x,y,ra,rb,re,rf,height,14,roof,plaster,d,h);
                Cornice(dc,c,x,y,a,b,e,f,height-2,trim);
                Balcony(dc,c,x,y,a+.09,e-.09,f,height-storey+3,d);
                break;
            case 3:
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,Lit(C(116,139,112),d));
                Box(dc,c,x,y,a+.10,b+.08,a+.34,b+.26,height+2.2,height+7,Lit(C(143,161,157),d),Lit(C(183,194,182),d));
                var wood=Lit(C(161,131,92),d);
                Box(dc,c,x,y,a,f,e,.94,0,2.2,wood);
                for(int i=1;i<4;i++){double q=a+(e-a)*i/4;Line(dc,P(c,x,y,q,f,2.3),P(c,x,y,q,.94,2.3),Mul(wood,.79),.5*c.Zoom);}
                Porch(dc,c,x,y,doorQ-.14,doorQ+.31,f,.91,12.5,Lit(C(112,126,126),d),Lit(C(79,106,108),d));
                DrawBush(dc,c,x,y,.15,.93,h,d);
                break;
            case 4:
                RoofGable(dc,c,x,y,ra,rb,re,rf,height,17,roof,plaster,false);
                Chimney(dc,c,x,y,(ra+re)*.5+.07,rb+.13,height+13,d);
                DrawTree(dc,c,x,y,.11,.24,16,h,d);
                break;
            case 5:
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,roof);
                double bayFront=Math.Min(.92,f+.125),bayLo=Math.Max(5,storey-1);
                Box(dc,c,x,y,a+.11,f,a+.34,bayFront,bayLo,height-4,Blend(plaster,trim,.20));
                for(int i=0;i<floors-1;i++)
                {
                    double zz=bayLo+3+i*(height-4-bayLo)/(floors-1);
                    Window(dc,c,x,y,false,bayFront,a+.145,.16,zz,7,d,h+i,true,true);
                }
                Box(dc,c,x,y,a+.086,f-.012,a+.364,bayFront+.02,height-4,height-2.4,trim);
                Box(dc,c,x,y,a+.02,f-.015,e-.02,f+.04,height,height+3,plaster);
                Box(dc,c,x,y,a+.13,f-.02,e-.13,f+.045,height+3,height+7,plaster);
                Box(dc,c,x,y,a+.27,f-.02,e-.27,f+.045,height+7,height+11,plaster);
                Line(dc,P(c,x,y,a+.02,f+.045,height+3),P(c,x,y,e-.02,f+.045,height+3),trim,.9*c.Zoom);
                break;
            case 6:
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,Lit(C(110,129,130),d));
                for(int i=1;i<floors;i++)
                    Balcony(dc,c,x,y,a+.05,e-.05,f,baseZ+i*(height-baseZ)/floors+1.5,d);
                Box(dc,c,x,y,a+.13,b+.10,a+.37,b+.29,height+1.5,height+7,Lit(C(123,143,141),d));
                Planter(dc,c,x,y,e-.23,f-.13,height+2.1,d);
                break;
        }
        if(style is 0 or 4)
        {
            if(Pick(h,3)==0)DrawBush(dc,c,x,y,.16,.93,h,d);
            else if(Pick(h,4)==1)StreetLamp(dc,c,x,y,.89,.92,d);
        }
    }

    private static void DrawShop(DrawingContext dc,IsoCamera c,int x,int y,Tile t,int h,double d)
    {
        int style=Pick(t.Variant,8),level=Math.Clamp(t.Level,1,4);
        var (a,b,e,f,baseHeight)=style switch
        {
            0=>(.10,.12,.88,.77,22d),1=>(.27,.20,.78,.70,18d),2=>(.07,.15,.91,.80,25d),
            3=>(.09,.11,.89,.84,27d),4=>(.16,.11,.86,.86,24d),5=>(.11,.14,.82,.76,22d),
            6=>(.11,.12,.88,.79,22d),_=>(.12,.12,.88,.78,23d)
        };
        double height=baseHeight+14.5*(level-1),frontZ=14.5;
        var stucco=Lit(Blend(Plaster[Pick(h,Plaster.Length)],style==4?C(172,105,86):C(195,192,166),style==4?.43:.22),d);
        var signColor=Lit((style%3) switch {0=>C(190,103,84),1=>C(82,147,145),_=>C(181,151,87)},d);
        var roof=Lit(Roofs[(style+2)%Roofs.Length],d);var trim=Lit(C(205,197,172),d);
        Shadow(dc,c,x,y,.55,.56,25,11);
        Box(dc,c,x,y,a,b,e,f,1,height,stucco);
        double w=e-a,depth=f-b;
        bool modern=style is 2 or 3 or 6;
        int frontCols=style==3?3:2;
        for(int i=0;i<frontCols;i++)
        {
            double step=w/(frontCols+1),q=a+.035+step*i;
            Window(dc,c,x,y,false,f,q,step*.82,2.3,12,d,h+3+i*7,true,true);
        }
        Door(dc,c,x,y,false,f,e-Math.Min(.16,w*.24),Math.Min(.13,w*.21),d,Lit(C(86,90,85),d));
        for(int i=0;i<2;i++)
        {
            double step=depth/2;Window(dc,c,x,y,true,e,b+.035+i*step,step*.72,2.3,12,d,h+13+i*11,true,true);
        }
        FaceRect(dc,c,x,y,false,f,a+.02,e-.02,frontZ,frontZ+4,signColor);
        FaceRect(dc,c,x,y,true,e,b+.02,f-.02,frontZ,frontZ+4,Mul(signColor,.87));
        var glyph=IsNight(d)?C(255,230,167):C(244,231,207);
        for(int i=0;i<4;i++)
        {
            double q=a+w*(.16+.15*i);
            FaceRect(dc,c,x,y,false,f,q,q+w*.063,frontZ+1.0,frontZ+2.5,glyph);
        }
        for(int floor=1;floor<level;floor++)
        {
            double z=baseHeight+2+(floor-1)*14.5;
            for(int i=0;i<2;i++)
            {
                Window(dc,c,x,y,false,f,a+w*(.16+i*.43),w*.26,z,8,d,h+37+floor*13+i,modern);
                Window(dc,c,x,y,true,e,b+depth*(.16+i*.43),depth*.26,z,8,d,h+53+floor*17+i,modern);
            }
        }
        double ra=a-.035,rb=b-.035,re=e+.035,rf=f+.035;
        Cornice(dc,c,x,y,a,b,e,f,height-1,trim);
        switch(style)
        {
            case 0: // Bistro canopy and outdoor cafe table.
                ShopAwning(dc,c,x,y,a,e,f,Math.Min(.97,f+.15),frontZ,signColor,false);
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,Lit(C(113,131,136),d));
                CafeSet(dc,c,x,y,.20,.91,d);
                break;
            case 1: // Compact kiosk: broad hipped cap and projecting service counter.
                RoofHip(dc,c,x,y,ra-.04,rb-.04,re+.04,rf+.035,height,8,roof);
                Box(dc,c,x,y,a+.04,f,e-.04,Math.Min(.93,f+.13),5,7,Lit(C(163,128,88),d));
                DrawBush(dc,c,x,y,.13,.78,h,d);DrawBush(dc,c,x,y,.92,.79,h+1,d);
                break;
            case 2: // Covered market: long gable and posts framing stall frontage.
                RoofGable(dc,c,x,y,ra,rb,re,rf,height,12,roof,stucco,true);
                Porch(dc,c,x,y,a+.02,e-.02,f,.96,frontZ-.4,trim,roof);
                Basket(dc,c,x,y,.20,.93,d);Basket(dc,c,x,y,.40,.93,d);
                break;
            case 3: // Boutique with restrained flat canopy and glazed rooftop light.
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,Lit(C(103,125,133),d));
                Box(dc,c,x,y,a+.14,b+.16,e-.13,f-.14,height+2,height+5,Lit(C(109,141,149),d),Lit(C(151,187,188),d));
                Box(dc,c,x,y,a,f,e,Math.Min(.97,f+.10),frontZ-.3,frontZ+.9,Mul(signColor,.78));
                break;
            case 4: // Historic brick storefront, front-facing gable & masonry bands.
                RoofGable(dc,c,x,y,ra,rb,re,rf,height,15,roof,stucco,false);
                Chimney(dc,c,x,y,(ra+re)*.5+.07,rb+.14,height+10,d);
                ShopAwning(dc,c,x,y,a+.09,e-.09,f,.975,frontZ,Lit(C(146,92,76),d),false,3);
                break;
            case 5: // Corner bakery with awnings on two street elevations.
                RoofMansard(dc,c,x,y,ra,rb,re,rf,height,11,roof,stucco,d,h);
                ShopAwning(dc,c,x,y,a,e,f,.94,frontZ,signColor,false);
                ShopAwning(dc,c,x,y,b,f,e,.96,frontZ,Mul(signColor,.90),true);
                break;
            case 6: // Restaurant roof terrace, plants and tables.
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,Lit(C(125,139,117),d));
                Box(dc,c,x,y,a+.09,b+.08,a+.35,b+.26,height+2,height+8,Lit(C(140,160,156),d));
                Planter(dc,c,x,y,e-.20,f-.14,height+2,d);
                Ellipse(dc,P(c,x,y,.53,.53,height+5.2),4*c.Zoom,2.1*c.Zoom,Lit(C(213,182,133),d));
                Porch(dc,c,x,y,a+.06,e-.06,f,.96,frontZ-.4,trim,signColor);
                break;
            case 7: // Two-stage commercial block, stepped roof & side stair mass.
                FlatRoof(dc,c,x,y,ra,rb,re,rf,height,trim,roof);
                Box(dc,c,x,y,a+.04,b+.045,a+.36,b+.36,height+1.6,height+8,stucco);
                RoofHip(dc,c,x,y,a+.02,b+.02,a+.38,b+.38,height+8,6,roof);
                Box(dc,c,x,y,e-.21,f-.10,e+.015,f+.13,1,17,Lit(C(144,164,159),d));
                Window(dc,c,x,y,false,f+.13,e-.19,.16,2.3,11,d,h+83,true,true);
                break;
        }
    }
    private static void ShopAwning(DrawingContext dc,IsoCamera c,int x,int y,double q0,double q1,double axis,double edge,double z,Color col,bool sideX,int strips=7)
    {
        var pale=Blend(col,C(241,223,174),.62);
        for(int i=0;i<strips;i++)
        {
            double l=q0+(q1-q0)*i/strips,r=q0+(q1-q0)*(i+1)/strips;
            var fill=i%2==0?col:pale;
            Poly(dc,SurfaceWeather(fill,.58,.23),Mul(fill,.78),.35*c.Zoom,FacePoint(c,x,y,sideX,axis,l,z-.2),FacePoint(c,x,y,sideX,axis,r,z-.2),FacePoint(c,x,y,sideX,edge,r,z-2.8),FacePoint(c,x,y,sideX,edge,l,z-2.8));
        }
        Line(dc,FacePoint(c,x,y,sideX,edge,q0,z-2.8),FacePoint(c,x,y,sideX,edge,q1,z-2.8),Mul(col,.70),1*c.Zoom);
    }
    private static void CafeSet(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double d)
    {
        var iron=Lit(C(76,94,94),d);var wood=Lit(C(185,147,108),d);
        Line(dc,P(c,x,y,u,v,0),P(c,x,y,u,v,4),iron,1*c.Zoom);
        Ellipse(dc,P(c,x,y,u,v,4),4*c.Zoom,2.2*c.Zoom,wood,iron,.6*c.Zoom);
        Ellipse(dc,P(c,x,y,u+.14,v,1.8),2.1*c.Zoom,1.25*c.Zoom,wood);
        Ellipse(dc,P(c,x,y,u-.12,v-.02,1.8),2.1*c.Zoom,1.25*c.Zoom,wood);
    }
    private static void Basket(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double d)
    {
        Box(dc,c,x,y,u-.065,v-.04,u+.065,v+.04,0,3,Lit(C(157,122,82),d));
        Ellipse(dc,P(c,x,y,u,v,3.2),2.6*c.Zoom,1.4*c.Zoom,Lit(C(184,115,82),d));
    }

    private static void DrawOffice(DrawingContext dc,IsoCamera c,int x,int y,Tile t,int h,double d)
    {
        int style=Pick(t.Variant,8),floors=Math.Clamp(2+t.Level,3,6);
        var facade=Lit(OfficeFaces[style%OfficeFaces.Length],d);
        var trim=Lit(C(177,190,183),d);var glass=Lit(C(59,100,122),d);
        var brick=Lit(Blend(Plaster[Pick(h,Plaster.Length)],C(164,112,92),.57),d);
        var roof=Lit(Roofs[(style+1)%Roofs.Length],d);
        Shadow(dc,c,x,y,.55,.56,25,11);
        double height=15.5*floors+3;
        switch(style)
        {
            case 0:
                // Civic masonry, broad cornice and stone pilasters.
                OfficeMass(dc,c,x,y,.10,.12,.90,.86,3,height,floors,d,h,brick,trim,2,2,false,false);
                MasonryPilasters(dc,c,x,y,.10,.12,.90,.86,4,height-1,d);
                Lobby(dc,c,x,y,.10,.90,.86,d);
                FlatRoof(dc,c,x,y,.06,.085,.94,.90,height,trim,roof);
                Box(dc,c,x,y,.34,.18,.66,.43,height+2,height+9,brick,trim);
                break;
            case 1:
                // Slim vertically ribbed glass tower, wider ground lobby.
                Box(dc,c,x,y,.10,.12,.90,.88,0,14,Lit(C(145,158,151),d));
                Lobby(dc,c,x,y,.10,.90,.88,d);
                OfficeMass(dc,c,x,y,.25,.24,.76,.75,14,height+7,floors-1,d,h,facade,trim,2,2,true,true);
                FlatRoof(dc,c,x,y,.22,.21,.79,.78,height+7,trim,glass);
                OfficePlant(dc,c,x,y,.35,.32,height+9,d);
                Antenna(dc,c,x,y,.68,.64,height+10,height+18,d);
                break;
            case 2:
                // Stepped tower: wide podium, inset main mass and second setback.
                double pod=16.2,step=height-16;
                OfficeMass(dc,c,x,y,.09,.10,.91,.90,2,pod,1,d,h,brick,trim,3,2,true,false);
                Lobby(dc,c,x,y,.09,.91,.90,d);
                FlatRoof(dc,c,x,y,.055,.07,.945,.93,pod,trim,Lit(C(112,134,115),d));
                OfficeMass(dc,c,x,y,.19,.18,.80,.81,pod+1.6,step,floors-2,d,h+39,facade,trim,2,2,true,true);
                Box(dc,c,x,y,.17,.16,.82,.83,step-.8,step+1.8,trim);
                OfficeMass(dc,c,x,y,.29,.26,.73,.68,step+1.3,height,1,d,h+76,facade,trim,2,1,true,true);
                FlatRoof(dc,c,x,y,.265,.235,.755,.705,height,trim,glass);
                Planter(dc,c,x,y,.77,.76,pod+1.8,d);
                break;
            case 3:
                // Broad horizontal ribbon-glass body above inset podium.
                Box(dc,c,x,y,.175,.19,.825,.81,0,13,Lit(C(145,159,153),d));
                Lobby(dc,c,x,y,.175,.825,.81,d);
                OfficeMass(dc,c,x,y,.075,.14,.925,.86,13,height-7,floors-1,d,h,facade,trim,3,2,true,true);
                FlatRoof(dc,c,x,y,.045,.105,.955,.895,height-7,trim,Lit(C(112,134,115),d));
                Box(dc,c,x,y,.25,.26,.69,.65,height-5,height-1,Lit(C(106,129,137),d),Lit(C(145,176,177),d));
                break;
            case 4:
                // Offset corner landmark with lower attached annex.
                OfficeMass(dc,c,x,y,.07,.13,.40,.84,1,height*.49,Math.Max(1,floors/2),d,h+13,brick,trim,1,2,false,false);
                FlatRoof(dc,c,x,y,.045,.10,.425,.87,height*.49,trim,roof);
                OfficeMass(dc,c,x,y,.43,.20,.88,.77,1,height+6,floors,d,h,facade,trim,2,2,true,true);
                FlatRoof(dc,c,x,y,.405,.175,.905,.80,height+6,trim,glass);
                Box(dc,c,x,y,.55,.32,.76,.56,height+8,height+14,facade,trim);
                Antenna(dc,c,x,y,.70,.47,height+14,height+19,d);
                break;
            case 5:
                // Historic masonry headquarters with roof crown and clock face.
                OfficeMass(dc,c,x,y,.115,.14,.885,.86,2,height-10,floors,d,h,brick,trim,3,2,false,false);
                MasonryPilasters(dc,c,x,y,.115,.14,.885,.86,3,height-11,d);
                Lobby(dc,c,x,y,.115,.885,.86,d);
                RoofMansard(dc,c,x,y,.08,.105,.92,.895,height-10,15,roof,brick,d,h);
                Box(dc,c,x,y,.39,.66,.63,.85,height-5,height+9,brick,trim);
                ClockFace(dc,c,x,y,.51,.85,height+3,d);
                RoofGable(dc,c,x,y,.37,.64,.65,.87,height+9,7,roof,brick,false);
                break;
            case 6:
                // Atrium office with a raised glass skylight.
                OfficeMass(dc,c,x,y,.095,.12,.905,.87,2,height-6,floors,d,h,facade,trim,3,3,true,false);
                Lobby(dc,c,x,y,.095,.905,.87,d);
                FlatRoof(dc,c,x,y,.06,.085,.94,.905,height-6,trim,Lit(C(119,140,126),d));
                Box(dc,c,x,y,.22,.27,.78,.66,height-4,height,Lit(C(133,155,157),d),glass);
                RoofGable(dc,c,x,y,.20,.25,.80,.68,height,8,Lit(C(108,158,168),d),Lit(C(132,177,181),d),true);
                for(int i=1;i<5;i++){double u=.20+.60*i/5;Line(dc,P(c,x,y,u,.25,height+.8),P(c,x,y,u,.465,height+8),trim,.7*c.Zoom);Line(dc,P(c,x,y,u,.465,height+8),P(c,x,y,u,.68,height+.8),trim,.7*c.Zoom);}
                break;
            case 7:
                // Paired wings and shared connecting podium.
                Box(dc,c,x,y,.075,.10,.925,.89,0,11,Lit(C(142,158,153),d));
                Lobby(dc,c,x,y,.075,.925,.89,d);
                OfficeMass(dc,c,x,y,.11,.19,.47,.79,11,height-12,Math.Max(1,floors-2),d,h+7,facade,trim,1,2,true,true);
                FlatRoof(dc,c,x,y,.085,.165,.495,.815,height-12,trim,Lit(C(116,140,120),d));
                OfficeMass(dc,c,x,y,.52,.11,.89,.82,11,height,floors-1,d,h+31,brick,trim,1,3,true,false);
                FlatRoof(dc,c,x,y,.495,.085,.915,.845,height,trim,glass);
                OfficePlant(dc,c,x,y,.61,.20,height+2,d);
                break;
        }
    }
    private static void OfficeMass(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double lo,double hi,int floors,double d,int h,Color facade,Color trim,int frontCols,int sideCols,bool modern,bool ribbons)
    {
        Box(dc,c,x,y,a,b,e,f,lo,hi,facade);
        if(!ribbons)MassWindows(dc,c,x,y,a,b,e,f,lo,hi,floors,d,h,modern,frontCols,sideCols);
        else RibbonFloors(dc,c,x,y,a,b,e,f,lo,hi,floors,d,h);
        Cornice(dc,c,x,y,a,b,e,f,lo+.6,trim);Cornice(dc,c,x,y,a,b,e,f,hi-.65,trim);
    }
    private static void RibbonFloors(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double lo,double hi,int floors,double d,int h)
    {
        double step=(hi-lo)/Math.Max(1,floors);
        var trim=Lit(C(154,179,183),d);var blue=Lit(C(63,104,126),d);
        for(int row=0;row<floors;row++)
        {
            double z=lo+row*step+Math.Min(step*.17,2.4),zh=Math.Max(3,Math.Min(step*.64,hi-z-.6));
            for(int side=0;side<2;side++)
            {
                bool sx=side==1;double start=sx?b:a,end=sx?f:e,axis=sx?e:f;
                double left=start+.035,right=end-.035;
                FaceRect(dc,c,x,y,sx,axis,left,right,z,z+zh,blue);
                for(int j=0;j<4;j++)
                {
                    double q=left+(right-left)*j/4.0,span=(right-left)/4;
                    if(d<.58&&Pick(h+row*13+j*31+side*7,5)<2)
                        FaceRect(dc,c,x,y,sx,axis,q+.014,q+span-.014,z+.7,z+zh-.7,C(245,207,144));
                    Line(dc,FacePoint(c,x,y,sx,axis,q,z),FacePoint(c,x,y,sx,axis,q,z+zh),trim,.7*c.Zoom);
                }
                Line(dc,FacePoint(c,x,y,sx,axis,left,z+zh),FacePoint(c,x,y,sx,axis,right,z+zh),trim,.8*c.Zoom);
            }
        }
    }
    private static void Lobby(DrawingContext dc,IsoCamera c,int x,int y,double a,double e,double f,double d)
    {
        var blue=Lit(C(48,85,101),d);var trim=Lit(C(180,188,171),d);
        double mid=(a+e)/2,w=Math.Min(.25,(e-a)*.38);
        FaceRect(dc,c,x,y,false,f,mid-w/2,mid+w/2,1.8,13.8,blue,trim,.9);
        Line(dc,P(c,x,y,mid,f,2),P(c,x,y,mid,f,13.7),trim,.85*c.Zoom);
    }
    private static void MasonryPilasters(DrawingContext dc,IsoCamera c,int x,int y,double a,double b,double e,double f,double lo,double hi,double d)
    {
        var stone=Lit(C(209,194,167),d);
        for(int i=0;i<3;i++)
        {
            double q=a+.025+(e-a-.05)*i/2;Line(dc,P(c,x,y,q,f,lo),P(c,x,y,q,f,hi),stone,1.6*c.Zoom);
            q=b+.025+(f-b-.05)*i/2;Line(dc,P(c,x,y,e,q,lo),P(c,x,y,e,q,hi),Mul(stone,.83),1.45*c.Zoom);
        }
    }
    private static void OfficePlant(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double z,double d)
    {
        var col=Lit(C(116,127,126),d);
        Box(dc,c,x,y,u,v,u+.18,v+.17,z,z+5.1,col);
        for(int i=0;i<3;i++){double q=u+.03+i*.05;Line(dc,P(c,x,y,q,v+.02,z+5.2),P(c,x,y,q,v+.145,z+5.2),Mul(col,.66),.7*c.Zoom);}
    }
    private static void Antenna(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double lo,double hi,double d)
    {
        Line(dc,P(c,x,y,u,v,lo),P(c,x,y,u,v,hi),Lit(C(180,188,171),d),.9*c.Zoom);
        Ellipse(dc,P(c,x,y,u,v,hi),.75*c.Zoom,.75*c.Zoom,C(231,100,78));
    }
    private static void ClockFace(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double z,double d)
    {
        var p=P(c,x,y,u,v,z);var dial=Lit(C(232,222,193),d);
        Ellipse(dc,p,3.4*c.Zoom,3.8*c.Zoom,dial,Lit(C(88,100,97),d),.65*c.Zoom);
        Line(dc,p,p+new Vector(.35*c.Zoom,-2.1*c.Zoom),Lit(C(75,86,86),d),.65*c.Zoom);
        Line(dc,p,p+new Vector(1.7*c.Zoom,1.05*c.Zoom),Lit(C(75,86,86),d),.65*c.Zoom);
    }

    private static void DrawPark(DrawingContext dc,IsoCamera c,int x,int y,int variant,int h,double d)
    {
        switch(Pick(variant,4))
        {
            case 0:
                DrawTree(dc,c,x,y,.23,.18,15+Pick(h,8),h,d);
                DrawTree(dc,c,x,y,.80,.24,12+Pick(h/8,5),h+9,d);
                DrawBench(dc,c,x,y,.61,.77,d);DrawBush(dc,c,x,y,.21,.76,h,d);break;
            case 1:
                DrawTree(dc,c,x,y,.19,.18,19,h,d);
                DrawBush(dc,c,x,y,.75,.22,h+9,d);Pond(dc,c,x,y,.55,.55,d,false);
                DrawBench(dc,c,x,y,.74,.81,d);break;
            case 2:
                for(int i=0;i<3;i++)
                {
                    double u=.2+.30*i;
                    Box(dc,c,x,y,u-.11,.14,u+.11,.34,0,1.9,Lit(C(128,142,107),d),Lit(C(78,117,84),d));
                    for(int j=0;j<3;j++)Ellipse(dc,P(c,x,y,u-.05+.05*j,.25,3),1.7*c.Zoom,1.15*c.Zoom,Lit(j%2==0?C(218,145,116):C(225,200,112),d));
                }
                DrawTree(dc,c,x,y,.20,.77,14,h,d);DrawBench(dc,c,x,y,.69,.75,d);break;
            case 3:
                DrawTree(dc,c,x,y,.19,.17,18,h,d);
                Porch(dc,c,x,y,.32,.70,.40,.81,13.8,Lit(C(209,193,161),d),Lit(C(100,136,127),d));
                DrawBush(dc,c,x,y,.82,.83,h,d);break;
        }
        if(variant>=4)StreetLamp(dc,c,x,y,.68,.11,d);
    }
    private static void DrawPlaza(DrawingContext dc,IsoCamera c,int x,int y,int variant,int h,double d)
    {
        switch(Pick(variant,4))
        {
            case 0: Pond(dc,c,x,y,.50,.50,d,true);break;
            case 1:
                Box(dc,c,x,y,.10,.10,.31,.34,0,3,Lit(C(143,151,135),d),Lit(C(84,108,87),d));
                DrawTree(dc,c,x,y,.20,.22,17,h,d);
                DrawBench(dc,c,x,y,.54,.72,d);StreetLamp(dc,c,x,y,.80,.22,d);break;
            case 2:
                CafeSet(dc,c,x,y,.30,.34,d);CafeSet(dc,c,x,y,.72,.69,d);
                Planter(dc,c,x,y,.11,.75,0,d);Planter(dc,c,x,y,.72,.12,0,d);
                break;
            case 3:
                Box(dc,c,x,y,.34,.34,.66,.66,0,4,Lit(C(154,164,158),d));
                Box(dc,c,x,y,.43,.43,.57,.57,4,12,Lit(C(140,155,147),d));
                Ellipse(dc,P(c,x,y,.50,.50,16),3.3*c.Zoom,4.6*c.Zoom,Lit(C(123,160,150),d));
                DrawBench(dc,c,x,y,.74,.83,d);break;
        }
        if(variant>=4)StreetLamp(dc,c,x,y,.90,.10,d);
    }
    private static void Pond(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double d,bool fountain)
    {
        var z=c.Zoom;
        Ellipse(dc,P(c,x,y,u,v,0),12*z,6.3*z,C(28,45,51,55));
        Ellipse(dc,P(c,x,y,u,v,2),11.5*z,6*z,Lit(C(143,152,146),d),Lit(C(89,112,118),d),.5*z);
        Ellipse(dc,P(c,x,y,u,v,3),9*z,4.7*z,SurfaceWeather(Lit(C(66,144,157),d),.65,.30),SurfaceWeather(Lit(C(172,205,193),d),.72,.23),.7*z);
        Ellipse(dc,P(c,x,y,u,v,3),5.7*z,2.7*z,SurfaceWeather(Lit(C(91,167,170),d),.85,.29));
        if(fountain && _weather!=WeatherMode.Snow){Line(dc,P(c,x,y,u,v,3),P(c,x,y,u,v,13),C(171,217,224,210),1*z);Ellipse(dc,P(c,x,y,u,v,13),1.2*z,1.7*z,C(214,237,230,200));}
    }

    private static void DrawBench(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double d)
    {
        var wood=Lit(C(170,116,76),d);var iron=Lit(C(71,92,93),d);
        Box(dc,c,x,y,u-.13,v-.045,u+.13,v+.04,1.5,3.8,wood);
        Line(dc,P(c,x,y,u-.10,v,0),P(c,x,y,u-.10,v,3.4),iron,1.15*c.Zoom);
        Line(dc,P(c,x,y,u+.10,v,0),P(c,x,y,u+.10,v,3.4),iron,1.15*c.Zoom);
        Line(dc,P(c,x,y,u-.12,v-.045,4.0),P(c,x,y,u-.12,v-.045,7),iron,.9*c.Zoom);
        Line(dc,P(c,x,y,u+.12,v-.045,4.0),P(c,x,y,u+.12,v-.045,7),iron,.9*c.Zoom);
        Poly(dc,wood,Mul(wood,.63),.4*c.Zoom,P(c,x,y,u-.13,v-.045,5.2),P(c,x,y,u+.13,v-.045,5.2),P(c,x,y,u+.13,v-.045,7.2),P(c,x,y,u-.13,v-.045,7.2));
    }
    private static void DrawBush(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,int h,double d)
    {
        var dark=SurfaceWeather(Lit(C(69,108,86),d),.08,.40);var green=SurfaceWeather(Lit(C(104,143,96),d),.24,.43);
        Shadow(dc,c,x,y,u,v,5,2.5);
        Ellipse(dc,P(c,x,y,u-.045,v,3.2),3.7*c.Zoom,3.2*c.Zoom,dark);
        Ellipse(dc,P(c,x,y,u+.045,v,3.0),4.3*c.Zoom,3.3*c.Zoom,green);
        Ellipse(dc,P(c,x,y,u,v-.04,5.2),3.25*c.Zoom,2.8*c.Zoom,SurfaceWeather(Mul(green,1.14),.88,.18));
    }
    private static void DrawTree(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double h,int salt,double d)
    {
        double z=c.Zoom;
        Shadow(dc,c,x,y,u+.02,v+.02,6.7,3.5);
        var trunk=Lit(C(123,94,67),d);
        Line(dc,P(c,x,y,u,v,1),P(c,x,y,u,v,h*.63),trunk,2.0*z);
        var pal=new[]{ C(65,114,90),C(83,131,102),C(111,145,85),C(84,126,112),C(156,144,88) };
        var green=SurfaceWeather(Lit(pal[Pick(salt,pal.Length)],d),.12,.42);
        double r=5.8+(h-12)*.27;
        // Layered irregular canopy, with warm top-side highlight and shaded base.
        Ellipse(dc,P(c,x,y,u+.07,v+.02,h*.73),r*z,r*.76*z,Mul(green,.76));
        Ellipse(dc,P(c,x,y,u-.045,v+.015,h*.82),r*.82*z,r*.82*z,green);
        Ellipse(dc,P(c,x,y,u+.01,v-.075,h*.99),r*.73*z,r*.72*z,SurfaceWeather(Blend(green,Lit(C(178,184,105),d),.26),.80,.26));
        Ellipse(dc,P(c,x,y,u-.045,v-.015,h*1.07),r*.47*z,r*.42*z,SurfaceWeather(Blend(green,Lit(C(195,196,120),d),.38),.98,.25));
    }
    private static void StreetLamp(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double d)
    {
        double z=c.Zoom;var post=Lit(C(72,91,97),d);
        double height=19.0;
        var top=P(c,x,y,u,v,height);
        Line(dc,P(c,x,y,u,v,1),top,post,1.2*z);
        Line(dc,top,top+new Vector(2.7*z,-1.0*z),post,.9*z);
        var head=top+new Vector(3.0*z,-.45*z);
        if(IsNight(d))
        {
            if(_weather==WeatherMode.Rain)
            {
                var reflection=P(c,x,y,u+.08,v-.02,.4);
                Ellipse(dc,reflection,8.5*z,2.65*z,C(255,199,103,34));
                Ellipse(dc,reflection,4.0*z,.85*z,C(255,233,163,74));
            }
            Ellipse(dc,P(c,x,y,u+.04,v-.02,.35),8.4*z,4.2*z,C(255,215,132,18));
            Ellipse(dc,head,3.7*z,3.3*z,C(255,209,113,26));
            Ellipse(dc,head,1.95*z,1.65*z,C(255,229,169,215));
        }
        else Ellipse(dc,head,1.7*z,1.0*z,Lit(C(198,199,164),d),post,.4*z);
    }
}

