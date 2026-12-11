using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NetFix.Services;
using Color = System.Windows.Media.Color;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace NetFix;

public partial class MainWindow
{
    private const int NewYearLayerZIndex = 15;
    private const string SnowCapVisibilityKey = "NfSnowCapVisibility";

    private Controls.NewYearLayer? _newYearLayer;
    private bool _syncingNewYearSwitches;
    private (bool Enabled, bool Animated)? _spectrumTextState;

    private const int NewYearSeasonStartMonth = 12;
    private const int NewYearSeasonStartDay = 15;
    private const int NewYearSeasonEndMonth = 1;
    private const int NewYearSeasonEndDay = 14;

    private void ApplyNewYearSeason()
    {
        var today = DateTime.Today;
        bool inSeason = (today.Month == NewYearSeasonStartMonth && today.Day >= NewYearSeasonStartDay)
            || (today.Month == NewYearSeasonEndMonth && today.Day <= NewYearSeasonEndDay);
        int season = today.Month == NewYearSeasonStartMonth ? today.Year : today.Year - 1;

        if (inSeason && _settings.NewYearSeasonStarted != season)
        {
            _settings.NewYearSeasonStarted = season;
            _settings.NewYearAtmosphere = true;
            SettingsService.Save(_settings);
            return;
        }

        if (!inSeason && _settings.NewYearSeasonStarted == season && _settings.NewYearSeasonEnded != season)
        {
            _settings.NewYearSeasonEnded = season;
            _settings.NewYearAtmosphere = false;
            SettingsService.Save(_settings);
        }
    }

