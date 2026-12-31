using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Island.ViewModels;

namespace Island.Views;

public partial class CalendarTabView : UserControl
{
    public CalendarTabView()
    {
        InitializeComponent();
    }

    private void EditorTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CalendarViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (vm.SaveEditorCommand.CanExecute(null))
            {
                vm.SaveEditorCommand.Execute(null);
            }

            (Window.GetWindow(this) as IslandWindow)?.EndTextInputFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (vm.CancelEditorCommand.CanExecute(null))
            {
                vm.CancelEditorCommand.Execute(null);
            }

            (Window.GetWindow(this) as IslandWindow)?.EndTextInputFocus();
            e.Handled = true;
        }
    }
}
