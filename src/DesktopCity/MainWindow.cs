using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopCity;

public sealed class MainWindow : Window
{
    private static readonly Brush Back = Ink("#10181F");
    private static readonly Brush Surface = Ink("#18242C");
    private static readonly Brush SurfaceSoft = Ink("#1E2C34");
    private static readonly Brush Line = Ink("#34424A");
    private static readonly Brush MainInk = Ink("#EDF1E8");
    private static readonly Brush Muted = Ink("#A8B6B7");
    private static readonly Brush Accent = Ink("#A0D1BA");
    private static readonly Brush AccentDark = Ink("#315A4F");

    private readonly bool _preview;
    private readonly CityWorld _world;
    private readonly CitySimulation _sim;
    private readonly CityView _view;
    private readonly CityEditHistory _history;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private readonly Dictionary<TileKind, Button> _tools = new();
    private readonly Dictionary<double, Button> _speeds = new();
    private readonly Style _buttonStyle;
    private TextBlock _timeLabel = null!, _weatherLabel = null!, _populationLabel = null!,
        _trafficLabel = null!, _pedestriansLabel = null!, _selectionTitle = null!,
        _selectionDetail = null!, _status = null!, _zoomLabel = null!, _variantLabel = null!;
    private Button _pauseButton = null!, _localTimeButton = null!, _selectButton = null!,
        _upgradeButton = null!, _saveButton = null!, _exportButton = null!,
        _undoButton = null!, _redoButton = null!, _variantPrevious = null!, _variantNext = null!;
    private Slider _hourSlider = null!;
    private bool _syncing, _dirty, _started;
    private int _lastRevision;
    private double _hudElapsed;

