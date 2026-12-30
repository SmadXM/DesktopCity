using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace DesktopCity;

/// <summary>Quiet, architectural miniature styling. Geometry is in world tiles and
/// vertical screen-pixels, so every detail stays aligned at any camera zoom.</summary>
public static class CityArt
{
    private static readonly Dictionary<Color, SolidColorBrush> Brushes = new();
    private static readonly Dictionary<(Color, double), Pen> Pens = new();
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
        Quad(dc,c,x,y,a,b,e,f,hi,roof??Blend(col,C(244,235,208),.13),edge,.5);
    }
    private static bool Road(CityWorld w,int x,int y) => x>=0&&y>=0&&x<w.Width&&y<w.Height&&w.GetTile(x,y).Kind==TileKind.Road;
    private static bool Water(CityWorld w,int x,int y) => x>=0&&y>=0&&x<w.Width&&y<w.Height&&w.GetTile(x,y).Kind==TileKind.Water;

    public static void DrawGround(DrawingContext dc,CityWorld world,IsoCamera camera,int x,int y,double hour)
    {
        var t=world.GetTile(x,y);
        var d=Day(hour); var h=Hash(x,y,t.Variant+2);
        var z=camera.Zoom;
        var grout=Lit(C(66,86,86),d);
        if(t.Kind==TileKind.Water)
        {
            var water=Lit(Blend(C(60,125,145),C(35,104,126),Pick(h,5)/8.0),d);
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
            var quay=Lit(C(158,166,153),d); var dark=Mul(quay,.73);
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
            var stone=Lit(Blend(C(168,173,159),C(184,177,154),Pick(h,5)/5.0),d);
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
        var grass=Lit(Blend(C(100,145,111),C(127,157,109),Pick(h,6)/6.0),d);
        Quad(dc,camera,x,y,0,0,1,1,0,grass,grout,.19);
        if(t.Kind==TileKind.Home)
        {
            var stone=Lit(C(181,176,154),d);
            Quad(dc,camera,x,y,.08,.08,.92,.92,.7,stone,Mul(stone,.86),.4);
            Quad(dc,camera,x,y,.16,.16,.84,.84,.85,Lit(C(142,156,128),d));
        }
        else if(t.Kind==TileKind.Park)
        {
            var path=Lit(C(205,186,145),d);
            Quad(dc,camera,x,y,.40,0,.60,1,.6,path,Mul(path,.88),.35);
            Quad(dc,camera,x,y,0,.43,1,.57,.6,path);
        }
        else if(Pick(h,3)==0)
        {
            var tuft=Mul(grass,1.10);
            Ellipse(dc,P(camera,x,y,.27,.68,.4),2.3*z,1*z,tuft);
            Ellipse(dc,P(camera,x,y,.82,.22,.4),1.8*z,.8*z,tuft);
        }
    }

    private static void DrawRoad(DrawingContext dc,CityWorld w,IsoCamera c,int x,int y,double d)
    {
        var curb=Lit(C(163,172,161),d);var asphalt=Lit(C(65,79,88),d);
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

    public static void DrawObjects(DrawingContext dc,CityWorld world,IsoCamera camera,int x,int y,double hour,bool selected)
    {
        var t=world.GetTile(x,y); var d=Day(hour); var h=Hash(x,y,t.Variant+11);
        switch(t.Kind)
        {
            case TileKind.Home: DrawHome(dc,camera,x,y,t,h,d); break;
            case TileKind.Shop: DrawShop(dc,camera,x,y,t,h,d); break;
            case TileKind.Office: DrawOffice(dc,camera,x,y,t,h,d); break;
            case TileKind.Park: DrawPark(dc,camera,x,y,h,d); break;
            case TileKind.Plaza: DrawPlaza(dc,camera,x,y,h,d); break;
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

    private static void DrawHome(DrawingContext dc,IsoCamera c,int x,int y,Tile t,int h,double d)
    {
        int variant=Pick(h,Plaster.Length);
        int floors=Math.Clamp(t.Level+1,2,5);
        // Slight setbacks and asymmetry distinguish townhouses without breaking the block.
        double a=.13+Pick(h,3)*.035,b=.13+Pick(h/7,3)*.035,e=.86,f=.86;
        double height=15.5*floors+2;
        var plaster=Lit(Plaster[variant],d);
        var roof=Lit(Roofs[Pick(t.Variant+variant,Roofs.Length)],d);
        Shadow(dc,c,x,y,.56,.58,24,10.5);
        Box(dc,c,x,y,a-.045,b-.045,e+.045,f+.045,0,3,Lit(C(121,132,126),d));
        Box(dc,c,x,y,a,b,e,f,3,height,plaster);
        FacadeFloors(dc,c,x,y,a,b,e,f,height,floors,d,h,false);
        double doorQ=a+(e-a)*.64;
        Door(dc,c,x,y,false,f,doorQ,.17,d,Lit(C(122,82,71),d));
        Box(dc,c,x,y,doorQ-.025,f,doorQ+.19,Math.Min(1,f+.095),0,2.1,Lit(C(155,160,148),d));
        // Clean eaves and gabled roof, with individually readable planes and terracotta ribs.
        double ra=a-.045,rb=b-.045,re=e+.045,rf=f+.045,mid=(rb+rf)*.50;
        double pitch=9+Pick(h/11,5);
        var eave=Lit(C(92,99,95),d);
        Box(dc,c,x,y,ra,rb,re,rf,height-.8,height+1.15,eave,roof);
        Poly(dc,plaster,Mul(plaster,.67),.65*c.Zoom,P(c,x,y,re,rb,height),P(c,x,y,re,rf,height),P(c,x,y,re,mid,height+pitch));
        Poly(dc,Blend(roof,C(219,180,148),.12),Mul(roof,.62),.65*c.Zoom,
            P(c,x,y,ra,rb,height+1),P(c,x,y,re,rb,height+1),P(c,x,y,re,mid,height+pitch),P(c,x,y,ra,mid,height+pitch));
        Poly(dc,roof,Mul(roof,.61),.65*c.Zoom,
            P(c,x,y,ra,mid,height+pitch),P(c,x,y,re,mid,height+pitch),P(c,x,y,re,rf,height+1),P(c,x,y,ra,rf,height+1));
        for(int i=1;i<5;i++)
        {
            double v=mid+(rf-mid)*i/5.0, zz=height+pitch-(pitch-1)*i/5.0;
            Line(dc,P(c,x,y,ra,v,zz),P(c,x,y,re,v,zz),Mul(roof,.80),.52*c.Zoom);
        }
        Line(dc,P(c,x,y,ra,mid,height+pitch+.25),P(c,x,y,re,mid,height+pitch+.25),Blend(roof,C(224,190,161),.22),1.25*c.Zoom);
        if(Pick(h,3)!=1)
        {
            var chimney=Lit(C(145,102,83),d);
            var cx=ra+.17;var cy=mid+.08;
            Box(dc,c,x,y,cx,cy,cx+.12,cy+.12,height+pitch-3,height+pitch+4.0,chimney);
            Box(dc,c,x,y,cx-.016,cy-.016,cx+.136,cy+.136,height+pitch+4,height+pitch+5,Mul(chimney,.70));
        }
        if(Pick(h,3)==0)DrawBush(dc,c,x,y,.16,.93,h,d);
        else if(Pick(h,4)==1)StreetLamp(dc,c,x,y,.89,.92,d);
    }

    private static void DrawShop(DrawingContext dc,IsoCamera c,int x,int y,Tile t,int h,double d)
    {
        int level=Math.Clamp(t.Level,1,4);
        double a=.10,b=.12,e=.88,f=.84,height=24+15.0*(level-1);
        var stucco=Lit(Blend(Plaster[Pick(h,Plaster.Length)],C(195,192,166),.22),d);
        var signColor=Pick(h,3) switch { 0=>C(190,103,84),1=>C(82,147,145),_=>C(181,151,87) };
        signColor=Lit(signColor,d);
        Shadow(dc,c,x,y,.55,.56,25,11);
        Box(dc,c,x,y,a,b,e,f,1,height,stucco);
        // Broad shopfront, upper storey(s), thick cornice and a setback roof skylight.
        double storefront=14.5;
        Window(dc,c,x,y,false,f,a+.05,.24,2.3,12,d,h+3,true,true);
        Window(dc,c,x,y,false,f,a+.34,.19,2.3,12,d,h+7,true,true);
        Door(dc,c,x,y,false,f,e-.17,.13,d,Lit(C(86,90,85),d));
        Window(dc,c,x,y,true,e,b+.06,.23,2.3,12,d,h+13,true,true);
        Window(dc,c,x,y,true,e,b+.36,.22,2.3,12,d,h+19,true,true);
        FaceRect(dc,c,x,y,false,f,a+.02,e-.02,storefront,storefront+4,signColor);
        FaceRect(dc,c,x,y,true,e,b+.02,f-.02,storefront,storefront+4,Mul(signColor,.87));
        var glyph=IsNight(d)?C(255,231,173):C(244,231,207);
        for(int i=0;i<4;i++) 
        {
            var q=a+.13+i*.115;
            FaceRect(dc,c,x,y,false,f,q,q+.055,storefront+1.0,storefront+2.6,glyph);
        }
        // Striped weather awning under the sign, projecting over pavement.
        double awningEnd=Math.Min(1.035,f+.13);
        var strip=Blend(signColor,C(241,223,174),.62);
        for(int i=0;i<7;i++)
        {
            double l=a+(e-a)*i/7.0,r=a+(e-a)*(i+1)/7.0;
            var col=i%2==0?signColor:strip;
            Poly(dc,col,Mul(col,.78),.28*c.Zoom,
                P(c,x,y,l,f,storefront-.2),P(c,x,y,r,f,storefront-.2),P(c,x,y,r,awningEnd,storefront-2.8),P(c,x,y,l,awningEnd,storefront-2.8));
        }
        Line(dc,P(c,x,y,a,awningEnd,storefront-2.8),P(c,x,y,e,awningEnd,storefront-2.8),Mul(signColor,.70),1.0*c.Zoom);
        for(int i=1;i<level;i++)
        {
            double zz=21+(i-1)*15;
            for(int j=0;j<2;j++)
            {
                Window(dc,c,x,y,false,f,a+.12+j*.29,.16,zz,8,d,h+37+i*13+j);
                Window(dc,c,x,y,true,e,b+.10+j*.26,.15,zz,8,d,h+53+i*17+j);
            }
        }
        var cornice=Lit(C(205,197,172),d);
        Box(dc,c,x,y,a-.03,b-.03,e+.03,f+.03,height-1,height+2,cornice);
        Box(dc,c,x,y,a+.055,b+.045,e-.055,f-.04,height+1.9,height+4,Lit(C(108,124,123),d));
        if(Pick(h,2)==0)
        {
            Box(dc,c,x,y,a+.13,b+.14,a+.35,b+.35,height+4,height+6,Lit(C(113,131,136),d),Lit(C(143,179,187),d));
        }
        else Box(dc,c,x,y,e-.25,b+.08,e-.08,b+.24,height+4,height+8,Lit(C(122,130,125),d));
        if(Pick(h,3)==0)DrawBush(dc,c,x,y,e+.01,.89,h,d);
    }

    private static void DrawOffice(DrawingContext dc,IsoCamera c,int x,int y,Tile t,int h,double d)
    {
        var facade=Lit(OfficeFaces[Pick(h,OfficeFaces.Length)],d);
        int floors=Math.Clamp(2+t.Level,3,6);
        var a=.14;var b=.15;var e=.87;var f=.88;double height=15.5*floors+2;
        Shadow(dc,c,x,y,.55,.59,25,11);
        Box(dc,c,x,y,a-.035,b-.04,e+.035,f+.04,0,4,Lit(C(117,130,135),d));
        Box(dc,c,x,y,a,b,e,f,4,height,facade);
        FacadeFloors(dc,c,x,y,a,b,e,f,height,floors,d,h,true);
        // Concrete vertical mullions and a central glass lobby insert.
        var mullion=Lit(Blend(facade,C(225,226,203),.33),d);
        for(int i=0;i<4;i++)
        {
            double q=a+(e-a)*i/3;
            Line(dc,FacePoint(c,x,y,false,f,q,4),FacePoint(c,x,y,false,f,q,height),mullion,1.0*c.Zoom);
            q=b+(f-b)*i/3;
            Line(dc,FacePoint(c,x,y,true,e,q,4),FacePoint(c,x,y,true,e,q,height),Mul(mullion,.82),1.0*c.Zoom);
        }
        var lobby=Lit(C(48,85,101),d);
        FaceRect(dc,c,x,y,false,f,.39,.61,1.8,14.9,lobby,mullion,.9);
        Line(dc,FacePoint(c,x,y,false,f,.50,2),FacePoint(c,x,y,false,f,.50,14.8),mullion,.8*c.Zoom);
        var parapet=Lit(C(171,183,181),d);
        Box(dc,c,x,y,a-.025,b-.025,e+.025,f+.025,height-1,height+2,parapet,Lit(C(98,118,124),d));
        Box(dc,c,x,y,a+.14,b+.13,e-.14,f-.14,height+2,height+5,Lit(C(99,123,136),d),Lit(C(128,159,165),d));
        var machinery=Lit(C(116,127,126),d);
        Box(dc,c,x,y,a+.13,b+.16,a+.34,b+.35,height+5,height+10,machinery);
        Line(dc,P(c,x,y,a+.16,b+.19,height+10.2),P(c,x,y,a+.31,b+.19,height+10.2),Mul(machinery,.66),.7*c.Zoom);
        if(Pick(h,3)==0)
        {
            var pole=P(c,x,y,e-.22,f-.22,height+5);
            Line(dc,pole,P(c,x,y,e-.22,f-.22,height+17),Lit(C(180,188,171),d),1*c.Zoom);
            Ellipse(dc,P(c,x,y,e-.22,f-.22,height+17),.8*c.Zoom,.8*c.Zoom,C(224,87,68));
        }
        if(Pick(h,2)==0)DrawBush(dc,c,x,y,.18,.96,h,d);
    }

    private static void DrawPark(DrawingContext dc,IsoCamera c,int x,int y,int h,double d)
    {
        DrawTree(dc,c,x,y,.23,.18,15+Pick(h,8),h,d);
        DrawTree(dc,c,x,y,.80,.24,12+Pick(h/8,5),h+9,d);
        if(Pick(h,2)==0)DrawTree(dc,c,x,y,.22,.77,12+Pick(h/19,4),h+19,d);
        else DrawBush(dc,c,x,y,.21,.76,h,d);
        DrawBench(dc,c,x,y,.61,.77,d);
        if(Pick(h,5)==0)StreetLamp(dc,c,x,y,.60,.59,d);
        if(Pick(h,4)==1)
        {
            var flowers=Lit(C(218,145,116),d);
            Ellipse(dc,P(c,x,y,.82,.81,2),2*c.Zoom,1.2*c.Zoom,flowers);
            Ellipse(dc,P(c,x,y,.72,.84,2),2*c.Zoom,1.2*c.Zoom,Lit(C(224,196,112),d));
        }
    }
    private static void DrawPlaza(DrawingContext dc,IsoCamera c,int x,int y,int h,double d)
    {
        if(Pick(h,4)==0)
        {
            // Low masonry rim and a luminous reflective fountain bowl.
            var l=P(c,x,y,.50,.50,0);
            Ellipse(dc,l,12*c.Zoom,6.3*c.Zoom,C(28,45,51,55));
            Ellipse(dc,P(c,x,y,.50,.50,2),11.5*c.Zoom,6*c.Zoom,Lit(C(143,152,146),d),Lit(C(89,112,118),d),.5*c.Zoom);
            Ellipse(dc,P(c,x,y,.50,.50,3),9*c.Zoom,4.7*c.Zoom,Lit(C(66,144,157),d),Lit(C(172,205,193),d),.7*c.Zoom);
            Ellipse(dc,P(c,x,y,.50,.50,3),5.7*c.Zoom,2.7*c.Zoom,Lit(C(91,167,170),d));
            Line(dc,P(c,x,y,.50,.50,3),P(c,x,y,.50,.50,13),C(171,217,224,210),1.0*c.Zoom);
            Ellipse(dc,P(c,x,y,.50,.50,13),1.2*c.Zoom,1.7*c.Zoom,C(214,237,230,200));
        }
        else
        {
            Box(dc,c,x,y,.09,.10,.31,.34,0,3,Lit(C(143,151,135),d),Lit(C(84,108,87),d));
            DrawTree(dc,c,x,y,.20,.22,15+Pick(h,4),h,d);
            DrawBench(dc,c,x,y,.54,.72,d);
            if(Pick(h,3)==0)StreetLamp(dc,c,x,y,.80,.22,d);
        }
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
        var dark=Lit(C(69,108,86),d);var green=Lit(C(104,143,96),d);
        Shadow(dc,c,x,y,u,v,5,2.5);
        Ellipse(dc,P(c,x,y,u-.045,v,3.2),3.7*c.Zoom,3.2*c.Zoom,dark);
        Ellipse(dc,P(c,x,y,u+.045,v,3.0),4.3*c.Zoom,3.3*c.Zoom,green);
        Ellipse(dc,P(c,x,y,u,v-.04,5.2),3.25*c.Zoom,2.8*c.Zoom,Mul(green,1.14));
    }
    private static void DrawTree(DrawingContext dc,IsoCamera c,int x,int y,double u,double v,double h,int salt,double d)
    {
        double z=c.Zoom;
        Shadow(dc,c,x,y,u+.02,v+.02,6.7,3.5);
        var trunk=Lit(C(123,94,67),d);
        Line(dc,P(c,x,y,u,v,1),P(c,x,y,u,v,h*.63),trunk,2.0*z);
        var pal=new[]{ C(65,114,90),C(83,131,102),C(111,145,85),C(84,126,112),C(156,144,88) };
        var green=Lit(pal[Pick(salt,pal.Length)],d);
        double r=5.8+(h-12)*.27;
        // Layered irregular canopy, with warm top-side highlight and shaded base.
        Ellipse(dc,P(c,x,y,u+.07,v+.02,h*.73),r*z,r*.76*z,Mul(green,.76));
        Ellipse(dc,P(c,x,y,u-.045,v+.015,h*.82),r*.82*z,r*.82*z,green);
        Ellipse(dc,P(c,x,y,u+.01,v-.075,h*.99),r*.73*z,r*.72*z,Blend(green,Lit(C(178,184,105),d),.26));
        Ellipse(dc,P(c,x,y,u-.045,v-.015,h*1.07),r*.47*z,r*.42*z,Blend(green,Lit(C(195,196,120),d),.38));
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
            Ellipse(dc,P(c,x,y,u+.04,v-.02,.35),8.4*z,4.2*z,C(255,215,132,18));
            Ellipse(dc,head,3.7*z,3.3*z,C(255,209,113,26));
            Ellipse(dc,head,1.95*z,1.65*z,C(255,229,169,215));
        }
        else Ellipse(dc,head,1.7*z,1.0*z,Lit(C(198,199,164),d),post,.4*z);
    }
}

