using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace CueForge.Models;

public sealed class CuePoint : INotifyPropertyChanged
{
    private string _name = "Cue";
    private string _type = "Cue";
    private double _positionSeconds;
    private string _colorHex = "#A9F936";
    private double _confidence;
    private bool _isLocked;
    private int _hotCueSlot = -1;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Type { get => _type; set => Set(ref _type, value); }
    public double PositionSeconds
    {
        get => _positionSeconds;
        set
        {
            if (Set(ref _positionSeconds, Math.Max(0, value)))
                OnPropertyChanged(nameof(PositionText));
        }
    }
    public string PositionText
    {
        get => FormatTime(PositionSeconds);
        set
        {
            if (TryParseTime(value, out var seconds)) PositionSeconds = seconds;
            OnPropertyChanged();
        }
    }
    public string ColorHex { get => _colorHex; set => Set(ref _colorHex, value); }
    public double Confidence { get => _confidence; set => Set(ref _confidence, Math.Clamp(value, 0, 100)); }
    public bool IsLocked { get => _isLocked; set => Set(ref _isLocked, value); }
    public int HotCueSlot { get => _hotCueSlot; set { if (Set(ref _hotCueSlot, Math.Clamp(value, -1, 15))) OnPropertyChanged(nameof(HotCueLabel)); } }
    public string HotCueLabel => HotCueSlot is >= 0 and < 16 ? ((char)('A' + HotCueSlot)).ToString() : "—";
    public string ConfidenceText => Confidence <= 0 ? "Manual" : $"{Confidence:0}%";

    public CuePoint Clone() => new()
    {
        Name = Name,
        Type = Type,
        PositionSeconds = PositionSeconds,
        ColorHex = ColorHex,
        Confidence = Confidence,
        IsLocked = IsLocked,
        HotCueSlot = HotCueSlot
    };

    private static string FormatTime(double seconds)
    {
        var value = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss\.fff", CultureInfo.InvariantCulture)
            : value.ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture);
    }

    private static bool TryParseTime(string? value, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out seconds)) return true;
        var parts = value.Trim().Split(':');
        if (parts.Length is < 2 or > 3) return false;
        if (!double.TryParse(parts[^1].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var last)) return false;
        if (!int.TryParse(parts[^2], out var minutes)) return false;
        var hours = 0;
        if (parts.Length == 3 && !int.TryParse(parts[0], out hours)) return false;
        seconds = hours * 3600 + minutes * 60 + last;
        return seconds >= 0;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        if (name == nameof(Confidence)) OnPropertyChanged(nameof(ConfidenceText));
        return true;
    }
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
