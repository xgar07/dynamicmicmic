using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Island.ViewModels;

public sealed class IslandTabItemViewModel : INotifyPropertyChanged
{
    private string _label;
    private bool _isVisible = true;
    private bool _isSelected;

    public IslandTabItemViewModel(string key, string label, string icon)
    {
        Key = key;
        _label = label;
        Icon = icon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; }
    public string Icon { get; }

    public string Label
    {
        get => _label;
        set
        {
            if (_label != value)
            {
                _label = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible != value)
            {
                _isVisible = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
