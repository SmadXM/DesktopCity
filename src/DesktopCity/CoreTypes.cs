using System.Windows;
namespace DesktopCity;
public enum TileKind { Grass, Road, Water, Home, Shop, Office, Park, Plaza }
public readonly record struct Tile(TileKind Kind, int Level = 1, int Variant = 0);
public enum AgentKind { Pedestrian, Car }
public readonly record struct CityAgent(double X, double Y, double Heading, int ColorIndex, AgentKind Kind);
public readonly record struct IsoCamera(double OriginX, double OriginY, double Zoom)
{
    public Point Project(double x, double y, double elevation = 0)
        => new(OriginX + (x-y)*32*Zoom, OriginY + (x+y)*16*Zoom-elevation*Zoom);
    public Point Unproject(Point p)
    {
        var a=(p.X-OriginX)/(32*Zoom); var b=(p.Y-OriginY)/(16*Zoom);
        return new((a+b)/2,(b-a)/2);
    }
}

