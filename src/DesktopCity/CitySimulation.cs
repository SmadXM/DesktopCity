using System;
using System.Collections.Generic;

namespace DesktopCity;

/// <summary>A deterministic, tile-graph simulation for the living city.</summary>
public sealed class CitySimulation
{
    private const int Right = 0, Down = 1, Left = 2, Up = 3;
    private const double VehicleGap = 0.36;
    private const double RhythmInterval = 0.65;
    private const double BoundaryTravel = 0.96;
    private static readonly int[] Dx = [1, 0, -1, 0];
    private static readonly int[] Dy = [0, 1, 0, -1];

    private readonly Random _random;
    private Graph _roads = Graph.Empty;
    private Graph _walkways = Graph.Empty;
    private Mover[] _peopleAndCars = [];
    // Stable read-only view over a reusable list; its count tracks visible agents.
    private readonly List<CityAgent> _visible = new(64);
    private readonly IReadOnlyList<CityAgent> _agents;
    private int _revision = -1;
    private double _hour = 18.5;
    private double _speed = 1.0;
    private bool _realTime;
    private int _population;
    private int _trafficCount, _pedestrianCount;
    private int _carCursor, _walkerCursor;
    private double _rhythmTimer;

    public CitySimulation(CityWorld world)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        _random = new Random(unchecked(World.Seed * 397 ^ 0x4D61726B));
        _agents = _visible.AsReadOnly();
        Rebuild();
    }

    public CityWorld World { get; }
    public IReadOnlyList<CityAgent> Agents => _agents;
    public bool Paused { get; set; }
    public bool RealTime
    {
        get => _realTime;
        set
        {
            _realTime = value;
            if (value) _hour = DateTime.Now.TimeOfDay.TotalHours;
        }
    }

    public double Hour
    {
        get => _hour;
        set
        {
            if (double.IsFinite(value)) _hour = NormalizeHour(value);
        }
    }

    public double Speed
    {
        get => _speed;
        set
        {
            if (double.IsFinite(value)) _speed = Math.Clamp(value, 0.25, 5.0);
        }
    }

    /// <summary>Estimated residents of residential tiles, not a count of individual walkers.</summary>
    public int Population => _population;
    /// <summary>Visible cars, including the cars that are parked along the curb.</summary>
    public int TrafficCount => _trafficCount;
    public int PedestrianCount => _pedestrianCount;

    public void Step(double dt)
    {
        if (World.Revision != _revision) Rebuild();
        if (Paused || !double.IsFinite(dt) || dt <= 0) return;

        // A suspended window or a debugger must not jump vehicles across the map.
        double elapsed = Math.Min(dt, 0.20) * Speed;
        if (RealTime)
            _hour = DateTime.Now.TimeOfDay.TotalHours;
        else
            _hour = NormalizeHour(_hour + elapsed / 90.0);

        int slices = Math.Max(1, (int)Math.Ceiling(elapsed / 0.075));
        double slice = elapsed / slices;
        for (int s = 0; s < slices; s++)
        {
            _rhythmTimer += slice;
            if (_rhythmTimer >= RhythmInterval)
            {
                _rhythmTimer -= RhythmInterval;
                UpdateDailyRhythm();
            }

            for (int i = 0; i < _peopleAndCars.Length; i++)
            {
                ref Mover mover = ref _peopleAndCars[i];
                Advance(ref mover, i, slice);
            }
        }

        RefreshVisible();
    }

    private static double NormalizeHour(double value) => (value % 24.0 + 24.0) % 24.0;

    private static double Ramp(double hour, double from, double to)
    {
        double t = Math.Clamp((hour - from) / (to - from), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private static double Window(double hour, double dawn, double rise, double fall, double dusk) =>
        Ramp(hour, dawn, rise) * (1.0 - Ramp(hour, fall, dusk));

    private double Business => Window(_hour, 5.5, 8.5, 18.0, 22.0);
    private double Leisure => Window(_hour, 9.5, 12.0, 19.5, 22.5);
    private double Commute => Math.Max(Window(_hour, 5.5, 7.5, 8.5, 10.0),
        Window(_hour, 15.0, 16.8, 18.0, 20.5));

    private void UpdateDailyRhythm()
    {
        // Only change one request per interval. A clock-slider jump therefore
        // changes everyone's intentions gradually instead of blinking agents out.
        double circulation = 0.24 + 0.37 * Business + 0.36 * Commute;
        int parkedTarget = Math.Clamp((int)Math.Round(_trafficCount * (1.0 - circulation)),
            0, Math.Max(0, _trafficCount - 2));
        int requested = 0;
        for (int i = 0; i < _trafficCount; i++)
            if (_peopleAndCars[i].ParkRequested) requested++;
        if (requested != parkedTarget && _trafficCount > 0)
        {
            bool park = requested < parkedTarget;
            for (int offset = 0; offset < _trafficCount; offset++)
            {
                int i = (_carCursor + offset) % _trafficCount;
                if (_peopleAndCars[i].ParkRequested == park) continue;
                _peopleAndCars[i].ParkRequested = park;
                _carCursor = (i + 1) % _trafficCount;
                break;
            }
        }

        int walkers = _peopleAndCars.Length - _trafficCount;
        int eligible = 0, leaving = 0;
        for (int i = _trafficCount; i < _peopleAndCars.Length; i++)
        {
            if (_walkways.CanReachExit(_peopleAndCars[i].To)) eligible++;
            if (_peopleAndCars[i].WithdrawRequested) leaving++;
        }
        // Courtyard residents on isolated inner walkways remain in that courtyard.
        double pedestrianFraction = Math.Clamp(0.20 + 0.52 * Business + 0.25 * Leisure + 0.08 * Commute, 0.20, 1.0);
        int withdrawTarget = Math.Min(eligible,
            Math.Clamp((int)Math.Round(walkers * (1.0 - pedestrianFraction)), 0, Math.Max(0, walkers - 4)));
        if (walkers == 0 || leaving == withdrawTarget) return;
        bool withdraw = leaving < withdrawTarget;
        for (int offset = 0; offset < walkers; offset++)
        {
            int relative = (_walkerCursor + offset) % walkers;
            int i = _trafficCount + relative;
            ref Mover mover = ref _peopleAndCars[i];
            if (mover.WithdrawRequested == withdraw ||
                withdraw && !_walkways.CanReachExit(mover.To)) continue;
            mover.WithdrawRequested = withdraw;
            if (withdraw) mover.Dwell = 0;
            _walkerCursor = (relative + 1) % walkers;
            break;
        }
    }

    private void Rebuild()
    {
        _roads = BuildGraph(TileKind.Road);
        _walkways = BuildGraph(null);
        int pop = 0;
        for (int y = 0; y < World.Height; y++)
        for (int x = 0; x < World.Width; x++)
        {
            Tile tile = World.GetTile(x, y);
            if (tile.Kind == TileKind.Home) pop += 7 + Math.Clamp(tile.Level, 1, 4) * 5;
        }

        _population = pop;
        int cars = _roads.Nodes.Length == 0 ? 0 : Math.Clamp(_roads.Nodes.Length / 4, 4, 24);
        int walkers = _walkways.Nodes.Length == 0 ? 0 :
            Math.Min(38, Math.Max(8, Math.Min(_walkways.Nodes.Length / 3, pop / 14 + 12)));

        // Existing valid routes and their parked/exit phases survive city edits.
        Mover[] old = _peopleAndCars;
        var movers = new Mover[cars + walkers];
        int written = 0;
        PreserveAndFill(AgentKind.Car, _roads, cars);
        PreserveAndFill(AgentKind.Pedestrian, _walkways, walkers);
        _peopleAndCars = movers;
        _trafficCount = cars;
        _carCursor = 0;
        _walkerCursor = 0;
        RefreshVisible();
        _revision = World.Revision;

        void PreserveAndFill(AgentKind kind, Graph graph, int count)
        {
            int end = written + count;
            for (int i = 0; i < old.Length && written < end; i++)
            {
                Mover mover = old[i];
                if (mover.Kind != kind || !graph.EdgeExists(mover.From, mover.To)) continue;
                if (mover.BoundaryState != 0 && graph.ExitDirection(mover.To) != mover.BoundaryDirection)
                    continue;
                if (mover.WithdrawRequested && !graph.CanReachExit(mover.To))
                    mover.WithdrawRequested = false;
                movers[written++] = mover;
            }

            while (written < end)
            {
                Mover next = default;
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    next = Spawn(kind, graph);
                    if (kind != AgentKind.Car || SpawnClear(next, movers, written)) break;
                }
                movers[written++] = next;
            }
        }
    }

    private Graph BuildGraph(TileKind? onlyKind)
    {
        int n = World.Width * World.Height;
        bool[] allowed = new bool[n], shop = new bool[n], park = new bool[n];
        int[] exit = new int[n];
        Array.Fill(exit, -1);
        for (int y = 0; y < World.Height; y++)
        for (int x = 0; x < World.Width; x++)
        {
            int id = y * World.Width + x;
            TileKind kind = World.GetTile(x, y).Kind;
            allowed[id] = onlyKind.HasValue
                ? kind == onlyKind.Value
                : kind is TileKind.Road or TileKind.Park or TileKind.Plaza ||
                  kind == TileKind.Grass && NearPublicSpace(x, y);
            if (!onlyKind.HasValue && allowed[id])
            {
                shop[id] = HasNeighbor(x, y, TileKind.Shop, TileKind.Office);
                park[id] = kind is TileKind.Park or TileKind.Plaza;
                // The walkable edge of the city is a real entry/exit. Water,
                // buildings, and isolated non-walkable border tiles are never exits.
                exit[id] = x == 0 ? Left : y == 0 ? Up :
                    x == World.Width - 1 ? Right : y == World.Height - 1 ? Down : -1;
            }
        }

        int[] edges = new int[n * 4];
        Array.Fill(edges, -1);
        var connected = new List<int>(n);
        for (int y = 0; y < World.Height; y++)
        for (int x = 0; x < World.Width; x++)
        {
            int id = y * World.Width + x;
            if (!allowed[id]) continue;
            bool any = false;
            for (int d = 0; d < 4; d++)
            {
                int xx = x + Dx[d], yy = y + Dy[d];
                if (!InBounds(xx, yy)) continue;
                int next = yy * World.Width + xx;
                if (!allowed[next]) continue;
                edges[id * 4 + d] = next;
                any = true;
            }

            if (any) connected.Add(id);
            else exit[id] = -1;
        }

        int[] nodes = connected.ToArray();
        return new Graph(edges, nodes, exit,
            Distances(edges, nodes, i => exit[i] >= 0),
            Distances(edges, nodes, i => shop[i]),
            Distances(edges, nodes, i => park[i]));
    }

    // Multi-source BFS is built only when the city revision changes. All
    // normal-frame route choices are at most four edge inspections.
    private static int[] Distances(int[] edges, int[] nodes, Func<int, bool> source)
    {
        int[] dist = new int[edges.Length / 4];
        Array.Fill(dist, -1);
        var queue = new Queue<int>(nodes.Length);
        foreach (int i in nodes)
        {
            if (!source(i)) continue;
            dist[i] = 0;
            queue.Enqueue(i);
        }
        while (queue.TryDequeue(out int node))
        {
            for (int d = 0; d < 4; d++)
            {
                int next = edges[node * 4 + d];
                if (next < 0 || dist[next] >= 0) continue;
                dist[next] = dist[node] + 1;
                queue.Enqueue(next);
            }
        }
        return dist;
    }

    private bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < World.Width && y < World.Height;

    private bool HasNeighbor(int x, int y, TileKind first, TileKind second)
    {
        for (int d = 0; d < 4; d++)
        {
            int xx = x + Dx[d], yy = y + Dy[d];
            if (!InBounds(xx, yy)) continue;
            TileKind kind = World.GetTile(xx, yy).Kind;
            if (kind == first || kind == second) return true;
        }
        return false;
    }

    private bool NearPublicSpace(int x, int y)
    {
        for (int d = 0; d < 4; d++)
        {
            int xx = x + Dx[d], yy = y + Dy[d];
            if (InBounds(xx, yy) &&
                World.GetTile(xx, yy).Kind is TileKind.Road or TileKind.Park or TileKind.Plaza)
                return true;
        }
        return false;
    }

    private Mover Spawn(AgentKind kind, Graph graph)
    {
        int from = graph.Nodes[_random.Next(graph.Nodes.Length)];
        int dir = ChooseDirection(graph, from, -1, null);
        int to = graph.Neighbor(from, dir);
        bool car = kind == AgentKind.Car;
        return new Mover
        {
            Kind = kind,
            From = from,
            To = to,
            Direction = dir,
            PriorDirection = dir,
            Progress = 0.10 + 0.80 * _random.NextDouble(),
            Lane = car ? 0.165 : 0.29 + _random.NextDouble() * 0.065,
            Pace = car ? 0.82 + _random.NextDouble() * 0.54 : 0.23 + _random.NextDouble() * 0.18,
            Color = _random.Next(8),
            Affinity = _random.NextDouble(),
            BoundaryDirection = -1
        };
    }

    private static bool SpawnClear(Mover proposed, Mover[] existing, int count)
    {
        for (int i = 0; i < count; i++)
        {
            ref Mover other = ref existing[i];
            if (other.Kind == AgentKind.Car && other.From == proposed.From && other.To == proposed.To &&
                other.ParkingMix < 0.999 && Math.Abs(other.Progress - proposed.Progress) < VehicleGap)
                return false;
        }
        return true;
    }

    private void Advance(ref Mover mover, int index, double dt)
    {
        bool car = mover.Kind == AgentKind.Car;
        Graph graph = car ? _roads : _walkways;

        if (car && mover.ParkingMix > 0)
        {
            // Closed road grid: cars really pull sideways to a curb instead of
            // despawning on an interior road. They wait for an opening to merge.
            if (mover.ParkRequested)
                mover.ParkingMix = Math.Min(1.0, mover.ParkingMix + dt * 0.75);
            else if (mover.ParkingMix < 0.999 || CanMerge(index, mover))
                mover.ParkingMix = Math.Max(0.0, mover.ParkingMix - dt * 0.75);
            return;
        }

        if (!car)
        {
            if (mover.BoundaryState != 0)
            {
                AdvanceBoundary(ref mover, dt);
                return;
            }

            if (mover.Dwell > 0)
            {
                mover.Dwell = Math.Max(0.0, mover.Dwell - dt);
                return;
            }
        }

        double paceFactor = car ? 0.88 + 0.12 * (1.0 - Commute) : 0.84 + 0.16 * Business;
        double remaining = mover.Pace * paceFactor * dt;
        for (int hops = 0; hops < 8 && remaining > 1e-8; hops++)
        {
            double segmentRemaining = 1.0 - mover.Progress;
            double distance = Math.Min(remaining, segmentRemaining);
            if (car) distance = Math.Clamp(distance, 0, FreeDistanceOnEdge(index, mover.From, mover.To, mover.Progress));

            mover.Progress = Math.Min(1.0, mover.Progress + distance);
            remaining -= distance;

            if (mover.Progress < 1.0 - 1e-8) return;
            if (car && mover.ParkRequested && CanPark(index, mover))
            {
                mover.ParkingMix = Math.Min(1.0, dt * 0.75);
                return;
            }

            if (!car)
            {
                int exit = graph.ExitDirection(mover.To);
                if (mover.WithdrawRequested && exit >= 0)
                {
                    mover.BoundaryState = 1;
                    mover.BoundaryDirection = exit;
                    mover.BoundaryProgress = 0;
                    return;
                }

                if (!mover.DwellDone)
                {
                    mover.DwellDone = true;
                    if (!mover.WithdrawRequested && TryDwell(ref mover, graph)) return;
                }
            }

            int nextDir = ChooseDirection(graph, mover.To, mover.Direction, mover);
            if (nextDir < 0) return;
            int nextNode = graph.Neighbor(mover.To, nextDir);
            if (car && FreeDistanceOnEdge(index, mover.To, nextNode, 0.0) < 0.08) return;

            mover.From = mover.To;
            mover.To = nextNode;
            mover.PriorDirection = mover.Direction;
            mover.Direction = nextDir;
            mover.Progress = 0;
            mover.DwellDone = false;
        }
    }

    private bool CanPark(int self, Mover mover)
    {
        int d = mover.Direction, node = mover.To;
        if (_roads.Neighbor(node, d) < 0 || _roads.Neighbor(node, (d + 2) % 4) < 0 ||
            _roads.Neighbor(node, (d + 1) % 4) >= 0 || _roads.Neighbor(node, (d + 3) % 4) >= 0)
            return false; // Never park on an intersection or bend.

        int sideX = node % World.Width - Dy[d], sideY = node / World.Width + Dx[d];
        if (!InBounds(sideX, sideY) || World.GetTile(sideX, sideY).Kind == TileKind.Water)
            return false;

        for (int i = 0; i < _trafficCount; i++)
        {
            if (i == self) continue;
            ref Mover other = ref _peopleAndCars[i];
            if (other.To == node && other.Direction == d && other.ParkingMix > 0) return false;
        }
        return true;
    }

    private bool CanMerge(int self, Mover mover)
    {
        for (int i = 0; i < _trafficCount; i++)
        {
            if (i == self) continue;
            ref Mover other = ref _peopleAndCars[i];
            if (other.ParkingMix >= 0.999) continue;
            if (other.From == mover.From && other.To == mover.To && other.Progress > 0.36)
                return false;
            if (other.From == mover.To && other.Direction == mover.Direction && other.Progress < 0.36)
                return false;
        }
        return true;
    }

    private bool TryDwell(ref Mover mover, Graph graph)
    {
        bool park = graph.ParkDistance(mover.To) == 0;
        bool shop = graph.ShopDistance(mover.To) == 0;
        if (!park && !shop) return false;
        double attraction = (park ? Leisure * (0.45 + 0.55 * mover.Affinity) : 0) +
            (shop ? Business * (1.0 - 0.45 * mover.Affinity) : 0);
        if (_random.NextDouble() >= Math.Min(0.38, 0.06 + attraction * 0.20)) return false;
        // A pause at an actual park square or shop frontage, not in a building.
        mover.Dwell = (0.7 + 2.0 * _random.NextDouble()) * (1.0 + attraction * 0.65);
        return true;
    }

    private void AdvanceBoundary(ref Mover mover, double dt)
    {
        // Real path to and across a walkable border, then a later return on
        // the same path. No invisible scheduler constructs actors in buildings.
        double delta = mover.Pace * dt / BoundaryTravel;
        if (mover.WithdrawRequested)
        {
            mover.BoundaryState = 1;
            mover.BoundaryProgress = Math.Min(1.0, mover.BoundaryProgress + delta);
            if (mover.BoundaryProgress >= 1.0) mover.BoundaryState = 2;
        }
        else
        {
            mover.BoundaryState = 3;
            mover.BoundaryProgress = Math.Max(0.0, mover.BoundaryProgress - delta);
            if (mover.BoundaryProgress <= 0)
            {
                mover.BoundaryState = 0;
                mover.DwellDone = true;
            }
        }
    }

    private double FreeDistanceOnEdge(int self, int from, int to, double progress)
    {
        double free = 1.0 - progress;
        for (int i = 0; i < _trafficCount; i++)
        {
            if (i == self) continue;
            ref Mover other = ref _peopleAndCars[i];
            if (other.ParkingMix >= 0.999) continue;
            if (other.From == from && other.To == to && other.Progress > progress)
                free = Math.Min(free, Math.Max(0.0, other.Progress - progress - VehicleGap));
        }

        return Math.Max(0.0, free);
    }

    private int ChooseDirection(Graph graph, int node, int incoming, Mover? context)
    {
        Span<int> choices = stackalloc int[4];
        Span<int> weights = stackalloc int[4];
        int count = 0, total = 0;
        int reversal = incoming < 0 ? -1 : (incoming + 2) % 4;
        bool walking = context is Mover m && m.Kind == AgentKind.Pedestrian;

        if (walking && context!.Value.WithdrawRequested && graph.CanReachExit(node))
        {
            // Choose a monotonically shorter route toward a real border exit.
            // Unlike normal wandering, a turnaround is allowed for this trip.
            int distance = graph.ExitDistance(node);
            for (int d = 0; d < 4; d++)
            {
                int next = graph.Neighbor(node, d);
                if (next >= 0 && graph.ExitDistance(next) == distance - 1) choices[count++] = d;
            }
            if (count > 0) return choices[_random.Next(count)];
        }

        double shop = walking ? Business * (1.0 - 0.45 * context!.Value.Affinity) : 0;
        double park = walking ? Leisure * (0.45 + 0.55 * context!.Value.Affinity) : 0;
        for (int d = 0; d < 4; d++)
        {
            int next = graph.Neighbor(node, d);
            if (d == reversal || next < 0) continue;
            int weight = d == incoming ? 5 : 2;
            if (walking)
            {
                weight += AttractionWeight(graph.ShopDistance(node), graph.ShopDistance(next), shop);
                weight += AttractionWeight(graph.ParkDistance(node), graph.ParkDistance(next), park);
            }
            choices[count] = d;
            weights[count++] = weight;
            total += weight;
        }

        if (count == 0) return reversal >= 0 && graph.Neighbor(node, reversal) >= 0 ? reversal : -1;
        int ticket = _random.Next(total);
        for (int i = 0; i < count; i++)
        {
            ticket -= weights[i];
            if (ticket < 0) return choices[i];
        }
        return choices[count - 1];
    }

    private static int AttractionWeight(int here, int next, double strength)
    {
        if (next < 0) return 0;
        if (next == 0) return (int)Math.Round(4.0 * strength);
        return here > next ? (int)Math.Round(2.5 * strength) : 0;
    }

    private void RefreshVisible()
    {
        _visible.Clear();
        _pedestrianCount = 0;
        foreach (Mover mover in _peopleAndCars)
        {
            if (mover.BoundaryState == 2) continue;
            CityAgent agent = GetVisible(mover);
            // The renderer crops to the map. Count only those actually visible.
            if (agent.X < 0 || agent.X >= World.Width || agent.Y < 0 || agent.Y >= World.Height) continue;
            _visible.Add(agent);
            if (agent.Kind == AgentKind.Pedestrian) _pedestrianCount++;
        }
    }

    private CityAgent GetVisible(Mover mover)
    {
        if (mover.BoundaryState != 0)
        {
            double t = mover.BoundaryProgress;
            int dir = mover.BoundaryDirection, prior = mover.Direction;
            double x = mover.To % World.Width + 0.5 - Dy[prior] * mover.Lane +
                Dx[dir] * BoundaryTravel * t;
            double y = mover.To / World.Width + 0.5 + Dx[prior] * mover.Lane +
                Dy[dir] * BoundaryTravel * t;
            double oldAngle = Heading(prior), outward = Heading(dir);
            double bend = Math.Clamp(t / 0.35, 0.0, 1.0);
            bend = bend * bend * (3 - 2 * bend);
            double angle = LerpAngle(oldAngle, mover.BoundaryState == 3 ? outward + Math.PI : outward, bend);
            return new CityAgent(x, y, angle, mover.Color, mover.Kind);
        }

        double p = mover.Progress;
        // Blend orthogonal sidewalk/lane offsets through the first portion of a
        // new segment. The previous segment ends at the identical world point.
        double turn = Math.Clamp(p / 0.28, 0.0, 1.0);
        turn = turn * turn * (3 - 2 * turn);
        double fx = mover.From % World.Width + 0.5;
        double fy = mover.From / World.Width + 0.5;
        double dx = Dx[mover.Direction], dy = Dy[mover.Direction];
        double park = mover.ParkingMix * mover.ParkingMix * (3.0 - 2.0 * mover.ParkingMix) * 0.22;
        double ox = -Dy[mover.PriorDirection] * mover.Lane * (1 - turn) - dy * (mover.Lane * turn + park);
        double oy = Dx[mover.PriorDirection] * mover.Lane * (1 - turn) + dx * (mover.Lane * turn + park);
        return new CityAgent(fx + dx * p + ox, fy + dy * p + oy,
            LerpAngle(Heading(mover.PriorDirection), Heading(mover.Direction), turn), mover.Color, mover.Kind);
    }

    private static double Heading(int d) => Math.Atan2(Dy[d], Dx[d]);

    private static double LerpAngle(double from, double to, double t)
    {
        double delta = Math.Atan2(Math.Sin(to - from), Math.Cos(to - from));
        return from + delta * t;
    }

    private struct Mover
    {
        public AgentKind Kind;
        public int From, To, Direction, PriorDirection, Color;
        public double Progress, Lane, Pace, Affinity;
        public bool ParkRequested, WithdrawRequested, DwellDone;
        public double ParkingMix, Dwell;
        // 0=within city, 1=leaving, 2=outside, 3=returning.
        public int BoundaryState, BoundaryDirection;
        public double BoundaryProgress;
    }

    private sealed class Graph(int[] edges, int[] nodes, int[] exits,
        int[] exitDistances, int[] shopDistances, int[] parkDistances)
    {
        public static Graph Empty { get; } = new([], [], [], [], [], []);
        public int[] Nodes { get; } = nodes;

        public int Neighbor(int node, int direction)
        {
            if (node < 0 || direction is < 0 or > 3 || node >= edges.Length / 4) return -1;
            return edges[node * 4 + direction];
        }

        public bool EdgeExists(int from, int to)
        {
            if (from < 0 || to < 0) return false;
            for (int d = 0; d < 4; d++)
                if (Neighbor(from, d) == to) return true;
            return false;
        }

        private static int At(int[] values, int n) => n >= 0 && n < values.Length ? values[n] : -1;
        public int ExitDirection(int node) => At(exits, node);
        public int ExitDistance(int node) => At(exitDistances, node);
        public int ShopDistance(int node) => At(shopDistances, node);
        public int ParkDistance(int node) => At(parkDistances, node);
        public bool CanReachExit(int node) => ExitDistance(node) >= 0;
    }
}
