using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Island.ViewModels;

namespace Island.Views;

public partial class TimerTabView : UserControl
{
    public TimerTabView()
    {
        InitializeComponent();
    }

    private void CustomMinutesTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not IslandViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (vm.TimerSetCustomCommand.CanExecute(null))
            {
                vm.TimerSetCustomCommand.Execute(null);
            }

            (Window.GetWindow(this) as IslandWindow)?.EndTextInputFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            (Window.GetWindow(this) as IslandWindow)?.EndTextInputFocus();
            e.Handled = true;
        }
    }
}
