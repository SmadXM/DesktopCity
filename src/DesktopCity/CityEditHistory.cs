using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopCity;

/// <summary>Session-only, bounded editor history; never writes storage.</summary>
public sealed class CityEditHistory
{
    private const int Capacity=48;
    private readonly CityWorld _world;
    private readonly List<Tile[]> _undo=new(Capacity),_redo=new(Capacity);
    private Tile[] _current;
    public CityEditHistory(CityWorld world){_world=world??throw new ArgumentNullException(nameof(world));_current=_world.SnapshotTiles();}
    public bool CanUndo=>_undo.Count>0;
    public bool CanRedo=>_redo.Count>0;
    public bool Capture()
    {
        var next=_world.SnapshotTiles();
        if(_current.AsSpan().SequenceEqual(next))return false;
        Push(_undo,_current);_current=next;_redo.Clear();return true;
    }
    public bool Undo()=>Apply(_undo,_redo);
    public bool Redo()=>Apply(_redo,_undo);
    private bool Apply(List<Tile[]> from,List<Tile[]> to)
    {
        if(from.Count==0)return false;
        Tile[] next=from[^1];
        if(!_world.TryRestoreTiles(next))return false;
        from.RemoveAt(from.Count-1);Push(to,_current);_current=next;return true;
    }
    private static void Push(List<Tile[]> list,Tile[] snapshot){if(list.Count==Capacity)list.RemoveAt(0);list.Add(snapshot);}
}
