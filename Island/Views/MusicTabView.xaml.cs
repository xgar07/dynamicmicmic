using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Island.ViewModels;

namespace Island.Views;

/// <summary>
/// Konten tab Musik penuh (pemutar + lirik 3 baris + progress seek) yang dibuat saat tab aktif dan dibuang saat ditutup.
/// </summary>
public partial class MusicTabView : UserControl
{
    private IslandViewModel? _vm;
    private Storyboard? _lyricTransitionStoryboard;

    public MusicTabView()
    {
        InitializeComponent();
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        _vm = DataContext as IslandViewModel;
        if (_vm is not null)
        {
            _vm.MusicLyricLineChanged += OnMusicLyricLineChanged;
        }
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e)
    {
        StopLyricTransition();
        if (_vm is not null)
        {
            _vm.MusicLyricLineChanged -= OnMusicLyricLineChanged;
            _vm = null;
        }
    }

    private void OnMusicLyricLineChanged(object? sender, EventArgs e)
    {
        if (_vm is null || _vm.PowerSaver)
        {
            StopLyricTransition();
            return;
        }

        StopLyricTransition();

        var duration = new Duration(TimeSpan.FromMilliseconds(175));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var opacityAnim = new DoubleAnimation(0.25, 1.0, duration) { EasingFunction = ease };
        var slideAnim = new DoubleAnimation(8.0, 0.0, duration) { EasingFunction = ease };

        Storyboard.SetTarget(opacityAnim, LyricsBlockPanel);
        Storyboard.SetTargetProperty(opacityAnim, new PropertyPath(OpacityProperty));

        Storyboard.SetTarget(slideAnim, LyricsTranslate);
        Storyboard.SetTargetProperty(slideAnim, new PropertyPath(System.Windows.Media.TranslateTransform.YProperty));

        var sb = new Storyboard();
        sb.Children.Add(opacityAnim);
        sb.Children.Add(slideAnim);
        _lyricTransitionStoryboard = sb;
        sb.Begin();
    }

    private void StopLyricTransition()
    {
        if (_lyricTransitionStoryboard is not null)
        {
            _lyricTransitionStoryboard.Stop();
            _lyricTransitionStoryboard = null;
        }

        LyricsBlockPanel.Opacity = 1.0;
        LyricsTranslate.Y = 0.0;
    }

    private void SeekProgressBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || !_vm.CanMediaSeek || SeekProgressBar.ActualWidth <= 0)
        {
            return;
        }

        Point pos = e.GetPosition(SeekProgressBar);
        double ratio = Math.Clamp(pos.X / SeekProgressBar.ActualWidth, 0.0, 1.0);
        _vm.SeekToProgress(ratio);
        e.Handled = true;
    }
}
