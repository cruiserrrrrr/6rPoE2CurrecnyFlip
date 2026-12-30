using System.ComponentModel;

namespace Exchange.Desktop.Localization;

internal abstract class LocalizedRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void RefreshText() => PropertyChanged?.Invoke(this, new(null));
}
