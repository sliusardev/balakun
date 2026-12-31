using System.ComponentModel;

namespace Balakun;

// Не record: зірочка міняється, а порівнювати голоси треба як ті самі об'єкти
public class Voice(string name, string group) : INotifyPropertyChanged
{
    bool favorite;

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name { get; } = name;
    public string Group { get; } = group;
    /// <summary>Власний голос: 256 чисел у base64. У готових голосів null.</summary>
    public string? Vector { get; init; }

    public bool Favorite
    {
        get => favorite;
        set { favorite = value; PropertyChanged?.Invoke(this, new(nameof(Favorite))); }
    }

    // «Жіноче сопрано · молоде · ясне» під заголовком «Жіночі» читається коротше
    public string Label
    {
        get
        {
            if (Vector is not null) return Name;
            var s = Name.Replace("Юнацький голос · ", "").Replace("Чоловічий ", "").Replace("Жіноче ", "").Replace(" · ", ", ");
            return char.ToUpper(s[0]) + s[1..];
        }
    }
}
