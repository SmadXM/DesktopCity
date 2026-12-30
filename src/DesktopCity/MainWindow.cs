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
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopCity;

public sealed class MainWindow : Window
{
    private static readonly ImageSource BrandIcon = BitmapFrame.Create(
        new Uri("pack://application:,,,/DesktopCity;component/Assets/DesktopCity-icon.png", UriKind.Absolute),
        BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    private static readonly Brush Back = Ink("#E9E4D7");
    private static readonly Brush Surface = Ink("#F7F1E4");
    private static readonly Brush SurfaceSoft = Ink("#EEE8D9");
    private static readonly Brush Line = Ink("#CFC8B7");
    private static readonly Brush MainInk = Ink("#303D37");
    private static readonly Brush Muted = Ink("#6D786D");
    private static readonly Brush Accent = Ink("#F9F4DF");
    private static readonly Brush AccentDark = Ink("#426B56");

    private static readonly string[] HomeNames = { "Таунхаус", "Вилла с портиком", "Дом с мансардой", "Дом с террасой",
        "Узкий коттедж", "Дом с эркером", "Апартаменты", "Дуплекс" };
    private static readonly string[] ShopNames = { "Бистро", "Торговый киоск", "Крытый рынок", "Бутик",
        "Старая лавка", "Угловая пекарня", "Ресторан с террасой", "Торговый павильон" };
    private static readonly string[] OfficeNames = { "Кирпичный корпус", "Стеклянная башня", "Ступенчатый офис", "Ленточное остекление",
        "Башня с пристройкой", "Часовая башня", "Офис с атриумом", "Два корпуса" };

    private readonly bool _preview;
    private readonly string _profileId, _cityName;
    private Grid _root=null!, _workspace=null!;
    private Border? _profilesOverlay;
    private Border? _exportOverlay;
    private string _wallpaperFraming = "center";
    private double _wallpaperZoom = 1;
    private int _wallpaperDensity = 100;
    private bool _exportInProgress;
    private TextBlock? _profileNotice;
    private TextBox? _newCityName;
    private string _chosenLayout="riverside";
    private readonly Dictionary<string,Button> _layoutButtons=new(StringComparer.Ordinal);
    private bool _switching;
    private static readonly (string Id,string Title,string Description)[] Districts =
    {
        ("riverside","Речной квартал","Набережная · тихие жилые улицы"),
        ("garden","Садовый город","Зелёные кварталы · открытые дворы"),
        ("harbor","Гавань","Портовая архитектура · берег")
    };
    private readonly CityWorld _world;
    private readonly CitySimulation _sim;
    private readonly CityView _view;
    private readonly CityEditHistory _history;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private readonly Dictionary<TileKind, Button> _tools = new();
    private readonly Dictionary<double, Button> _speeds = new();
    private readonly Dictionary<string,Button> _weatherModes=new(StringComparer.Ordinal);
    private readonly Style _buttonStyle;
    private TextBlock _timeLabel = null!, _weatherLabel = null!, _populationLabel = null!,
        _trafficLabel = null!, _pedestriansLabel = null!, _selectionTitle = null!,
        _selectionDetail = null!, _status = null!, _zoomLabel = null!, _variantLabel = null!;
    private Button _pauseButton = null!, _localTimeButton = null!, _selectButton = null!,
        _upgradeButton = null!, _saveButton = null!, _exportButton = null!,
        _undoButton = null!, _redoButton = null!, _variantPrevious = null!, _variantNext = null!;
    private Slider _hourSlider = null!;
    private Border _selectionPreview = null!;
    private Image _selectionImage = null!;
    private TextBlock _styleName = null!;
    private (int X, int Y, int Revision, int Light, string Weather)? _thumbnailKey;
    private bool _syncing, _dirty, _started;
    private int _lastRevision;
    private double _hudElapsed;

    public MainWindow(bool preview = false, bool previewEditor = false, string? previewLayout=null,
        bool previewProfiles=false, string profileId="legacy", CitySettings? initialSettings=null, string? previewWeather=null, bool previewExport=false)
    {
        _preview = preview;
        _profileId = preview ? "legacy" : profileId;
        Title = "Desktop City · живой квартал";
        Icon = BrandIcon;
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
        if(preview) saved = new CitySettings{ Layout=Districts.Any(x=>x.Id==previewLayout)?previewLayout!:"riverside" };
        else if(initialSettings is not null) saved=initialSettings;
        else if(_profileId=="legacy") saved=SettingsStore.Load();
        else if(!SettingsStore.TryLoadProfile(_profileId,out saved)) throw new InvalidOperationException("Не удалось открыть выбранный город");
        _cityName=saved.Name;
        Title = $"Desktop City · {_cityName}";
        _world = new CityWorld(saved.Seed,saved.Layout);
        if (saved.Tiles is { Length: > 0 } && !_world.TryRestoreTiles(saved.Tiles))
            throw new InvalidOperationException("Сохранённая карта не соответствует планировке города");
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
            Zoom = double.IsFinite(saved.Zoom) ? Math.Clamp(saved.Zoom, 0.6, 2) : 1,
            Weather = NormalizeWeather(preview?previewWeather:saved.Weather)
        };
        _lastRevision = _world.Revision;
        _buttonStyle = MakeButtonStyle();

        var layout = new Grid { Background = Back };
        _workspace=layout;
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
        _root=new Grid{Background=Back};
        _root.Children.Add(new Border { Background = Back, Padding = new Thickness(19, 12, 19, 9), Child = layout });
        Content=_root;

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
            if (_dirty && !_preview && !_switching) SaveCity(false);
        };
        PreviewKeyDown += OnKeyDown;
        RefreshHud();
        if(preview && previewExport) ShowExportOptions();
        else if(preview && previewProfiles) ShowProfiles();
    }

    private FrameworkElement BuildHeader()
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 11) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = new Border
        {
            Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0),
            Child = new Image { Source = BrandIcon, Stretch = Stretch.Uniform }
        };
        brand.Children.Add(logo);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Label("Desktop City", 27, MainInk, FontWeights.Medium);
        title.FontFamily = new FontFamily("Georgia");
        names.Children.Add(title);
        var cityButton=ActionButton("",ShowProfiles,"Открыть список городов / создать новый");
        var caption=Label($"{_cityName}  ·  МОИ ГОРОДА ▾",11,MainInk,FontWeights.SemiBold);
        caption.MaxWidth=245;caption.TextTrimming=TextTrimming.CharacterEllipsis;
        cityButton.Content=caption;cityButton.Padding=new Thickness(3,2,6,2);cityButton.MinHeight=20;
        cityButton.HorizontalAlignment=HorizontalAlignment.Left;cityButton.Margin=new Thickness(0,0,0,0);
        AutomationProperties.SetName(cityButton,"Мои города");names.Children.Add(cityButton);
        brand.Children.Add(names);
        grid.Children.Add(brand);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var timePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 19, 0) };
        _timeLabel = Label("", 23, MainInk, FontWeights.Medium);
        _timeLabel.FontFamily = new FontFamily("Georgia");
        _timeLabel.HorizontalAlignment = HorizontalAlignment.Right;
        timePanel.Children.Add(_timeLabel);
        _weatherLabel = Label("", 11, Muted);
        _weatherLabel.HorizontalAlignment = HorizontalAlignment.Right;
        timePanel.Children.Add(_weatherLabel);
        actions.Children.Add(timePanel);
        _undoButton = ActionButton("↶", () => ChangeHistory(false), "Отменить последнее изменение участка · Ctrl + Z");
        _undoButton.MinWidth = 34;
        _undoButton.FontSize = 19;
        _undoButton.Margin = new Thickness(0, 0, 3, 0);
        AutomationProperties.SetName(_undoButton, "Отменить изменение");
        actions.Children.Add(_undoButton);
        _redoButton = ActionButton("↷", () => ChangeHistory(true), "Вернуть отменённое изменение · Ctrl + Y / Ctrl + Shift + Z");
        _redoButton.MinWidth = 34;
        _redoButton.FontSize = 19;
        _redoButton.Margin = new Thickness(0, 0, 12, 0);
        AutomationProperties.SetName(_redoButton, "Повторить изменение");
        actions.Children.Add(_redoButton);
        _exportButton = ActionButton("Экспорт обоев", ExportWallpaper,
            "Создать пакет текущего города, включая несохранённые изменения, для ручного импорта в Wallpaper Engine");
        _exportButton.Margin = new Thickness(0, 0, 6, 0);
        actions.Children.Add(_exportButton);
        _saveButton = ActionButton("Сохранить", () => SaveCity(true), "Ctrl + S · сохраняет город и настройки");
        _saveButton.MinWidth = 100;
        _saveButton.Background = AccentDark;
        _saveButton.Foreground = Accent;
        _saveButton.BorderBrush = AccentDark;
        actions.Children.Add(_saveButton);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);
        return grid;
    }
    private FrameworkElement BuildBody()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(245) });
        var scene = new Grid { ClipToBounds = true, Background = Ink("#1A2A36") };
        scene.Children.Add(_view);
        var chip = new Border
        {
            Padding = new Thickness(13, 9, 13, 9), Background = Ink("#EFF7F1E4"), BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(14), IsHitTestVisible = false,
            Child = Label("ПЛАН  /  КВАРТАЛ 01", 11, MainInk, FontWeights.SemiBold)
        };
        scene.Children.Add(chip);
        var hint = new Border
        {
            Padding = new Thickness(10, 7, 10, 7), Background = Ink("#EAF7F1E4"),
            CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14),
            IsHitTestVisible = false, Child = Label("Выбери участок на карте  ·  Колесо — масштаб", 11, MainInk)
        };
        scene.Children.Add(hint);
        var viewport = new Border
        {
            Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3), Child = scene, ClipToBounds = true
        };
        grid.Children.Add(viewport);
        var panel = BuildSidebar();
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        return grid;
    }

    private FrameworkElement BuildSidebar()
    {
        var content = new StackPanel { Margin = new Thickness(13, 0, 0, 0) };
        var populationCard = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
        populationCard.Children.Add(Label("СЕЙЧАС В ГОРОДЕ", 10, Muted, FontWeights.SemiBold));
        var populationRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
        _populationLabel = Label("", 31, MainInk, FontWeights.Medium);
        _populationLabel.FontFamily = new FontFamily("Georgia");
        populationRow.Children.Add(_populationLabel);
        var inhabitants = Label("жителей", 12, Muted);
        inhabitants.Margin = new Thickness(7, 0, 0, 5);
        inhabitants.VerticalAlignment = VerticalAlignment.Bottom;
        populationRow.Children.Add(inhabitants);
        populationCard.Children.Add(populationRow);
        var stats = new Grid { Margin = new Thickness(0, 11, 0, 0) };
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _trafficLabel = Label("", 18, MainInk, FontWeights.Medium);
        _pedestriansLabel = Label("", 18, MainInk, FontWeights.Medium);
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
        content.Children.Add(populationCard);
        content.Children.Add(Rule());

        var tools = new StackPanel { Margin = new Thickness(12, 12, 12, 12) };
        var toolsTitle = Label("Строительство", 21, MainInk, FontWeights.Medium);
        toolsTitle.FontFamily = new FontFamily("Georgia");
        tools.Children.Add(toolsTitle);
        _selectButton = ActionButton("Обзор карты", () => ChooseTool(null), "Выбор участка, без строительства");
        _selectButton.Margin = new Thickness(0, 9, 0, 7);
        tools.Children.Add(_selectButton);
        var toolGrid = new UniformGrid { Columns = 2, Rows = 3 };
        AddTool(toolGrid, TileKind.Home, "Дом");
        AddTool(toolGrid, TileKind.Shop, "Магазин");
        AddTool(toolGrid, TileKind.Office, "Офис");
        AddTool(toolGrid, TileKind.Park, "Парк");
        AddTool(toolGrid, TileKind.Plaza, "Площадь");
        AddTool(toolGrid, TileKind.Grass, "Газон");
        tools.Children.Add(toolGrid);
        var instructions = Label("Выбери тип, затем участок на карте.", 11, Muted);
        instructions.TextWrapping = TextWrapping.Wrap;
        instructions.Margin = new Thickness(0, 6, 0, 0);
        tools.Children.Add(instructions);
        content.Children.Add(tools);
        content.Children.Add(Rule());
        var inspector = new StackPanel { Margin = new Thickness(12, 12, 12, 12) };
        inspector.Children.Add(Label("УЧАСТОК", 11, Muted, FontWeights.SemiBold));
        var specimen = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        specimen.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        specimen.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _selectionImage = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch, IsHitTestVisible = false };
        _selectionPreview = new Border
        {
            Width = 91, Height = 108, Background = Ink("#EAE6D8"), BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), Padding = new Thickness(5),
            Margin = new Thickness(0, 0, 9, 0), Child = _selectionImage,
            ClipToBounds = true, Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(_selectionPreview, "Предпросмотр выбранного участка");
        specimen.Children.Add(_selectionPreview);
        var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _selectionTitle = Label("Не выбран", 17, MainInk, FontWeights.SemiBold);
        _selectionTitle.TextWrapping = TextWrapping.Wrap;
        _selectionTitle.Margin = new Thickness(0, 1, 0, 3);
        description.Children.Add(_selectionTitle);
        _selectionDetail = Label("Нажми на участок", 11, Muted);
        _selectionDetail.TextWrapping = TextWrapping.Wrap;
        description.Children.Add(_selectionDetail);
        _styleName = Label("", 11, MainInk, FontWeights.Medium);
        _styleName.TextWrapping = TextWrapping.Wrap;
        _styleName.Margin = new Thickness(0, 7, 0, 0);
        _styleName.Visibility = Visibility.Collapsed;
        description.Children.Add(_styleName);
        Grid.SetColumn(description, 1);
        specimen.Children.Add(description);
        inspector.Children.Add(specimen);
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
        content.Children.Add(inspector);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new Border { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), Child = content }, PanningMode = PanningMode.VerticalOnly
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
        clock.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        clock.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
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
        // Deliberately subtle, independent weather selector under the day/night strip.
        var weather=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(0,5,0,0)};
        var caption=Label("ПОГОДА",10,Muted,FontWeights.SemiBold);
        caption.VerticalAlignment=VerticalAlignment.Center;caption.Margin=new Thickness(0,0,8,0);weather.Children.Add(caption);
        foreach(var choice in new[]{(Id:"clear",Title:"Ясно"),(Id:"rain",Title:"Дождь"),(Id:"snow",Title:"Снег")})
        {
            string id=choice.Id;
            var mode=ActionButton(choice.Title,()=>SetWeather(id),$"Погода города: {choice.Title.ToLowerInvariant()}");
            mode.FontSize=10.5;mode.MinHeight=22;mode.Padding=new Thickness(8,3,8,3);
            mode.Margin=new Thickness(2,0,0,0);mode.MinWidth=45;
            AutomationProperties.SetName(mode,$"Погода: {choice.Title}");_weatherModes[id]=mode;weather.Children.Add(mode);
        }
        Grid.SetRow(weather,1);Grid.SetColumn(weather,0);Grid.SetColumnSpan(weather,4);clock.Children.Add(weather);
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
        button.Padding = new Thickness(5, 5, 5, 5);
        var glyph = ToolGlyph(kind.ToString().ToLowerInvariant(), Ink("#6B8066"));
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new Border
        {
            Width = 32, Height = 28, Background = Ink("#E5E7D7"), CornerRadius = new CornerRadius(2),
            Child = new Viewbox { Width = 25, Height = 24, Child = glyph }
        });
        var caption = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        stack.Children.Add(caption);
        button.Content = stack;
        AutomationProperties.SetName(button, label);
        _tools.Add(kind, button);
        panel.Children.Add(button);
    }

    private static Border Rule() => new()
    {
        Height = 1, Background = Line, Margin = new Thickness(12, 2, 12, 2)
    };

    private static System.Windows.Shapes.Path ToolGlyph(string name, Brush stroke)
    {
        string shape = name switch
        {
            "city" => "M2,21 L2,11 9,6 15,10 15,21 M9,6 L9,21 M15,21 L15,4 22,1 29,5 29,21 M22,1 L22,21 M0,21 L31,21 M4,12 L7,10 M4,16 L7,14 M11,12 L13,13 M11,16 L13,17 M17,7 L20,6 M17,11 L20,10 M17,15 L20,14 M24,7 L27,8 M24,11 L27,12 M24,15 L27,16",
            "home" => "M3,12 L15,3 27,12 M6,10 L6,24 24,24 24,10 M12,24 L12,16 18,16 18,24 M9,13 L12,13 M18,13 L21,13",
            "shop" => "M4,9 L26,9 24,4 6,4 Z M4,9 L4,12 8,14 13,12 17,14 22,12 26,14 26,9 M6,14 L6,24 24,24 24,14 M10,16 L15,16 15,21 10,21 Z M19,24 L19,16 22,16",
            "office" => "M5,24 L5,4 19,4 19,24 M19,12 L25,12 25,24 M2,24 L28,24 M9,8 L15,8 M9,12 L15,12 M9,16 L15,16 M9,20 L15,20 M22,16 L23,16 M22,20 L23,20",
            "park" => "M10,23 L10,15 M3,13 Q-1,8 6,6 Q7,0 13,4 Q20,4 17,11 Q14,16 10,15 Q4,17 3,13 M19,24 L19,20 27,20 27,24 M18,18 L28,18 M2,24 L29,24",
            "plaza" => "M2,21 L15,15 28,21 15,27 Z M8,21 L15,18 22,21 15,24 Z M15,20 L15,6 M15,9 Q10,6 7,12 M15,9 Q20,6 23,12",
            _ => "M2,20 L15,13 28,20 15,27 Z M7,20 L7,15 M7,18 L4,14 M7,17 L11,13 M17,22 L17,17 M17,20 L14,16 M17,19 L21,15 M24,20 L24,15"
        };
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(shape), Stroke = stroke, StrokeThickness = 1.65,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform,
            Width = 30, Height = 28
        };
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

    private static string NormalizeWeather(string? value)=>value is "rain" or "snow"?value:"clear";
    private static string WeatherName(string value)=>value switch{"rain"=>"Дождь","snow"=>"Снег",_=>"Ясно"};
    private void SetWeather(string weather)
    {
        weather=NormalizeWeather(weather);
        if(string.Equals(_view.Weather,weather,StringComparison.Ordinal))return;
        _view.Weather=weather;
        MarkChanged($"Погода города: {WeatherName(weather).ToLowerInvariant()}");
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
            _weatherLabel.Text = $"{DayPhase(hour)} · {WeatherName(_view.Weather).ToLowerInvariant()}";
            _weatherLabel.ToolTip=_sim.RealTime?"Местное время":"Время города";
            foreach(var pair in _weatherModes)SetActive(pair.Value,pair.Key==_view.Weather);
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
            _selectionPreview.Visibility = Visibility.Collapsed;
            _selectionImage.Source = null;
            _thumbnailKey = null;
            _styleName.Visibility = Visibility.Collapsed;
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
        string style = VariantName(tile.Kind, tile.Variant);
        _styleName.Text = style;
        _styleName.Visibility = style.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectionThumbnail(x, y);
    }

    private void UpdateSelectionThumbnail(int x, int y)
    {
        double hour = double.IsFinite(_sim.Hour) ? ((_sim.Hour % 24 + 24) % 24) : 12;
        // Match CityArt's own quantized daylight; redraw only for actual light/model changes.
        int light = (int)Math.Round((1 + Math.Cos((hour - 12) * Math.PI / 12)) * 12);
        var key = (x, y, _world.Revision, light, _view.Weather);
        if (_thumbnailKey == key && _selectionImage.Source != null) return;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var camera = new IsoCamera(64 - (x - y) * 32, 148 - (x + y) * 16, 1);
            CityArt.DrawGround(dc, _world, camera, x, y, hour, _view.Weather);
            CityArt.DrawObjects(dc, _world, camera, x, y, hour, false, _view.Weather);
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        _selectionImage.Source = image;
        _selectionPreview.Visibility = Visibility.Visible;
        _thumbnailKey = key;
    }

    private static string VariantName(TileKind kind, int variant)
    {
        int i = Math.Clamp(variant, 0, 7);
        return kind switch
        {
            TileKind.Home => HomeNames[i],
            TileKind.Shop => ShopNames[i],
            TileKind.Office => OfficeNames[i],
            _ => ""
        };
    }
    private void ExportWallpaper()
    {
        if (_preview || !IsLoaded || !_exportButton.IsEnabled) return;
        ShowExportOptions();
    }

    private void ShowExportOptions()
    {
        if (_exportOverlay is not null || _profilesOverlay is not null) return;
        var shade = new Border { Background = Ink("#A0333D36") };
        var paper = new Grid { Margin = new Thickness(23, 18, 23, 17) };
        paper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        paper.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        paper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var names = new StackPanel();
        names.Children.Add(Label("ОБОИ  /  ЛОКАЛЬНЫЙ ЭКСПОРТ", 10, Muted, FontWeights.SemiBold));
        var title = Label("Город на рабочем столе", 29, MainInk, FontWeights.Medium);
        title.FontFamily = new FontFamily("Georgia"); title.Margin = new Thickness(0, 3, 0, 0);
        names.Children.Add(title);
        header.Children.Add(names);
        var close = ActionButton("Закрыть ×", CloseExportOptions, "Вернуться к редактированию города");
        close.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(close, 1); header.Children.Add(close);
        paper.Children.Add(header);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(245) });
        var composition = new StackPanel { Margin = new Thickness(0, 0, 17, 0) };
        var livePreview = new WallpaperCompositionPreview(_world, _sim.Hour, _view.Weather)
        {
            Height = 219, Framing = _wallpaperFraming, WallpaperZoom = _wallpaperZoom
        };
        var previewFrame = new Border { Background = Back, BorderBrush = Line, BorderThickness = new Thickness(1),
            Child = livePreview, ClipToBounds = true };
        composition.Children.Add(previewFrame);
        var sampleCaption = Label("КОМПОЗИЦИЯ · ПРЕДПРОСМОТР КАРТЫ БЕЗ ДВИЖЕНИЯ", 9.5, Muted, FontWeights.SemiBold);
        sampleCaption.Margin = new Thickness(0, 8, 0, 0);
        sampleCaption.TextWrapping = TextWrapping.Wrap;
        composition.Children.Add(sampleCaption);
        var context = Label($"{_cityName} · {WeatherName(_view.Weather)}", 13, MainInk, FontWeights.SemiBold);
        context.Margin = new Thickness(0, 7, 0, 2); context.TextTrimming = TextTrimming.CharacterEllipsis;
        composition.Children.Add(context);
        var explains = Label("Формат экрана может изменить свободное место по краям. Текущие постройки сохранятся в обоях.", 11, Muted);
        explains.TextWrapping = TextWrapping.Wrap;
        composition.Children.Add(explains);
        body.Children.Add(composition);

        var options = new StackPanel { Margin = new Thickness(15, 0, 0, 0) };
        var layoutTitle = Label("Расположение", 19, MainInk, FontWeights.Medium);
        layoutTitle.FontFamily = new FontFamily("Georgia"); options.Children.Add(layoutTitle);
        var alignmentHint = Label("Оставь место под рабочие ярлыки.", 11, Muted);
        alignmentHint.TextWrapping = TextWrapping.Wrap; alignmentHint.Margin = new Thickness(0, 3, 0, 7);
        options.Children.Add(alignmentHint);
        var alignments = new UniformGrid { Rows = 1, Columns = 3 };
        var buttons = new Dictionary<string, Button>(StringComparer.Ordinal);
        void ApplyFraming(string id)
        {
            _wallpaperFraming = id;
            foreach (var pair in buttons) SetActive(pair.Value, pair.Key == id);
            livePreview.Framing = id; livePreview.InvalidateVisual();
        }
        foreach (var pair in new[] { (Id:"left", Caption:"Слева"), (Id:"center", Caption:"Центр"), (Id:"right", Caption:"Справа") })
        {
            var id = pair.Id;
            var button = ActionButton(pair.Caption, () => ApplyFraming(id), $"Положение города: {pair.Caption.ToLowerInvariant()}");
            button.Padding = new Thickness(4, 6, 4, 6);
            button.Margin = new Thickness(0, 0, 3, 0);
            buttons.Add(id, button); alignments.Children.Add(button);
        }
        options.Children.Add(alignments); ApplyFraming(_wallpaperFraming);

        var zoomRow = new Grid { Margin = new Thickness(0, 17, 0, 3) };
        zoomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        zoomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        zoomRow.Children.Add(Label("Масштаб города", 13, MainInk, FontWeights.SemiBold));
        var zoomValue = Label($"{_wallpaperZoom * 100:0}%", 13, AccentDark, FontWeights.SemiBold);
        Grid.SetColumn(zoomValue, 1); zoomRow.Children.Add(zoomValue); options.Children.Add(zoomRow);
        var zoom = new Slider { Minimum = .75, Maximum = 1.25, Value = _wallpaperZoom,
            TickFrequency = .05, SmallChange = .05, LargeChange = .1, IsSnapToTickEnabled = true, Height = 25,
            Foreground = AccentDark, ToolTip = "Масштаб города в отдельном пакете обоев" };
        AutomationProperties.SetName(zoom, "Масштаб города в обоях");
        zoom.ValueChanged += (_, e) =>
        {
            _wallpaperZoom = e.NewValue;
            zoomValue.Text = $"{e.NewValue * 100:0}%";
            livePreview.WallpaperZoom = e.NewValue; livePreview.InvalidateVisual();
        };
        options.Children.Add(zoom);

        var densityRow = new Grid { Margin = new Thickness(0, 14, 0, 3) };
        densityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        densityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        densityRow.Children.Add(Label("Люди и машины", 13, MainInk, FontWeights.SemiBold));
        var densityValue = Label($"{_wallpaperDensity}%", 13, AccentDark, FontWeights.SemiBold);
        Grid.SetColumn(densityValue, 1); densityRow.Children.Add(densityValue); options.Children.Add(densityRow);
        var density = new Slider { Minimum = 25, Maximum = 100, Value = _wallpaperDensity,
            TickFrequency = 25, SmallChange = 25, LargeChange = 25, IsSnapToTickEnabled = true, Height = 25,
            Foreground = AccentDark, ToolTip = "Доля движущихся людей и машин в обоях" };
        AutomationProperties.SetName(density, "Плотность людей и транспорта");
        density.ValueChanged += (_, e) => { _wallpaperDensity = (int)Math.Round(e.NewValue); densityValue.Text = $"{_wallpaperDensity}%"; };
        options.Children.Add(density);
        var densityHint = Label("Меньше движения — спокойнее фон. В редакторе количество жителей не меняется.", 11, Muted);
        densityHint.TextWrapping = TextWrapping.Wrap; densityHint.Margin = new Thickness(0, 3, 0, 0); options.Children.Add(densityHint);
        var reset = ActionButton("По умолчанию", () => { ApplyFraming("center"); zoom.Value = 1; density.Value = 100; }, "Сбросить параметры обоев");
        reset.HorizontalAlignment = HorizontalAlignment.Left; reset.Margin = new Thickness(0, 11, 0, 0); options.Children.Add(reset);
        Grid.SetColumn(options, 1); body.Children.Add(options);
        var divider = new Border { Width = 1, Background = Line, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(divider, 1); body.Children.Add(divider);
        var bodyScroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(bodyScroll, 1); paper.Children.Add(bodyScroll);

        var footer = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var note = Label("Экспорт создаст отдельную папку. Импорт в Wallpaper Engine — вручную.", 11, Muted);
        note.TextWrapping = TextWrapping.Wrap; note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new Thickness(0, 0, 12, 0);
        footer.Children.Add(note);
        var next = ActionButton("Выбрать папку →", ExportConfiguredWallpaper, "Сначала выбрать папку, затем создать отдельный пакет");
        next.Background = AccentDark; next.Foreground = Accent; next.BorderBrush = AccentDark;
        Grid.SetColumn(next, 1); footer.Children.Add(next);
        Grid.SetRow(footer, 2); paper.Children.Add(footer);

        var panel = new Border { Background = Surface, BorderBrush = AccentDark, BorderThickness = new Thickness(1),
            MaxWidth = 750, Height = 463, Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center, Child = paper };
        shade.Child = panel; _exportOverlay = shade; _workspace.IsEnabled = false; _root.Children.Add(shade);
        if (!_preview) close.Focus();
    }

    private void CloseExportOptions()
    {
        if (_exportOverlay is null) return;
        _root.Children.Remove(_exportOverlay); _exportOverlay = null;
        _workspace.IsEnabled = true;
    }

    private void ExportConfiguredWallpaper()
    {
        if (_preview || !IsLoaded || _exportOverlay is null || _exportInProgress) return;
        _exportInProgress = true;
        _exportButton.IsEnabled = false;
        try
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Куда экспортировать текущий город (включая несохранённые изменения)?",
                Multiselect = false
            };
            // No writes until the user explicitly selects an existing directory.
            if (dialog.ShowDialog(this) != true) return;
            CloseExportOptions();
            _exportButton.Content = "Экспорт…";
            string path = WallpaperExporter.ExportPack(_world, dialog.FolderName, _view.Weather,
                _wallpaperFraming, _wallpaperZoom, _wallpaperDensity);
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
            _exportInProgress = false;
        }
    }

    // Native art sampled from the actual live city, with no simulation or file IO.
    // A static framing illustration, not a claim to be the web renderer itself.
    private sealed class WallpaperCompositionPreview : FrameworkElement
    {
        private readonly DrawingGroup _map;
        private readonly double _hour;
        private readonly string _weather;
        public string Framing { get; set; } = "center";
        public double WallpaperZoom { get; set; } = 1;

        public WallpaperCompositionPreview(CityWorld world, double hour, string weather)
        {
            _hour = double.IsFinite(hour) ? hour : 14; _weather = weather;
            _map = new DrawingGroup();
            var camera = new IsoCamera(640, 90, 1);
            using (var dc = _map.Open())
            {
                for (int y = 0; y < world.Height; y++)
                for (int x = 0; x < world.Width; x++)
                    CityArt.DrawGround(dc, world, camera, x, y, _hour, _weather);
                for (int depth = 0; depth < world.Width + world.Height - 1; depth++)
                for (int x = 0; x < world.Width; x++)
                {
                    int y = depth - x;
                    if (y >= 0 && y < world.Height)
                        CityArt.DrawObjects(dc, world, camera, x, y, _hour, false, _weather);
                }
            }
            _map.Freeze();
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (ActualWidth < 2 || ActualHeight < 2) return;
            var rect = new Rect(0, 0, ActualWidth, ActualHeight);
            MotionArt.DrawBackdrop(dc, rect, _hour, _weather);
            bool side = Framing is "left" or "right";
            double scale = Math.Min(ActualWidth * (side ? .79 : .975) / 1280,
                ActualHeight * (side ? .95 : .98) / 740) * WallpaperZoom;
            double spare = ActualWidth - 1280 * scale;
            double margin = Math.Max(0, Math.Min(ActualWidth * .025, spare * .5));
            double offsetX = spare < 0 || !side ? spare / 2 : Framing == "left" ? margin : spare - margin;
            double offsetY = (ActualHeight - 740 * scale) / 2;
            dc.PushClip(new RectangleGeometry(rect));
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, offsetX, offsetY));
            dc.DrawDrawing(_map);
            dc.Pop();
            MotionArt.DrawAtmosphere(dc, rect, _hour);
            dc.Pop();
        }
    }
    private bool SaveCity(bool showStatus)
    {
        if (_preview) return false;
        try
        {
            var settings = new CitySettings
            {
                Seed = _world.Seed, Layout=_world.Layout, Name=_cityName, Weather=_view.Weather,
                Hour = (_sim.Hour % 24 + 24) % 24,
                RealTime = _sim.RealTime,
                Paused = _sim.Paused,
                Speed = _sim.Speed,
                Zoom = _view.Zoom,
                Tiles = _world.SnapshotTiles()
            };
            bool saved = SettingsStore.SaveProfile(_profileId,settings);
            if (saved) _dirty = false;
            if (showStatus) SetStatus(saved ? "Город сохранён на этом компьютере" : "Не удалось сохранить город");
            return saved;
        }
        catch
        {
            if (showStatus) SetStatus("Не удалось сохранить город");
            return false;
        }
    }

    private static string DistrictTitle(string layout)=>Districts.FirstOrDefault(x=>x.Id==layout).Title??layout;

    private void ShowProfiles()
    {
        if(_profilesOverlay is not null)return;
        // The chooser is part of the window, not a second application.
        var dismiss=new Border{Background=Ink("#9A333D36")};
        var paper=new Grid{Background=Surface,Margin=new Thickness(25)};
        paper.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        paper.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        paper.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var head=new Grid{Margin=new Thickness(0,0,0,18)};
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var title=Label("Мои города",32,MainInk,FontWeights.Medium);title.FontFamily=new FontFamily("Georgia");head.Children.Add(title);
        var close=ActionButton("Закрыть ×",CloseProfiles,"Вернуться в текущий город");Grid.SetColumn(close,1);head.Children.Add(close);
        paper.Children.Add(head);

        var body=new Grid();body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(216)});
        body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var left=new Grid{Margin=new Thickness(0,0,18,0)};
        left.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        left.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var leftHeading=Label("СОХРАНЁННЫЕ  /  ЛОКАЛЬНО",10,Muted,FontWeights.SemiBold);leftHeading.Margin=new Thickness(0,0,0,8);left.Children.Add(leftHeading);
        var cities=new StackPanel();
        IReadOnlyList<CityProfileInfo> stored;
        try
        {
            stored=_preview
                ? new[]{ new CityProfileInfo("legacy","Первый город","riverside",42),
                    new CityProfileInfo("sample-green","Зелёный берег","garden",73),
                    new CityProfileInfo("sample-port","Старая гавань","harbor",42)}
                : SettingsStore.ListProfiles();
        }
        catch{stored=Array.Empty<CityProfileInfo>();}
        if(!stored.Any(x=>x.Id==_profileId))stored=stored.Prepend(new CityProfileInfo(_profileId,_cityName,_world.Layout,_world.Seed)).ToArray();
        foreach(var city in stored)
        {
            bool current=city.Id==_profileId;
            var row=ActionButton("",()=>OpenProfile(city.Id),current?"Текущий открытый город":"Сохранить текущие изменения и открыть выбранный город");
            row.Padding=new Thickness(9,8,9,8);row.Margin=new Thickness(0,0,0,5);row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var info=new StackPanel{Width=175};
            var name=Label(city.Name,14,MainInk,FontWeights.SemiBold);name.TextTrimming=TextTrimming.CharacterEllipsis;info.Children.Add(name);
            var subtitle=Label(current?"ОТКРЫТ  ·  "+DistrictTitle(city.Layout):DistrictTitle(city.Layout),10,Muted);
            subtitle.Margin=new Thickness(0,3,0,0);info.Children.Add(subtitle);
            row.Content=info;row.IsEnabled=!current;
            if(current){row.Background=Ink("#DCE4D4");row.BorderBrush=AccentDark;}
            cities.Children.Add(row);
        }
        var scroll=new ScrollViewer{Content=cities,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetRow(scroll,1);left.Children.Add(scroll);body.Children.Add(left);

        var right=new StackPanel{Margin=new Thickness(18,0,0,0)};
        right.Children.Add(Label("НОВЫЙ ГОРОД  /  ВЫБЕРИ ПЛАН",10,Muted,FontWeights.SemiBold));
        var intro=Label("У каждого города своя карта и сохранения.",13,MainInk);intro.Margin=new Thickness(0,4,0,12);right.Children.Add(intro);
        var plans=new UniformGrid{Rows=1,Columns=3};_layoutButtons.Clear();_chosenLayout="riverside";
        foreach(var district in Districts)
        {
            var choice=ActionButton("",()=>ChooseLayout(district.Id),district.Description);
            choice.Padding=new Thickness(0);choice.Margin=new Thickness(0,0,7,0);choice.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var card=new StackPanel{MinWidth=128};
            var image=new Image{Height=99,Stretch=Stretch.UniformToFill,ClipToBounds=true};
            try{image.Source=DistrictThumbnail.Render(district.Id,42,14);}catch{}
            var imageFrame=new Border{Height=99,Background=Ink("#D9E1D2"),Child=image,ClipToBounds=true};
            card.Children.Add(imageFrame);
            var text=new StackPanel{Margin=new Thickness(8,7,8,8)};
            var label=Label(district.Title,14,MainInk,FontWeights.SemiBold);label.TextWrapping=TextWrapping.Wrap;text.Children.Add(label);
            var description=Label(district.Description,10,Muted);description.TextWrapping=TextWrapping.Wrap;description.Margin=new Thickness(0,3,0,0);description.MinHeight=27;text.Children.Add(description);
            card.Children.Add(text);choice.Content=card;plans.Children.Add(choice);_layoutButtons.Add(district.Id,choice);
        }
        right.Children.Add(plans);
        var fieldLabel=Label("Название города",11,Muted,FontWeights.SemiBold);fieldLabel.Margin=new Thickness(0,15,0,4);right.Children.Add(fieldLabel);
        _newCityName=new TextBox{Text=_preview?"Новый город":"",MaxLength=60,Padding=new Thickness(9,7,9,7),Background=SurfaceSoft,
            BorderBrush=Line,BorderThickness=new Thickness(1),Foreground=MainInk,FontSize=14,MinHeight=36};
        AutomationProperties.SetName(_newCityName,"Название нового города");right.Children.Add(_newCityName);
        var create=ActionButton("Создать и открыть город",CreateCity,"Сохранить текущие изменения и создать отдельное локальное сохранение");
        create.HorizontalAlignment=HorizontalAlignment.Left;create.Margin=new Thickness(0,11,0,0);
        create.Background=AccentDark;create.Foreground=Accent;create.BorderBrush=AccentDark;right.Children.Add(create);
        var rightScroll=new ScrollViewer{Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetColumn(rightScroll,1);body.Children.Add(rightScroll);
        var divider=new Border{Width=1,Background=Line,Margin=new Thickness(0,0,0,0),HorizontalAlignment=HorizontalAlignment.Left};Grid.SetColumn(divider,1);body.Children.Add(divider);
        Grid.SetRow(body,1);paper.Children.Add(body);

        _profileNotice=Label("При переходе несохранённые изменения текущего города будут сохранены.",12,Muted);
        _profileNotice.TextWrapping=TextWrapping.Wrap;_profileNotice.Margin=new Thickness(0,14,0,0);
        Grid.SetRow(_profileNotice,2);paper.Children.Add(_profileNotice);
        var frame=new Border{Background=Surface,BorderBrush=AccentDark,BorderThickness=new Thickness(1),
            MaxWidth=860,Height=510,Margin=new Thickness(24),HorizontalAlignment=HorizontalAlignment.Stretch,
            VerticalAlignment=VerticalAlignment.Center,Child=paper};
        dismiss.Child=frame;_profilesOverlay=dismiss;
        _workspace.IsEnabled=false;_root.Children.Add(dismiss);
        ChooseLayout(_chosenLayout);
        if(!_preview)_newCityName.Focus();
    }

    private void ChooseLayout(string id)
    {
        if(!Districts.Any(x=>x.Id==id))return;
        _chosenLayout=id;
        foreach(var entry in _layoutButtons)
        {
            bool chosen=entry.Key==id;entry.Value.BorderBrush=chosen?AccentDark:Line;
            entry.Value.BorderThickness=new Thickness(chosen?2:1);
            entry.Value.Background=chosen?Ink("#E0E7D7"):SurfaceSoft;
        }
    }

    private void CloseProfiles()
    {
        if(_profilesOverlay is null)return;
        _root.Children.Remove(_profilesOverlay);_profilesOverlay=null;_profileNotice=null;_newCityName=null;_layoutButtons.Clear();
        _workspace.IsEnabled=true;
    }

    private void ProfileProblem(string message)
    {
        if(_profileNotice is not null){_profileNotice.Text=message;_profileNotice.Foreground=Ink("#8C422C");}
    }

    private bool SaveBeforeSwitch()
    {
        ObserveRevision();
        if(!_dirty)return true;
        if(SaveCity(true))return true;
        ProfileProblem("Не удалось сохранить текущий город. Переход отменён, изменения остались здесь.");
        return false;
    }

    private void OpenProfile(string id)
    {
        if(_preview||_switching||id==_profileId)return;
        if(!SettingsStore.TryLoadProfile(id,out var settings))
        {ProfileProblem("Не удалось открыть сохранение. Текущий город не изменён.");return;}
        if(!SaveBeforeSwitch())return;
        SwitchProfile(id,settings);
    }

    private void CreateCity()
    {
        if(_preview||_switching||_newCityName is null)return;
        string name=_newCityName.Text.Trim();
        if(name.Length==0){ProfileProblem("Введи название нового города.");_newCityName.Focus();return;}
        if(!SaveBeforeSwitch())return;
        var settings=new CitySettings{ Seed=42, Name=name, Layout=_chosenLayout };
        string? id=SettingsStore.CreateProfile(settings);
        if(string.IsNullOrEmpty(id)){ProfileProblem("Не удалось создать отдельное сохранение. Текущий город не изменён.");return;}
        SwitchProfile(id,settings);
    }

    private void SwitchProfile(string id,CitySettings settings)
    {
        var app=Application.Current;
        if(app is null)return;
        MainWindow? next=null;
        try
        {
            next=new MainWindow(profileId:id,initialSettings:settings)
            {
                WindowStartupLocation=WindowStartupLocation.Manual,
                Left=Left,Top=Top,Width=Width,Height=Height,WindowState=WindowState
            };
            _switching=true;
            app.MainWindow=next;
            next.Show();
            Close(); // old instance retains its immutable profile id and is already saved
        }
        catch
        {
            app.MainWindow=this;_switching=false;
            if(next is not null)next.Close();
            ProfileProblem("Не удалось открыть новое окно. Текущий город не изменён.");
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_exportOverlay is not null) { if (e.Key == Key.Escape) { CloseExportOptions(); e.Handled = true; } return; }
        if(_profilesOverlay is not null)
        {
            if(e.Key==Key.Escape){CloseProfiles();e.Handled=true;}
            return; // do not edit the city or consume text input shortcuts behind the chooser
        }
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
        CornerRadius = new CornerRadius(2), Margin = margin,
        Padding = new Thickness(9, 7, 9, 7), Child = content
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
        var stroke = active ? AccentDark : Line;
        if (!ReferenceEquals(button.BorderBrush, stroke)) button.BorderBrush = stroke;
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
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32.0));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));

        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Frame");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.SnapsToDevicePixelsProperty, true);
        border.AppendChild(presenter);
        template.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, AccentDark, "Frame"));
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
