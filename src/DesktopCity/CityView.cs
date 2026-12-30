using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopCity;
public sealed class CityView : FrameworkElement
{
    private double _zoom=1, _panX, _panY;
    private Point? _selectedTile;
    private Point? _dragStart;
    private Point _dragPan;
    private DrawingGroup? _ground;
    private DrawingGroup?[]? _objects;
    private (int revision, double light, double ox, double oy, double zoom, double w, double h, string weather) _cacheKey;
    private string _weather="clear";
    private readonly System.Diagnostics.Stopwatch _weatherClock=System.Diagnostics.Stopwatch.StartNew();
    public string Weather { get=>_weather; set { string next=value is "rain" or "snow" ? value : "clear"; if(next==_weather)return; _weather=next;InvalidateVisual(); } }
    public CityWorld World { get; }
    public CitySimulation Simulation { get; }
    public TileKind? BuildMode { get; set; }
    public Point? SelectedTile => _selectedTile;
    public event EventHandler? SelectionChanged;
    public double Zoom { get=>_zoom; set { if (!double.IsFinite(value)) return; _zoom=Math.Clamp(value,0.6,2.0); InvalidateVisual(); } }
    public CityView(CityWorld world, CitySimulation simulation)
    { World=world; Simulation=simulation; Focusable=true; SnapsToDevicePixels=false; ClipToBounds=true; }
    public void ResetCamera() { _panX=_panY=0; Zoom=1; }
    public bool SelectTile(int x,int y)
    {
        if(x<0||y<0||x>=World.Width||y>=World.Height)return false;
        _selectedTile=new Point(x,y);SelectionChanged?.Invoke(this,EventArgs.Empty);InvalidateVisual();return true;
    }
    public void Refresh() => InvalidateVisual();
    private IsoCamera Camera()
    {
        var w=Math.Max(1,ActualWidth); var h=Math.Max(1,ActualHeight);
        var fit=Math.Max(.15,Math.Min((w-52)/((World.Width+World.Height)*32), (h-32)/((World.Width+World.Height)*16+128)));
        var z=fit*Zoom;
        return new IsoCamera(w/2+_panX,h/2-((World.Width+World.Height)*16-112)*z/2+_panY,z);
    }
    private void Rebuild(IsoCamera camera,Rect vp,double hour)
    {
        var ground=new DrawingGroup();
        using(var dc=ground.Open())
        {
            MotionArt.DrawBackdrop(dc,vp,hour,_weather);
            for(var y=0;y<World.Height;y++)
                for(var x=0;x<World.Width;x++) CityArt.DrawGround(dc,World,camera,x,y,hour,_weather);
        }
        if(ground.CanFreeze)ground.Freeze();
        _ground=ground;
        _objects=new DrawingGroup?[World.Width*World.Height];
        for(var y=0;y<World.Height;y++)for(var x=0;x<World.Width;x++)
        {
            var obj=new DrawingGroup();
            using(var dc=obj.Open())CityArt.DrawObjects(dc,World,camera,x,y,hour,false,_weather);
            if(obj.CanFreeze)obj.Freeze();
            _objects[y*World.Width+x]=obj;
        }
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(ActualWidth<2||ActualHeight<2)return;
        var vp=new Rect(0,0,ActualWidth,ActualHeight);
        var camera=Camera();
        var hour=Simulation.Hour;
        if(!double.IsFinite(hour))hour=18.5;
        var lit=Math.Floor(((hour%24+24)%24)*8)/8;
        var key=(World.Revision,lit,camera.OriginX,camera.OriginY,camera.Zoom,vp.Width,vp.Height,_weather);
        if(_ground is null||_cacheKey!=key){Rebuild(camera,vp,lit);_cacheKey=key;}
        dc.DrawDrawing(_ground);
        // Build a small bucket per occupied cell, sorted back-to-front within it.
        var agents=Simulation.Agents;
        var buckets=new Dictionary<int,List<CityAgent>>();
        foreach(var a in agents)
        {
            if(!double.IsFinite(a.X)||!double.IsFinite(a.Y))continue;
            var x=(int)Math.Floor(a.X);var y=(int)Math.Floor(a.Y);
            if(x<0||y<0||x>=World.Width||y>=World.Height)continue;
            var i=y*World.Width+x;
            if(!buckets.TryGetValue(i,out var entries))buckets[i]=entries=new List<CityAgent>(4);
            entries.Add(a);
        }
        for(var d=0;d<World.Width+World.Height-1;d++)
        for(var x=0;x<World.Width;x++)
        {
            var y=d-x;if(y<0||y>=World.Height)continue;
            var i=y*World.Width+x;
            if(_objects?[i] is DrawingGroup obj)dc.DrawDrawing(obj);
            if(buckets.TryGetValue(i,out var list))
            {
                list.Sort(static(a,b)=>(a.X+a.Y).CompareTo(b.X+b.Y));
                foreach(var a in list)MotionArt.DrawAgent(dc,camera,a,hour);
            }
        }
        if(_selectedTile is Point p)
        {
            var g=new StreamGeometry();using(var c=g.Open())
            {c.BeginFigure(camera.Project(p.X,p.Y),true,true);c.LineTo(camera.Project(p.X+1,p.Y),true,false);c.LineTo(camera.Project(p.X+1,p.Y+1),true,false);c.LineTo(camera.Project(p.X,p.Y+1),true,false);}
            g.Freeze();dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(32,151,236,230)),new Pen(new SolidColorBrush(Color.FromRgb(151,236,230)),Math.Max(1,camera.Zoom*1.7)),g);
        }
        MotionArt.DrawAtmosphere(dc,vp,hour);
        MotionArt.DrawWeather(dc,vp,hour,_weather,_weatherClock.Elapsed.TotalSeconds);
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();var p=Camera().Unproject(e.GetPosition(this));var x=(int)Math.Floor(p.X);var y=(int)Math.Floor(p.Y);
        _selectedTile=x>=0&&y>=0&&x<World.Width&&y<World.Height?new Point(x,y):null;
        if(_selectedTile is Point && BuildMode is TileKind type)World.TrySetTile(x,y,type);
        SelectionChanged?.Invoke(this,EventArgs.Empty);InvalidateVisual();e.Handled=true;
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    { Zoom=Zoom*(e.Delta>0?1.12:1/1.12);e.Handled=true; }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    { _dragStart=e.GetPosition(this);_dragPan=new Point(_panX,_panY);CaptureMouse();e.Handled=true; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(_dragStart is Point start&&e.RightButton==MouseButtonState.Pressed)
        { var p=e.GetPosition(this);_panX=Math.Clamp(_dragPan.X+p.X-start.X,-ActualWidth,ActualWidth);_panY=Math.Clamp(_dragPan.Y+p.Y-start.Y,-ActualHeight,ActualHeight);InvalidateVisual(); }
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    { _dragStart=null;ReleaseMouseCapture();e.Handled=true; }
    protected override void OnLostMouseCapture(MouseEventArgs e) { _dragStart=null; }
}