    private void NewYearCB_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _syncingNewYearSwitches) return;
        SetWinterMode(NewYearCB.IsChecked == true, false);
    }

    private void NewYearRgbCB_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsLoaded || _syncingNewYearSwitches) return;
        SetWinterMode(NewYearRgbCB.IsChecked == true, true);
    }

    // Keep the previous on-disk master flag so existing RGB profiles still load.
    private void SetWinterMode(bool enabled, bool rgb)
    {
        _settings.NewYearAtmosphere = enabled;
        _settings.NewYearSpectrum = enabled && rgb;
        UpdateNewYearSwitches();
        SettingsService.Save(_settings);
        ApplyNewYear();
    }

    private void UpdateNewYearSwitches()
    {
        _syncingNewYearSwitches = true;
        try
        {
            NewYearCB.IsChecked = _settings.NewYearAtmosphere && !_settings.NewYearSpectrum;
            NewYearRgbCB.IsChecked = _settings.NewYearAtmosphere && _settings.NewYearSpectrum;
        }
        finally { _syncingNewYearSwitches = false; }
    }

    private void ApplyNewYear()
    {
        bool enabled = _settings.NewYearAtmosphere;
        bool spectrum = enabled && _settings.NewYearSpectrum;
        bool reduced = _settings.MaxPerformance || _settings.PerformanceMode || !SystemParameters.ClientAreaAnimation;
        ApplySpectrumText(spectrum, !reduced);
        if (_newYearRowEffectStarted) UpdateSnowflakeMotion(!reduced);
        var resources = System.Windows.Application.Current.Resources;
        if (enabled) resources[SnowCapVisibilityKey] = Visibility.Visible;
        else if (_newYearLayer is { Running: true } && !reduced) Controls.SnowCap.FadeOut();
        else resources[SnowCapVisibilityKey] = Visibility.Collapsed;

        if (_newYearLayer is null)
        {
            if (!enabled) return;
            _newYearLayer = new Controls.NewYearLayer { IsHitTestVisible = false };
            _newYearLayer.FadedOut += () => resources[SnowCapVisibilityKey] = Visibility.Collapsed;
            Grid.SetRowSpan(_newYearLayer, MainGrid.RowDefinitions.Count);
            Panel.SetZIndex(_newYearLayer, NewYearLayerZIndex);
            MainGrid.Children.Add(_newYearLayer);
        }

        _newYearLayer.Reduced = reduced;
        // Preserve the outgoing palette until the entire layer has faded.
        if (enabled) _newYearLayer.SpectrumEnabled = spectrum;
        bool turningOn = enabled && !_newYearLayer.Running;
        bool reversing = turningOn && _newYearLayer.Opacity > 0;
        _newYearLayer.Running = enabled;
        if (reversing) Controls.SnowCap.FadeIn();
        else if (turningOn) PlayNewYearIntro(TimeSpan.Zero);
    }

    private void ApplySpectrumText(bool enabled, bool animate)
    {
        if (_spectrumTextState == (enabled, animate)) return;
        bool transition = animate && _spectrumTextState.HasValue;
        _spectrumTextState = (enabled, animate);
        void Change(FrameworkElement element, DependencyProperty property, string key, double phase)
        {
            if (!enabled && !transition)
            {
                element.SetResourceReference(property, key);
                return;
            }
            var old = element.GetValue(property);
            var normal = ((SolidColorBrush)FindResource(key)).Color;
            var next = SpectrumTextBrush(phase, enabled && animate);
            for (int i = 0; i < next.GradientStops.Count; i++)
            {
                var stop = next.GradientStops[i];
                if (!enabled) stop.Color = normal;
                if (!transition) continue;
                var from = old is LinearGradientBrush previous && previous.GradientStops.Count > i
                    ? previous.GradientStops[i].Color : normal;
                var fade = new ColorAnimation
                {
                    From = from, Duration = TimeSpan.FromMilliseconds(600), FillBehavior = FillBehavior.Stop,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                if (!enabled && i == 0)
                    fade.Completed += (_, _) =>
                    {
                        if (ReferenceEquals(element.GetValue(property), next)) element.SetResourceReference(property, key);
                    };
                stop.BeginAnimation(GradientStop.ColorProperty, fade, HandoffBehavior.Compose);
            }
            element.SetValue(property, next);
        }
        Change(AppLogoTitle, TextBlock.ForegroundProperty, "Nb_FFFFFFFF", 0);
        Change(NewYearRgbTitle, TextBlock.ForegroundProperty, "BrushTextPrimary", 0.27);
        Change(WinterMainTitle, Controls.VectorText.ForegroundProperty, "BrushTextPrimary", 0.5);
    }

    private static LinearGradientBrush SpectrumTextBrush(double phase, bool animate)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.42), EndPoint = new Point(1, 0.58) };
        bool light = ThemeService.IsLight;
        for (int i = 0; i < 4; i++)
        {
            double offset = i / 3.0;
            double start = phase + offset * 0.44;
            Color TextColor(double position)
            {
                var c = Controls.NewYearLayer.SpectrumColor(position);
                byte Tone(byte channel) => light ? (byte)(channel * 0.49) : (byte)(channel * 0.73 + 69);
                return Color.FromRgb(Tone(c.R), Tone(c.G), Tone(c.B));
            }
            var stop = new GradientStop(TextColor(start), offset);
            brush.GradientStops.Add(stop);
            if (!animate) continue;

            var cycle = new ColorAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(15),
                RepeatBehavior = RepeatBehavior.Forever
            };
            const int frames = 24;
            for (int frame = 0; frame <= frames; frame++)
                cycle.KeyFrames.Add(new LinearColorKeyFrame(TextColor(start + frame / (double)frames),
                    KeyTime.FromPercent(frame / (double)frames)));
            stop.BeginAnimation(GradientStop.ColorProperty, cycle);
        }
        return brush;
    }

    private void PlayNewYearIntro(TimeSpan delay)
    {
        if (_newYearLayer is not { Running: true }) return;
        _newYearLayer.PlayIntro(delay);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (_newYearLayer.Running) Controls.SnowCap.PlayIntro(delay);
        });
    }

    private static readonly TimeSpan NewYearIconTurn = TimeSpan.FromSeconds(14);
    private static readonly TimeSpan NewYearGlowPulse = TimeSpan.FromSeconds(2.2);
    private static readonly TimeSpan NewYearShimmerCycle = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan NewYearShimmerPass = TimeSpan.FromSeconds(1.6);

    private bool _newYearRowEffectStarted;
    private bool? _snowflakeMotion;
    private readonly System.Windows.Shapes.Ellipse _iceHalo = new();
    private readonly System.Windows.Shapes.Ellipse _rgbHalo = new();

    private void UpdateSnowflakeMotion(bool animate)
    {
        if (_snowflakeMotion == animate) return;
        _snowflakeMotion = animate;
        NewYearRgbIcon.Stroke = SpectrumTextBrush(0.35, animate);
        foreach (var (icon, halo) in new[] { (NewYearIcon, _iceHalo), (NewYearRgbView, _rgbHalo) })
        {
            var turn = new RotateTransform();
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            icon.RenderTransform = turn;
            halo.BeginAnimation(OpacityProperty, null);
            halo.Opacity = 0.6;
            if (!animate) continue;
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, NewYearIconTurn) { RepeatBehavior = RepeatBehavior.Forever });
            halo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, NewYearGlowPulse)
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }
    }

    private void StartNewYearRowEffect()
    {
        if (_newYearRowEffectStarted) return;
        _newYearRowEffectStarted = true;

        bool light = ThemeService.IsLight;
        var icy = light ? Color.FromRgb(0x25, 0x63, 0xEB) : Color.FromRgb(0x93, 0xC5, 0xFD);
        NewYearIconPath.Stroke = new SolidColorBrush(icy);

        void AddHalo(Viewbox icon, System.Windows.Shapes.Ellipse halo, Color tint)
        {
            halo.Width = halo.Height = 36;
            halo.Margin = new Thickness(-8, 0, 0, 0);
            halo.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            halo.VerticalAlignment = VerticalAlignment.Center;
            halo.IsHitTestVisible = false;
            halo.Fill = new RadialGradientBrush(Color.FromArgb(light ? (byte)0x40 : (byte)0x55, tint.R, tint.G, tint.B),
                Color.FromArgb(0, tint.R, tint.G, tint.B));
            if (icon.Parent is Grid row) row.Children.Insert(0, halo);
        }
        AddHalo(NewYearIcon, _iceHalo, icy);
        AddHalo(NewYearRgbView, _rgbHalo, Color.FromRgb(0x9B, 0x82, 0xFF));
        UpdateSnowflakeMotion(!_settings.MaxPerformance && !_settings.PerformanceMode && SystemParameters.ClientAreaAnimation);

        var baseColor = NewYearTitle.Foreground is SolidColorBrush solid ? solid.Color : Colors.White;
        var highlight = light ? Color.FromRgb(0x25, 0x63, 0xEB) : Color.FromRgb(0xBF, 0xDB, 0xFE);
        var shift = new TranslateTransform(-1.2, 0);
        var shimmer = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            RelativeTransform = shift,
            GradientStops =
            [
                new GradientStop(baseColor, 0),
                new GradientStop(baseColor, 0.38),
                new GradientStop(highlight, 0.5),
                new GradientStop(baseColor, 0.62),
                new GradientStop(baseColor, 1)
            ]
        };
        NewYearTitle.Foreground = shimmer;
        if (_snowflakeMotion != true) return;

        var pass = new DoubleAnimationUsingKeyFrames { Duration = NewYearShimmerCycle, RepeatBehavior = RepeatBehavior.Forever };
        pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1.2, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pass.KeyFrames.Add(new SplineDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(NewYearShimmerPass), new KeySpline(0.32, 0.72, 0, 1)));
        pass.KeyFrames.Add(new DiscreteDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(NewYearShimmerCycle)));
        shift.BeginAnimation(TranslateTransform.XProperty, pass);
    }
}
