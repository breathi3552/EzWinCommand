using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace EzWin.Desktop.Renderer;

public abstract class ConfigFieldViewModel : INotifyPropertyChanged
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsRequired { get; set; }

    public abstract object? GetValue();
    public abstract void SetValue(object? value);

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class ConfigBooleanFieldViewModel : ConfigFieldViewModel
{
    private bool _value;
    public bool Value
    {
        get => _value;
        set { _value = value; OnPropertyChanged(); }
    }

    public override object? GetValue() => Value;
    public override void SetValue(object? value)
    {
        if (value is bool b) Value = b;
        else if (value is JsonElement el && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False))
            Value = el.GetBoolean();
        else if (value != null && bool.TryParse(value.ToString(), out var parsed))
            Value = parsed;
    }
}

public class ConfigStringFieldViewModel : ConfigFieldViewModel
{
    private string? _value;
    public bool IsNullable { get; init; }
    public string Value
    {
        get => _value ?? string.Empty;
        set { _value = IsNullable && value.Length == 0 ? null : value; OnPropertyChanged(); }
    }

    public override object? GetValue() => IsNullable ? _value : Value;
    public override void SetValue(object? value)
    {
        _value = value switch
        {
            JsonElement el when el.ValueKind == JsonValueKind.String => el.GetString(),
            JsonElement el when el.ValueKind == JsonValueKind.Null => null,
            null => null,
            _ => value.ToString()
        };
        OnPropertyChanged(nameof(Value));
    }
}

public class ConfigEnumFieldViewModel : ConfigFieldViewModel
{
    private string _value = string.Empty;
    public List<string> Options { get; set; } = new();
    public string Value
    {
        get => _value;
        set { _value = value; OnPropertyChanged(); }
    }

    public override object? GetValue() => Value;
    public override void SetValue(object? value)
    {
        Value = value?.ToString() ?? string.Empty;
    }
}

public class ConfigNumberFieldViewModel : ConfigFieldViewModel
{
    private double _value;
    public bool IsInteger { get; set; }
    public double Value
    {
        get => _value;
        set { _value = value; OnPropertyChanged(); }
    }

    public override object? GetValue() => IsInteger ? (object)(long)Math.Round(Value) : Value;
    public override void SetValue(object? value)
    {
        if (value is JsonElement el && el.TryGetDouble(out var d))
        {
            Value = d;
        }
        else if (value != null && double.TryParse(value.ToString(), out var parsed))
        {
            Value = parsed;
        }
    }
}

public class ConfigStringArrayFieldViewModel : ConfigFieldViewModel
{
    public ObservableCollection<string> Items { get; } = new();
    public override object? GetValue() => Items.ToList();
    public override void SetValue(object? value)
    {
        Items.Clear();
        if (value is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                Items.Add(item.GetString() ?? string.Empty);
            }
        }
        else if (value is IEnumerable<string> list)
        {
            foreach (var s in list) Items.Add(s);
        }
    }
}

public class ConfigObjectRowViewModel : INotifyPropertyChanged
{
    internal JsonElement Source { get; set; }
    public ObservableCollection<ConfigFieldViewModel> Fields { get; } = new();

    public Dictionary<string, object?> ToDictionary()
    {
        var dict = ConfigSchemaFormBuilder.CopyProperties(Source);
        foreach (var field in Fields)
            ConfigSchemaFormBuilder.WriteField(dict, field);
        return dict;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class ConfigObjectArrayFieldViewModel : ConfigFieldViewModel
{
    public string ItemSchemaJson { get; set; } = string.Empty;
    public ObservableCollection<ConfigObjectRowViewModel> Rows { get; } = new();

    public ConfigObjectRowViewModel CreateRow() => CreateRow(default);

    private ConfigObjectRowViewModel CreateRow(JsonElement source)
    {
        var row = new ConfigObjectRowViewModel { Source = source.ValueKind == JsonValueKind.Object ? source.Clone() : source };
        if (!string.IsNullOrWhiteSpace(ItemSchemaJson))
        {
            var fields = ConfigSchemaFormBuilder.BuildFieldsFromObjectSchema(ItemSchemaJson);
            foreach (var f in fields)
            {
                if (source.ValueKind == JsonValueKind.Object)
                {
                    if (source.TryGetProperty(f.Key, out var value)) f.SetValue(value);
                }
                else if (f.Key.Equals("id", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(f.GetValue()?.ToString()))
                {
                    f.SetValue("app-" + Guid.NewGuid().ToString("N")[..6]);
                }
                else if (f.Key.Equals("name", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(f.GetValue()?.ToString()))
                {
                    f.SetValue("新应用程序");
                }
                f.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Rows));
                row.Fields.Add(f);
            }
        }
        return row;
    }

    public void AddRow(ConfigObjectRowViewModel row)
    {
        Rows.Add(row);
        OnPropertyChanged(nameof(Rows));
    }

    public void RemoveRow(ConfigObjectRowViewModel row)
    {
        Rows.Remove(row);
        OnPropertyChanged(nameof(Rows));
    }

    public override object? GetValue()
    {
        var list = new List<Dictionary<string, object?>>();
        foreach (var row in Rows)
        {
            list.Add(row.ToDictionary());
        }
        return list;
    }

    public override void SetValue(object? value)
    {
        Rows.Clear();
        if (value is JsonElement el && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    Rows.Add(CreateRow(item));
                }
            }
        }
        OnPropertyChanged(nameof(Rows));
    }
}