    public MainWindow(bool preview = false, bool previewEditor = false)
    {
        _preview = preview;
        Title = "Desktop City · живой квартал";
        Background = Back;
        Foreground = MainInk;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        MinWidth = 940;
        MinHeight = 620;
        Width = Math.Min(1380, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 48));
        Height = Math.Min(850, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 44));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        CitySettings saved;
        try { saved = preview ? new CitySettings() : SettingsStore.Load(); }
        catch { saved = new CitySettings(); }
        _world = new CityWorld(saved.Seed);
        if (saved.Tiles is { Length: > 0 })
            _world.TryRestoreTiles(saved.Tiles);
        _history = new CityEditHistory(_world);
        _sim = new CitySimulation(_world)
        {
            Hour = double.IsFinite(saved.Hour) ? Math.Clamp(saved.Hour, 0, 23.999) : 18.5,
            RealTime = saved.RealTime,
            Paused = saved.Paused,
            Speed = double.IsFinite(saved.Speed) ? Math.Clamp(saved.Speed, 0.25, 5) : 1
        };
        _view = new CityView(_world, _sim)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Zoom = double.IsFinite(saved.Zoom) ? Math.Clamp(saved.Zoom, 0.6, 2) : 1
        };
        _lastRevision = _world.Revision;
        _buttonStyle = MakeButtonStyle();

        var layout = new Grid { Margin = new Thickness(18, 12, 18, 14) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = BuildHeader();
        var body = BuildBody();
        var footer = BuildFooter();
        layout.Children.Add(header);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;

        _view.SelectionChanged += (_, _) =>
        {
            CaptureWorldEdit();
            RefreshSelection();
            _view.Refresh();
        };
        if (preview && previewEditor)
        {
            // Deterministic illustrative edits on the synthetic preview seed only.
            const int x = 4, y = 5;
            if (_world.TryCycleVariant(x, y)) _history.Capture();
            if (_world.TryUpgrade(x, y)) _history.Capture();
            if (_history.CanUndo) _history.Undo(); // both history directions shown
            _lastRevision = _world.Revision;
            _sim.Step(0);
            _view.SelectTile(x, y);
            SetStatus("Предпросмотр редактора · изменение варианта участка");
        }
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            if (_preview || _started) return;
            _started = true;
            _clock.Restart();
            _timer.Start();
            RefreshHud();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _clock.Stop();
            ObserveRevision();
            if (_dirty && !_preview) SaveCity(false);
        };
        PreviewKeyDown += OnKeyDown;
        RefreshHud();
    }

    private FrameworkElement BuildHeader()
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(11),
            Background = AccentDark, BorderBrush = Ink("#49796A"),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 11, 0),
            Child = new TextBlock
            {
                Text = "DC", FontSize = 15, FontWeight = FontWeights.Bold,
                Foreground = Accent, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        brand.Children.Add(logo);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Label("Desktop City", 23, MainInk, FontWeights.SemiBold));
        var sub = Label("ЖИВОЙ КВАРТАЛ    /    РЕДАКТОР КВАРТАЛА", 10, Muted, FontWeights.SemiBold);
        sub.Margin = new Thickness(0, 3, 0, 0);
        names.Children.Add(sub);
        brand.Children.Add(names);
        grid.Children.Add(brand);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var timePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 15, 0) };
        _timeLabel = Label("", 21, MainInk, FontWeights.SemiBold);
        _timeLabel.HorizontalAlignment = HorizontalAlignment.Right;
        timePanel.Children.Add(_timeLabel);
        _weatherLabel = Label("", 11, Accent, FontWeights.SemiBold);
        _weatherLabel.HorizontalAlignment = HorizontalAlignment.Right;
        timePanel.Children.Add(_weatherLabel);
        actions.Children.Add(timePanel);
        _undoButton = ActionButton("↶", () => ChangeHistory(false), "Отменить последнее изменение участка · Ctrl + Z");
        _undoButton.MinWidth = 34;
        _undoButton.Padding = new Thickness(7, 6, 7, 6);
        _undoButton.FontSize = 17;
        _undoButton.Margin = new Thickness(0, 0, 4, 0);
        AutomationProperties.SetName(_undoButton, "Отменить изменение");
        actions.Children.Add(_undoButton);
        _redoButton = ActionButton("↷", () => ChangeHistory(true), "Вернуть отменённое изменение · Ctrl + Y / Ctrl + Shift + Z");
        _redoButton.MinWidth = 34;
        _redoButton.Padding = new Thickness(7, 6, 7, 6);
        _redoButton.FontSize = 17;
        _redoButton.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetName(_redoButton, "Повторить изменение");
        actions.Children.Add(_redoButton);
        _saveButton = ActionButton("Сохранить", () => SaveCity(true), "Ctrl + S · сохраняет город и настройки");
        _saveButton.MinWidth = 104;
        _saveButton.Background = AccentDark;
        _saveButton.BorderBrush = Ink("#528371");
        actions.Children.Add(_saveButton);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);
        return grid;
    }

    private FrameworkElement BuildBody()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(228) });
        var scene = new Grid { ClipToBounds = true, Background = Ink("#1A2A36") };
        scene.Children.Add(_view);
        var chip = new Border
        {
            Padding = new Thickness(11, 8, 11, 8), Background = Ink("#D91D3039"), BorderBrush = Ink("#4D6470"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(14), IsHitTestVisible = false,
            Child = Label("КВАРТАЛ  01", 11, MainInk, FontWeights.SemiBold)
        };
        scene.Children.Add(chip);
        var hint = new Border
        {
            Padding = new Thickness(10, 7, 10, 7), Background = Ink("#B91D3039"),
            CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14),
            IsHitTestVisible = false, Child = Label("Выбери участок на карте  ·  Колесо — масштаб", 11, MainInk)
        };
        scene.Children.Add(hint);
        var viewport = new Border
        {
            Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13), Child = scene, ClipToBounds = true
        };
        grid.Children.Add(viewport);
        var panel = BuildSidebar();
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        return grid;
    }

    private FrameworkElement BuildSidebar()
    {
        var content = new StackPanel();
        var populationCard = new StackPanel();
        populationCard.Children.Add(Label("ГОРОД", 11, Muted, FontWeights.SemiBold));
        _populationLabel = Label("", 26, Accent, FontWeights.SemiBold);
        _populationLabel.Margin = new Thickness(0, 6, 0, 0);
        populationCard.Children.Add(_populationLabel);
        populationCard.Children.Add(Label("жителей", 12, Muted));
        var stats = new Grid { Margin = new Thickness(0, 13, 0, 0) };
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _trafficLabel = Label("", 19, MainInk, FontWeights.SemiBold);
        _pedestriansLabel = Label("", 19, MainInk, FontWeights.SemiBold);
        var traffic = new StackPanel();
        traffic.Children.Add(_trafficLabel);
        traffic.Children.Add(Label("машин", 11, Muted));
        stats.Children.Add(traffic);
        var pedestrians = new StackPanel();
        pedestrians.Children.Add(_pedestriansLabel);
        pedestrians.Children.Add(Label("пешеходов", 11, Muted));
        Grid.SetColumn(pedestrians, 1);
        stats.Children.Add(pedestrians);
        populationCard.Children.Add(stats);
        _exportButton = ActionButton("Экспорт обоев", ExportWallpaper,
            "Создать отдельный пакет текущего города, включая несохранённые изменения, для ручного импорта в Wallpaper Engine");
        _exportButton.Margin = new Thickness(0, 12, 0, 0);
        populationCard.Children.Add(_exportButton);
        content.Children.Add(Card(populationCard, new Thickness(12, 0, 0, 10)));

        var tools = new StackPanel();
        tools.Children.Add(Label("СТРОИТЕЛЬСТВО", 11, Muted, FontWeights.SemiBold));
        _selectButton = ActionButton("Обзор", () => ChooseTool(null), "Выбор участка, без строительства");
        _selectButton.Margin = new Thickness(0, 8, 0, 5);
        tools.Children.Add(_selectButton);
        var toolGrid = new UniformGrid { Columns = 2, Rows = 3 };
        AddTool(toolGrid, TileKind.Home, "Дом");
        AddTool(toolGrid, TileKind.Shop, "Магазин");
        AddTool(toolGrid, TileKind.Office, "Офис");
        AddTool(toolGrid, TileKind.Park, "Парк");
        AddTool(toolGrid, TileKind.Plaza, "Площадь");
        AddTool(toolGrid, TileKind.Grass, "Газон");
        tools.Children.Add(toolGrid);
        var instructions = Label("Выбери тип, затем участок на карте.", 12, Muted);
        instructions.TextWrapping = TextWrapping.Wrap;
        instructions.Margin = new Thickness(0, 6, 0, 0);
        tools.Children.Add(instructions);
        content.Children.Add(Card(tools, new Thickness(12, 0, 0, 10)));

        var inspector = new StackPanel();
        inspector.Children.Add(Label("УЧАСТОК", 11, Muted, FontWeights.SemiBold));
        _selectionTitle = Label("Не выбран", 17, MainInk, FontWeights.SemiBold);
        _selectionTitle.Margin = new Thickness(0, 8, 0, 2);
        inspector.Children.Add(_selectionTitle);
        _selectionDetail = Label("Нажми на участок", 12, Muted);
        _selectionDetail.TextWrapping = TextWrapping.Wrap;
        inspector.Children.Add(_selectionDetail);
        _upgradeButton = ActionButton("Улучшить здание", Upgrade, "Увеличить уровень здания (до 4)");
        _upgradeButton.Margin = new Thickness(0, 11, 0, 0);
        inspector.Children.Add(_upgradeButton);
        var variants = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        variants.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        variants.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        variants.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _variantPrevious = ActionButton("‹", () => CycleVariant(-1), "Предыдущий вариант оформления");
        _variantPrevious.MinWidth = 32;
        _variantPrevious.Padding = new Thickness(6, 5, 6, 5);
        _variantPrevious.FontSize = 17;
        AutomationProperties.SetName(_variantPrevious, "Предыдущий вариант оформления");
        variants.Children.Add(_variantPrevious);
        _variantLabel = Label("Вариант —", 12, MainInk, FontWeights.SemiBold);
        _variantLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _variantLabel.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_variantLabel, 1);
        variants.Children.Add(_variantLabel);
        _variantNext = ActionButton("›", () => CycleVariant(1), "Следующий вариант оформления");
        _variantNext.MinWidth = 32;
        _variantNext.Padding = new Thickness(6, 5, 6, 5);
        _variantNext.FontSize = 17;
        AutomationProperties.SetName(_variantNext, "Следующий вариант оформления");
        Grid.SetColumn(_variantNext, 2);
        variants.Children.Add(_variantNext);
        inspector.Children.Add(variants);
        content.Children.Add(Card(inspector, new Thickness(12, 0, 0, 0)));

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content, PanningMode = PanningMode.VerticalOnly
        };
        return scroll;
    }

    private FrameworkElement BuildFooter()
    {
        var outer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var controls = new Grid();
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var player = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _pauseButton = ActionButton("Пауза", TogglePause, "Остановить или запустить город · Пробел");
        _pauseButton.MinWidth = 68;
        _pauseButton.Margin = new Thickness(0, 0, 8, 0);
        player.Children.Add(_pauseButton);
        foreach (var s in new[] { 1d, 2d, 4d })
        {
            var speed = s;
            var button = ActionButton($"{speed:0}×", () =>
            {
                _sim.Speed = speed;
                MarkChanged("Скорость изменена");
            }, "Скорость симуляции");
            button.MinWidth = 38;
            button.Padding = new Thickness(9, 6, 9, 6);
            button.Margin = new Thickness(0, 0, 4, 0);
            _speeds[speed] = button;
            player.Children.Add(button);
        }
        controls.Children.Add(player);

        var clock = new Grid { Margin = new Thickness(13, 0, 13, 0), VerticalAlignment = VerticalAlignment.Center };
        clock.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        clock.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clock.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        clock.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _localTimeButton = ActionButton("Местное", () =>
        {
            _sim.RealTime = !_sim.RealTime;
            MarkChanged(_sim.RealTime ? "Время синхронизируется с компьютером" : "Ручной режим времени");
        }, "Переключить реальное локальное время");
        _localTimeButton.Margin = new Thickness(0, 0, 9, 0);
        clock.Children.Add(_localTimeButton);
        _hourSlider = new Slider
        {
            Minimum = 0, Maximum = 23.99, Value = _sim.Hour,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0), AutoToolTipPlacement = AutoToolTipPlacement.TopLeft,
            AutoToolTipPrecision = 1, SmallChange = 0.25, LargeChange = 2,
            ToolTip = "Время суток"
        };
        _hourSlider.ValueChanged += (_, e) =>
        {
            if (_syncing || _sim.RealTime) return;
            _sim.Hour = e.NewValue;
            MarkChanged("Время суток изменено");
        };
        Grid.SetColumn(_hourSlider, 1);
        clock.Children.Add(_hourSlider);
        var day = ActionButton("День", () => SetHour(13), "Показать дневной город");
        day.Margin = new Thickness(0, 0, 4, 0);
        day.Padding = new Thickness(8, 6, 8, 6);
        Grid.SetColumn(day, 2);
        clock.Children.Add(day);
        var night = ActionButton("Ночь", () => SetHour(22), "Показать ночной город");
        night.Padding = new Thickness(8, 6, 8, 6);
        Grid.SetColumn(night, 3);
        clock.Children.Add(night);
        Grid.SetColumn(clock, 1);
        controls.Children.Add(clock);

        var camera = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var minus = ActionButton("−", () => SetZoom(_view.Zoom / 1.15), "Уменьшить масштаб");
        minus.MinWidth = 34;
        minus.Padding = new Thickness(8, 6, 8, 6);
        camera.Children.Add(minus);
        _zoomLabel = Label("", 12, MainInk, FontWeights.SemiBold);
        _zoomLabel.MinWidth = 49;
        _zoomLabel.TextAlignment = TextAlignment.Center;
        _zoomLabel.VerticalAlignment = VerticalAlignment.Center;
        camera.Children.Add(_zoomLabel);
        var plus = ActionButton("+", () => SetZoom(_view.Zoom * 1.15), "Увеличить масштаб");
        plus.MinWidth = 34;
        plus.Padding = new Thickness(8, 6, 8, 6);
        plus.Margin = new Thickness(0, 0, 5, 0);
        camera.Children.Add(plus);
        var reset = ActionButton("К центру", () =>
        {
            _view.ResetCamera();
            MarkChanged("Камера возвращена к центру");
        }, "Вернуть камеру к центру карты");
        camera.Children.Add(reset);
        Grid.SetColumn(camera, 2);
        controls.Children.Add(camera);
        outer.Children.Add(Card(controls, new Thickness(0)));
        _status = Label("Город готов", 11, Muted);
        _status.Margin = new Thickness(2, 7, 2, 0);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        outer.Children.Add(_status);
        return outer;
    }

    private void AddTool(Panel panel, TileKind kind, string label)
    {
        var button = ActionButton(label, () => ChooseTool(kind), $"Построить: {label.ToLowerInvariant()}");
        button.Margin = new Thickness(2);
        button.Padding = new Thickness(7, 6, 7, 6);
        _tools.Add(kind, button);
        panel.Children.Add(button);
    }

    private void ChooseTool(TileKind? kind)
    {
        _view.BuildMode = kind;
        SetStatus(kind.HasValue ? $"{KindName(kind.Value)}: нажми на участок" : "Режим обзора");
        RefreshTools();
        _view.Refresh();
    }

    private void Upgrade()
    {
        if (!TrySelected(out int x, out int y)) return;
        if (_world.TryUpgrade(x, y))
        {
            CaptureWorldEdit();
            SetStatus($"{KindName(_world.GetTile(x, y).Kind)} улучшен до уровня {_world.GetTile(x, y).Level}");
        }
        else SetStatus("Этот участок нельзя улучшить");
        RefreshSelection();
        _view.Refresh();
    }

    private void CycleVariant(int delta)
    {
        if (!TrySelected(out int x, out int y) || !_world.TryCycleVariant(x, y, delta)) return;
        CaptureWorldEdit();
        SetStatus($"{KindName(_world.GetTile(x, y).Kind)} · вариант {_world.GetTile(x, y).Variant + 1} из 8");
    }

    private void CaptureWorldEdit()
    {
        if (_world.Revision == _lastRevision) return;
        _history.Capture();
        ObserveRevision();
        _sim.Step(0);
        RefreshHud();
        _view.Refresh();
    }

    private void ChangeHistory(bool redo)
    {
        if (!(redo ? _history.Redo() : _history.Undo())) return;
        // A restore is a world revision, but must never become another edit.
        ObserveRevision();
        _sim.Step(0);
        SetStatus(redo ? "Изменение возвращено" : "Изменение отменено");
        RefreshHud();
        _view.Refresh();
    }

    private void TogglePause()
    {
        _sim.Paused = !_sim.Paused;
        MarkChanged(_sim.Paused ? "Город на паузе" : "Город ожил");
    }

    private void SetHour(double value)
    {
        _sim.RealTime = false;
        _sim.Hour = value;
        MarkChanged(value < 18 ? "Дневное освещение" : "Ночной город");
    }

    private void SetZoom(double value)
    {
        _view.Zoom = Math.Clamp(value, 0.6, 2);
        MarkChanged("Масштаб изменён");
    }

    private void MarkChanged(string message)
    {
        _dirty = true;
        SetStatus(message);
        RefreshHud();
        _view.Refresh();
    }

    private void ObserveRevision()
    {
        if (_world.Revision == _lastRevision) return;
        _lastRevision = _world.Revision;
        _dirty = true;
        SetStatus("Город изменён");
    }

    private void Tick()
    {
        double elapsed = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        _sim.Step(elapsed > 0 && double.IsFinite(elapsed) ? Math.Min(elapsed, 0.12) : 0);
        ObserveRevision();
        _view.Refresh();
        _hudElapsed += Math.Min(elapsed, 0.25);
        if (_hudElapsed >= 0.25)
        {
            _hudElapsed = 0;
            RefreshHud();
        }
    }

    private bool TrySelected(out int x, out int y)
    {
        x = y = -1;
        if (_view.SelectedTile is not Point p || !double.IsFinite(p.X) || !double.IsFinite(p.Y)) return false;
        x = (int)Math.Floor(p.X);
        y = (int)Math.Floor(p.Y);
        return x >= 0 && x < _world.Width && y >= 0 && y < _world.Height;
    }

    private void RefreshHud()
    {
        _syncing = true;
        try
        {
            double hour = double.IsFinite(_sim.Hour) ? ((_sim.Hour % 24 + 24) % 24) : 0;
            int minutes = Math.Clamp((int)(hour * 60), 0, 1439);
            _timeLabel.Text = $"{minutes / 60:00}:{minutes % 60:00}";
            _weatherLabel.Text = $"{DayPhase(hour)}  ·  {(_sim.RealTime ? "местное время" : "время города")}";
            _populationLabel.Text = _sim.Population.ToString("N0");
            _trafficLabel.Text = _sim.TrafficCount.ToString();
            _pedestriansLabel.Text = _sim.PedestrianCount.ToString();
            _pauseButton.Content = _sim.Paused ? "Пуск" : "Пауза";
            SetActive(_pauseButton, _sim.Paused);
            _localTimeButton.Content = _sim.RealTime ? "Местное ✓" : "Местное";
            SetActive(_localTimeButton, _sim.RealTime);
            _hourSlider.IsEnabled = !_sim.RealTime;
            if (!_hourSlider.IsMouseCaptureWithin)
                _hourSlider.Value = Math.Clamp(hour, _hourSlider.Minimum, _hourSlider.Maximum);
            foreach (var pair in _speeds)
                SetActive(pair.Value, Math.Abs(pair.Key - _sim.Speed) < 0.001);
            _zoomLabel.Text = $"{_view.Zoom * 100:0}%";
            RefreshTools();
            RefreshSelection();
            _undoButton.IsEnabled = _history.CanUndo;
            _redoButton.IsEnabled = _history.CanRedo;
        }
        finally { _syncing = false; }
    }

    private void RefreshTools()
    {
        SetActive(_selectButton, !_view.BuildMode.HasValue);
        foreach (var pair in _tools)
            SetActive(pair.Value, _view.BuildMode == pair.Key);
    }

    private void RefreshSelection()
    {
        if (!TrySelected(out int x, out int y))
        {
            _selectionTitle.Text = "Не выбран";
            _selectionDetail.Text = "Нажми на участок";
            _upgradeButton.IsEnabled = false;
            _variantPrevious.IsEnabled = _variantNext.IsEnabled = false;
            _variantLabel.Text = "Вариант —";
            return;
        }
        var tile = _world.GetTile(x, y);
        bool building = tile.Kind is TileKind.Home or TileKind.Shop or TileKind.Office;
        _selectionTitle.Text = KindName(tile.Kind);
        _selectionDetail.Text = $"Участок {x + 1} · {y + 1}" +
            (building ? $"\nУровень {tile.Level} из 4" : "");
        _upgradeButton.IsEnabled = building && tile.Level < 4;
        bool canCycle = _world.CanCycleVariant(x, y);
        _variantPrevious.IsEnabled = _variantNext.IsEnabled = canCycle;
        _variantLabel.Text = canCycle ? $"Вариант {tile.Variant + 1}/8" : "Вариант —";
    }

    private void ExportWallpaper()
    {
        if (_preview || !IsLoaded || !_exportButton.IsEnabled) return;
        _exportButton.IsEnabled = false;
        try
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Куда экспортировать текущий город (включая несохранённые изменения)?",
                Multiselect = false
            };
            // Only a deliberate user action and an existing selected parent directory
            // may create a new pack. Export the live world, not a loaded save.
            if (dialog.ShowDialog(this) != true) return;
            _exportButton.Content = "Экспорт…";
            string path = WallpaperExporter.ExportPack(_world, dialog.FolderName);
            SetStatus($"Обои экспортированы: {path}");
            const string importHint = "В Wallpaper Engine открой Редактор обоев → Создать обои и выбери index.html из этой папки. Применить можно вручную после предпросмотра.";
            _status.ToolTip = path + "\n" + importHint;
            MessageBox.Show(this, "Пакет текущего города создан:\n" + path + "\n\n" + importHint +
                "\n\nНикакие системные обои не изменены.", "Экспорт обоев", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetStatus("Не удалось экспортировать обои");
            _status.ToolTip = null;
            MessageBox.Show(this, "Экспорт не завершён.\n\n" + ex.Message,
                "Экспорт обоев", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _exportButton.Content = "Экспорт обоев";
            _exportButton.IsEnabled = true;
        }
    }

    private void SaveCity(bool showStatus)
    {
        if (_preview) return;
        try
        {
            var settings = new CitySettings
            {
                Seed = _world.Seed,
                Hour = (_sim.Hour % 24 + 24) % 24,
                RealTime = _sim.RealTime,
                Paused = _sim.Paused,
                Speed = _sim.Speed,
                Zoom = _view.Zoom,
                Tiles = _world.SnapshotTiles()
            };
            bool saved = SettingsStore.Save(settings);
            if (saved) _dirty = false;
            if (showStatus) SetStatus(saved ? "Город сохранён на этом компьютере" : "Не удалось сохранить город");
        }
        catch
        {
            if (showStatus) SetStatus("Не удалось сохранить город");
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SaveCity(true);
            e.Handled = true;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 &&
            (e.Key == Key.Z || e.Key == Key.Y))
        {
            ChangeHistory(e.Key == Key.Y || (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ChooseTool(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Space && Keyboard.FocusedElement is not Button
            && Keyboard.FocusedElement is not Slider && Keyboard.FocusedElement is not Thumb)
        {
            TogglePause();
            e.Handled = true;
        }
    }

    private void SetStatus(string text) => _status.Text = text;
    private static string KindName(TileKind kind) => kind switch
    {
        TileKind.Grass => "Газон", TileKind.Road => "Дорога", TileKind.Water => "Вода",
        TileKind.Home => "Дом", TileKind.Shop => "Магазин", TileKind.Office => "Офис",
        TileKind.Park => "Парк", TileKind.Plaza => "Площадь", _ => "Участок"
    };
    private static string DayPhase(double hour) => hour < 5 ? "ночь" : hour < 8 ? "рассвет"
        : hour < 17 ? "день" : hour < 20 ? "вечер" : "ночь";

    private Button ActionButton(string caption, Action action, string? tooltip = null)
    {
        var button = new Button
        {
            Content = caption, Style = _buttonStyle, ToolTip = tooltip,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static Border Card(UIElement content, Thickness margin) => new()
    {
        Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(11), Margin = margin,
        Padding = new Thickness(13), Child = content
    };

    private static TextBlock Label(string text, double size, Brush brush, FontWeight? weight = null)
        => new()
        {
            Text = text, FontSize = size, Foreground = brush,
            FontWeight = weight ?? FontWeights.Normal
        };

    private static void SetActive(Button button, bool active)
    {
        var bg = active ? AccentDark : SurfaceSoft;
        var fg = active ? Accent : MainInk;
        if (!ReferenceEquals(button.Background, bg)) button.Background = bg;
        if (!ReferenceEquals(button.Foreground, fg)) button.Foreground = fg;
    }

    private static Style MakeButtonStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, SurfaceSoft));
        style.Setters.Add(new Setter(Control.ForegroundProperty, MainInk));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Line));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(11, 7, 11, 7)));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32.0));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Frame");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        border.AppendChild(presenter);
        template.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Frame"));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.73, "Frame"));
        template.Triggers.Add(pressed);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.38, "Frame"));
        template.Triggers.Add(disabled);
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static Brush Ink(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)!);
        brush.Freeze();
        return brush;
    }
}
