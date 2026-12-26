using System.Buffers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Assets;

/// <summary>
/// Marks a plugin's or the game's settings (ADR 0186): a partial struct whose
/// public fields, with a component's hints, the Project Settings window shows
/// under <paramref name="name"/>. Its values are the project file's, reach a
/// packaged game, and are read with <see cref="ProjectSettings.Get{T}"/>. It
/// needs no <see cref="SerializedAttribute"/>. Starting values are its
/// parameterless constructor's.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class ProjectSettingsAttribute(string name) : Attribute
{
    /// <summary>The section's name, in the window and the project file.</summary>
    public string Name { get; } = name;
}

/// <summary>
/// The project's settings that plugins and the game's own code declare (ADR
/// 0186). They don't change while a game runs, so a system reads them once,
/// as it starts; the editor's <c>EditorContext.SettingsChanged</c> says when
/// they do there.
/// </summary>
public static class ProjectSettings
{
    /// <summary>
    /// The project's values for <typeparamref name="T"/>, each its starting
    /// one where the project sets none. A value the type can't hold is an
    /// error in the log, and all of them are the starting ones.
    /// </summary>
    public static T Get<T>() where T : struct, IJsonSerialized<T>
    {
        Read<T> read = Read<T>.Last;
        RuntimeSettings settings = RuntimeSettings.Current;
        if (read.From != settings.Settings)
        {
            string section = SectionOf(typeof(T));
            T value = new();
            if (settings.Settings.Of(section) is { } saved)
            {
                try
                {
                    Utf8JsonReader reader = new(ComponentDiff.ToBytes(saved));
                    reader.Read();
                    value = T.ReadJson(ref reader);
                }
                catch (JsonException exception)
                {
                    Diagnostics.Log.Error($"The settings for {section} can't be read, so its starting values are used: {Problem(exception)}");
                }
            }
            Read<T>.Last = read = new Read<T>(settings.Settings, value);
        }
        return read.Value;
    }

    internal static string SectionOf(Type type) =>
        type.GetCustomAttribute<ProjectSettingsAttribute>()?.Name
        ?? throw new InvalidOperationException($"{type.FullName} isn't marked [ProjectSettings]");

    // "TrampleDistance: expected a number", of the reader's
    // "FoliageSettings.TrampleDistance: expected a number, found a string (at byte 19)":
    // the byte is of the section alone, not of a file.
    internal static string Problem(JsonException exception)
    {
        string text = exception.Message;
        int colon = text.IndexOf(':'), dot = text.IndexOf('.');
        if (dot >= 0 && dot < colon)
        {
            text = text[(dot + 1)..];
        }
        int end = text.IndexOf(", found ", StringComparison.Ordinal);
        end = end >= 0 ? end : text.LastIndexOf(" (at byte ", StringComparison.Ordinal);
        return end >= 0 ? text[..end] : text;
    }

    // A type's values as last read, and the settings they're of: read again
    // once others are installed.
    private sealed record Read<T>(SettingsValues? From, T Value) where T : struct
    {
        public static volatile Read<T> Last = new(null, default);
    }
}

/// <summary>
/// The values set in a project's settings (ADR 0186), by section, as the
/// project file holds them: only those that differ from the starting ones,
/// and those of plugins the project no longer uses.
/// </summary>
public sealed class SettingsValues : IJsonSerialized<SettingsValues>
{
    private readonly SortedDictionary<string, JsonObject> _sections = new(StringComparer.Ordinal);

    /// <summary>The sections with any.</summary>
    internal IEnumerable<string> Sections => _sections.Keys;

    /// <summary>A section's values, or null for none; not to be changed.</summary>
    internal JsonObject? Of(string section) => _sections.GetValueOrDefault(section);

    /// <summary>These with a section's values replaced; none, or null, takes the section out.</summary>
    internal SettingsValues With(string section, JsonObject? values)
    {
        SettingsValues changed = new();
        foreach ((string name, JsonObject kept) in _sections)
        {
            changed._sections[name] = kept;
        }
        changed._sections.Remove(section);
        if (values is { Count: > 0 })
        {
            changed._sections[section] = (JsonObject)values.DeepClone();
        }
        return changed;
    }

    /// <summary>A section's every value, those not set at the type's starting ones.</summary>
    internal static JsonObject Full<T>(JsonObject? set) where T : struct, IJsonSerialized<T>
    {
        T value = new();
        if (set is not null)
        {
            Utf8JsonReader reader = new(ComponentDiff.ToBytes(set));
            reader.Read();
            value = T.ReadJson(ref reader);
        }
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            T.WriteJson(writer, value);
        }
        return (JsonObject)JsonNode.Parse(buffer.WrittenSpan)!;
    }

    /// <summary>What's kept of a section's every value: those that differ from the starting ones, and the version if any do.</summary>
    internal static JsonObject? Differing(JsonObject starting, JsonObject values)
    {
        if (!ComponentDiff.TryDiff(starting, values, out JsonNode? difference))
        {
            return null;
        }
        JsonObject kept = (JsonObject)difference!;
        if (values[JsonValues.VersionProperty] is { } version)
        {
            kept.Insert(0, JsonValues.VersionProperty, version.DeepClone());
        }
        return kept;
    }

    public static IReadOnlyList<SerializedField> SerializedFields { get; } = [];

    public static void WriteJson(Utf8JsonWriter writer, in SettingsValues value)
    {
        writer.WriteStartObject();
        foreach ((string section, JsonObject values) in value._sections)
        {
            writer.WritePropertyName(section);
            values.WriteTo(writer);
        }
        writer.WriteEndObject();
    }

    public static SettingsValues ReadJson(ref Utf8JsonReader reader)
    {
        JsonValues.Expect(reader, JsonTokenType.StartObject, "an object of settings");
        SettingsValues result = new();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string section = reader.GetString()!;
            reader.Read();
            JsonValues.Expect(reader, JsonTokenType.StartObject, $"the settings of {section}");
            result._sections[section] = (JsonObject)JsonNode.Parse(ref reader)!;
        }
        return result;
    }
}
