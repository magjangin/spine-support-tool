using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpineSupportTool.Models;

/// <summary>
/// 레시피 JSON에서 "time": 0.84 (숫자) 또는 "time": "largest" (문자열)를 모두 허용하는 변환기.
/// </summary>
public sealed class FlexibleStringOrNumberConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => reader.TryGetDecimal(out var dec)
                ? dec.ToString(CultureInfo.InvariantCulture)
                : reader.GetDouble().ToString("G17", CultureInfo.InvariantCulture),
            _ => throw new JsonException($"time 필드는 문자열 또는 숫자여야 합니다 (토큰: {reader.TokenType})."),
        };
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNullValue();
            return;
        }

        var trimmed = value.Trim();
        if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec))
        {
            writer.WriteNumberValue(dec);
            return;
        }
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var dbl)
            && !double.IsNaN(dbl) && !double.IsInfinity(dbl))
        {
            writer.WriteNumberValue(dbl);
            return;
        }

        writer.WriteStringValue(trimmed);
    }
}

public sealed class RecipeEntry : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private string _path = string.Empty;
    private string? _animation;
    private string? _time;
    private string? _skin;
    private string? _name;
    private bool _pair;
    private string? _atlas;

    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    [JsonPropertyName("path")]
    public string Path
    {
        get => _path;
        set
        {
            if (_path == value) return;
            _path = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FileName));
            OnPropertyChanged(nameof(ResolvedPath));
            OnPropertyChanged(nameof(FileExists));
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    [JsonPropertyName("animation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Animation
    {
        get => _animation;
        set
        {
            if (_animation == value) return;
            _animation = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SummaryText));
        }
    }

    [JsonPropertyName("time")]
    [JsonConverter(typeof(FlexibleStringOrNumberConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Time
    {
        get => _time;
        set
        {
            if (_time == value) return;
            _time = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SummaryText));
        }
    }

    [JsonPropertyName("skin")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Skin
    {
        get => _skin;
        set
        {
            if (_skin == value) return;
            _skin = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SummaryText));
        }
    }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutputDisplayName));
        }
    }

    [JsonPropertyName("pair")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Pair
    {
        get => _pair;
        set
        {
            if (_pair == value) return;
            _pair = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PairBadge));
        }
    }

    [JsonPropertyName("atlas")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Atlas
    {
        get => _atlas;
        set
        {
            if (_atlas == value) return;
            _atlas = value;
            OnPropertyChanged();
        }
    }

    [JsonPropertyName("scale")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Scale { get; set; }

    [JsonPropertyName("keep_shadow")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? KeepShadow { get; set; }

    [JsonPropertyName("crop")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Crop { get; set; }

    [JsonPropertyName("pma")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Pma { get; set; }

    [JsonIgnore]
    public string FileName => string.IsNullOrWhiteSpace(Path) ? "(경로 없음)" : System.IO.Path.GetFileName(Path);

    [JsonIgnore]
    public string ResolvedPath => string.IsNullOrWhiteSpace(Path) ? string.Empty : Path.Replace('/', System.IO.Path.DirectorySeparatorChar);

    [JsonIgnore]
    public bool FileExists => !string.IsNullOrWhiteSpace(ResolvedPath) && File.Exists(ResolvedPath);

    [JsonIgnore]
    public string StatusBadge => FileExists ? "OK" : "없음";

    [JsonIgnore]
    public string OutputDisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name)) return Name;
            var stem = System.IO.Path.GetFileNameWithoutExtension(FileName);
            if (string.Equals(Skin, "all", StringComparison.OrdinalIgnoreCase)) return $"{stem}__*";
            return string.IsNullOrWhiteSpace(Skin) ? stem : $"{stem}__{Skin}";
        }
    }

    [JsonIgnore]
    public string PairBadge => Pair ? "짝 포함" : string.Empty;

    [JsonIgnore]
    public string SummaryText
    {
        get
        {
            var anim = string.IsNullOrWhiteSpace(Animation) ? "(기본)" : Animation;
            var time = string.IsNullOrWhiteSpace(Time) ? "자동" : Time;
            var skin = string.IsNullOrWhiteSpace(Skin) ? "기본" : Skin;
            return $"{anim} · t={time} · skin={skin}";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class RecipeFileDocument
{
    [JsonPropertyName("entries")]
    public List<RecipeEntry> Entries { get; set; } = new();
}

public sealed record RecipeRenderOptions(
    double Scale = 0.5,
    bool KeepShadow = false,
    bool Crop = true,
    bool Pma = true);

public sealed record RecipeRenderSummary(
    int Requested,
    int Rendered,
    int Failed,
    IReadOnlyList<string> Errors);
