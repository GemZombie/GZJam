using System.ComponentModel;

namespace GZCrate.App;

/// <summary>The recording's line above the albums (#523): it counts up while one's being made.</summary>
internal sealed class RecordingItem : INotifyPropertyChanged
{
    private string _name = "Recording", _summary = "";

    public string Name
    {
        get => _name;
        set => Set(ref _name, value, nameof(Name));
    }

    public string Summary
    {
        get => _summary;
        set => Set(ref _summary, value, nameof(Summary));
    }

    private void Set(ref string field, string value, string name)
    {
        if (field == value)
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
