using System.Windows;
using System.Windows.Threading;

namespace Island.Views;

/// <summary>
/// Jendela pengaturan aplikasi Island. Dibuat saat dibuka dan dibuang penuh saat ditutup.
/// </summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(ViewModels.SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is IDisposable disposable)
        {
            disposable.Dispose();
        }

        DataContext = null;
        base.OnClosed(e);

        // Bersihkan sisa objek visual tree setelah jendela ditutup agar RAM segera turun
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        });
    }
}
