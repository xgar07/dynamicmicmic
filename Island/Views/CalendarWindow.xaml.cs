using System.Windows;
using System.Windows.Input;

namespace Island.Views;

/// <summary>
/// Panel kalender bulanan mini. Dibuat hanya saat dibuka dan dibuang penuh saat ditutup.
/// </summary>
public partial class CalendarWindow : Window
{
    private bool _isClosing;

    public CalendarWindow(ViewModels.CalendarViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        SafeClose();
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        // Jangan tutup otomatis saat pengguna sedang mengetik agenda di editor
        if (DataContext is ViewModels.CalendarViewModel vm && vm.IsEditorOpen)
        {
            return;
        }

        SafeClose();
    }

    public void SafeClose()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosing = true;
        if (DataContext is IDisposable disposable)
        {
            disposable.Dispose();
        }

        DataContext = null;
        base.OnClosed(e);
    }
}