public static class ConfigSchemaFormBuilder
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Dictionary<string, string> WellKnownLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["entries"] = "应用白名单列表",
        ["id"] = "应用标识 (ID)",
        ["name"] = "应用显示名称",
        ["executablePath"] = "可执行文件路径 (.exe)",
        ["uri"] = "协议链接 (URI)",
        ["arguments"] = "启动参数",
        ["processName"] = "受控进程名",
        ["yyRoomId"] = "YY 频道/房间号",
        ["yyPath"] = "YY 可执行文件路径 (.exe)",
        ["steamPath"] = "Steam 客户端路径",
        ["steamEntryId"] = "Steam 白名单条目 ID",
        ["gameAppId"] = "游戏 AppID (如 730)",
        ["gameLaunchArgs"] = "游戏启动参数",
        ["gameProcessName"] = "游戏进程名 (如 cs2)",
        ["yyProcessName"] = "YY 进程名 (如 YY)",
        ["enterAudioDevice"] = "进入模式音频设备 (耳机)",
        ["exitAudioDevice"] = "退出模式音频设备 (音响)",
        ["targetVolume"] = "电竞目标音量",
        ["enableOledProtection"] = "启用 OLED 护屏",
        ["idleTimeoutMinutes"] = "空闲触发时间 (分钟)",
        ["intervalMinutes"] = "护屏间隔时间 (分钟)",
        ["durationSeconds"] = "护屏持续时间 (秒)",
        ["preferredOutputDevice"] = "默认主输出音频设备",
        ["preferredInputDevice"] = "默认主输入音频设备",
        ["enableCoverCache"] = "启用媒体封面缓存"
    };

    public static string GetFieldLabel(string key, JsonElement propDef)
    {
        if (propDef.TryGetProperty("title", out var titleProp) && !string.IsNullOrWhiteSpace(titleProp.GetString()))
        {
            return titleProp.GetString()!;
        }

        if (WellKnownLabels.TryGetValue(key, out var label))
        {
            return label;
        }

        return key;
    }

    public static List<ConfigFieldViewModel> BuildForm(string? schemaJson)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            return new List<ConfigFieldViewModel>();
        }

        try
        {
            using var doc = JsonDocument.Parse(schemaJson);
            var root = doc.RootElement;
            return ParseObjectProperties(root);
        }
        catch
        {
            return new List<ConfigFieldViewModel>();
        }
    }

    public static List<ConfigFieldViewModel> BuildFieldsFromObjectSchema(string schemaJson)
    {
        return BuildForm(schemaJson);
    }

    public static string FormToJson(IEnumerable<ConfigFieldViewModel> fields, string? sourceJson = null)
    {
        using var source = string.IsNullOrWhiteSpace(sourceJson) ? null : JsonDocument.Parse(sourceJson);
        var dict = CopyProperties(source?.RootElement ?? default);
        foreach (var field in fields)
            WriteField(dict, field);
        return JsonSerializer.Serialize(dict, IndentedJsonOptions);
    }

    internal static Dictionary<string, object?> CopyProperties(JsonElement source)
    {
        var dict = new Dictionary<string, object?>();
        if (source.ValueKind == JsonValueKind.Object)
            foreach (var property in source.EnumerateObject())
                dict[property.Name] = property.Value;
        return dict;
    }

    internal static void WriteField(Dictionary<string, object?> target, ConfigFieldViewModel field)
    {
        var value = field.GetValue();
        if (value != null || field.IsRequired || target.ContainsKey(field.Key))
            target[field.Key] = value;
    }

    public static void PopulateFormFromJson(IEnumerable<ConfigFieldViewModel> fields, string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            foreach (var field in fields)
            {
                if (root.TryGetProperty(field.Key, out var prop))
                {
                    field.SetValue(prop);
                }
            }
        }
        catch { }
    }

    public static string BuildDefaultJson(string? schemaJson)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            return "{\n}";
        }

        var fields = BuildForm(schemaJson);
        if (fields.Count == 0)
        {
            return "{\n}";
        }

        return FormToJson(fields);
    }

    private static List<ConfigFieldViewModel> ParseObjectProperties(JsonElement objectSchema)
    {
        var result = new List<ConfigFieldViewModel>();
        if (!objectSchema.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        var requiredKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (objectSchema.TryGetProperty("required", out var reqArray) && reqArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in reqArray.EnumerateArray())
            {
                var s = r.GetString();
                if (!string.IsNullOrWhiteSpace(s)) requiredKeys.Add(s);
            }
        }

        foreach (var prop in props.EnumerateObject())
        {
            var key = prop.Name;
            var def = prop.Value;
            var label = GetFieldLabel(key, def);
            string? description = def.TryGetProperty("description", out var descProp) ? descProp.GetString() : null;
            bool isRequired = requiredKeys.Contains(key);

            string typeName = "string";
            var nullable = false;
            if (def.TryGetProperty("type", out var typeProp))
            {
                if (typeProp.ValueKind == JsonValueKind.String)
                {
                    typeName = typeProp.GetString() ?? "string";
                }
                else if (typeProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in typeProp.EnumerateArray())
                    {
                        if (t.GetString() is not { } type) continue;
                        if (type == "null") nullable = true;
                        else typeName = type;
                    }
                }
            }

            ConfigFieldViewModel? field = null;

            switch (typeName.ToLowerInvariant())
            {
                case "boolean":
                {
                    var boolField = new ConfigBooleanFieldViewModel
                    {
                        Key = key,
                        Label = label,
                        Description = description,
                        IsRequired = isRequired
                    };
                    if (def.TryGetProperty("default", out var defVal) && (defVal.ValueKind == JsonValueKind.True || defVal.ValueKind == JsonValueKind.False))
                    {
                        boolField.Value = defVal.GetBoolean();
                    }
                    field = boolField;
                    break;
                }
                case "integer":
                case "number":
                {
                    var numField = new ConfigNumberFieldViewModel
                    {
                        Key = key,
                        Label = label,
                        Description = description,
                        IsRequired = isRequired,
                        IsInteger = string.Equals(typeName, "integer", StringComparison.OrdinalIgnoreCase)
                    };
                    if (def.TryGetProperty("default", out var defVal) && defVal.TryGetDouble(out var d))
                    {
                        numField.Value = d;
                    }
                    field = numField;
                    break;
                }
                case "array":
                {
                    if (def.TryGetProperty("items", out var itemsDef))
                    {
                        string itemType = "string";
                        if (itemsDef.TryGetProperty("type", out var itProp))
                        {
                            itemType = itProp.GetString() ?? "string";
                        }

                        if (string.Equals(itemType, "object", StringComparison.OrdinalIgnoreCase))
                        {
                            var objArrField = new ConfigObjectArrayFieldViewModel
                            {
                                Key = key,
                                Label = label,
                                Description = description,
                                IsRequired = isRequired,
                                ItemSchemaJson = itemsDef.GetRawText()
                            };
                            field = objArrField;
                        }
                        else if (string.Equals(itemType, "string", StringComparison.OrdinalIgnoreCase))
                        {
                            var strArrField = new ConfigStringArrayFieldViewModel
                            {
                                Key = key,
                                Label = label,
                                Description = description,
                                IsRequired = isRequired
                            };
                            field = strArrField;
                        }
                    }
                    break;
                }
                default: // string
                {
                    if (def.TryGetProperty("enum", out var enumProp) && enumProp.ValueKind == JsonValueKind.Array)
                    {
                        var enumOptions = new List<string>();
                        foreach (var opt in enumProp.EnumerateArray())
                        {
                            var os = opt.GetString();
                            if (os != null) enumOptions.Add(os);
                        }
                        var enumField = new ConfigEnumFieldViewModel
                        {
                            Key = key,
                            Label = label,
                            Description = description,
                            IsRequired = isRequired,
                            Options = enumOptions
                        };
                        if (def.TryGetProperty("default", out var defVal))
                        {
                            enumField.Value = defVal.GetString() ?? string.Empty;
                        }
                        else if (enumOptions.Count > 0)
                        {
                            enumField.Value = enumOptions[0];
                        }
                        field = enumField;
                    }
                    else
                    {
                        var strField = new ConfigStringFieldViewModel
                        {
                            Key = key,
                            Label = label,
                            Description = description,
                            IsRequired = isRequired,
                            IsNullable = nullable
                        };
                        if (def.TryGetProperty("default", out var defVal))
                            strField.SetValue(defVal);
                        field = strField;
                    }
                    break;
                }
            }

            if (field != null)
            {
                if (field is ConfigObjectArrayFieldViewModel or ConfigStringArrayFieldViewModel &&
                    def.TryGetProperty("default", out var defaultArray))
                    field.SetValue(defaultArray);
                result.Add(field);
            }
        }

        return result;
    }
}
