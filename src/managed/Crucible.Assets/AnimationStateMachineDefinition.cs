using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets.Importers;

namespace Crucible.Assets;

/// <summary>
/// An animation state machine as its <c>.cranimstates</c> has it (ADRs 0081,
/// 0165), for editing: its parameters, states, start, and transitions, read
/// leniently (a state without its clip yet is kept as it is) and written
/// back as the importer reads it. <see cref="Problem"/> asks the importer
/// what's wrong with it, if anything, so the editor says what the import
/// would.
/// </summary>
/// <remarks>
/// States and parameters are named, and transitions and blend spaces refer
/// to them by name, so renaming one renames its uses (<see cref="RenameState"/>,
/// <see cref="RenameParameter"/>).
/// </remarks>
public sealed class AnimationStateMachineDefinition
{
    /// <summary>A parameter gameplay sets: a Float, a Bool, or a Trigger, with the value it starts at (a Bool's or Trigger's 0 or 1).</summary>
    public sealed class Parameter
    {
        public string Name { get; set; } = "";
        public ParameterType Type { get; set; }
        public float Default { get; set; }
    }

    /// <summary>A clip in a blend space, and where it sits on its parameter.</summary>
    public sealed class BlendClip
    {
        public AssetId Clip { get; set; }
        public float At { get; set; }
    }

    /// <summary>A state: one clip, or a 1D blend space of clips by a Float (<see cref="BlendParameter"/> set).</summary>
    public sealed class State
    {
        public string Name { get; set; } = "";

        /// <summary>The clip it plays; none while it's a blend space, or before one is chosen.</summary>
        public AssetId Clip { get; set; }

        /// <summary>The Float it blends by; null when it plays one clip.</summary>
        public string? BlendParameter { get; set; }

        public List<BlendClip> BlendClips { get; } = [];

        public float Speed { get; set; } = 1;
        public bool Loop { get; set; } = true;

        public bool IsBlend => BlendParameter is not null;
    }

    /// <summary>A condition on a transition: a Float above or below a value, a Bool equal or not, or a Trigger set.</summary>
    public sealed class Condition
    {
        public string Parameter { get; set; } = "";

        /// <summary>">" or "&lt;" for a Float, "==" or "!=" for a Bool, "" for a Trigger.</summary>
        public string Op { get; set; } = "";

        /// <summary>A Float's value, or a Bool's 0 or 1.</summary>
        public float Value { get; set; }
    }

    /// <summary>A transition, from a state or (<see cref="From"/> null) from any state.</summary>
    public sealed class Transition
    {
        public string? From { get; set; }
        public string To { get; set; } = "";

        /// <summary>Its crossfade, in seconds.</summary>
        public float Blend { get; set; }

        /// <summary>The share of its state it waits for, 0 to 1; null for none.</summary>
        public float? ExitTime { get; set; }

        public List<Condition> Conditions { get; } = [];
    }

    public List<Parameter> Parameters { get; } = [];
    public List<State> States { get; } = [];

    /// <summary>The state it starts in, by name; empty for the first.</summary>
    public string Start { get; set; } = "";

    public List<Transition> Transitions { get; } = [];

    /// <summary>The state it starts in: <see cref="Start"/>, or the first.</summary>
    public string StartState => Start.Length > 0 ? Start : States.Count > 0 ? States[0].Name : "";

    /// <summary>A parameter by name; null if there's none.</summary>
    public Parameter? FindParameter(string name) => Parameters.Find(parameter => parameter.Name == name);

    /// <summary>A state by name; null if there's none.</summary>
    public State? FindState(string name) => States.Find(state => state.Name == name);

    /// <summary>Reads a <c>.cranimstates</c>; throws <see cref="JsonException"/> if it isn't JSON of an object.</summary>
    public static AnimationStateMachineDefinition Parse(string json)
    {
        JsonObject root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("a state machine is an object");
        AnimationStateMachineDefinition machine = new();
        foreach (JsonObject parameter in Objects(root["Parameters"]))
        {
            ParameterType type = Text(parameter["Type"]) switch
            {
                "Bool" => ParameterType.Bool,
                "Trigger" => ParameterType.Trigger,
                _ => ParameterType.Float,
            };
            machine.Parameters.Add(new Parameter
            {
                Name = Text(parameter["Name"]),
                Type = type,
                Default = type == ParameterType.Float ? Number(parameter["Default"], 0) : Flag(parameter["Default"]) ? 1 : 0,
            });
        }
        foreach (JsonObject state in Objects(root["States"]))
        {
            State read = new()
            {
                Name = Text(state["Name"]),
                Clip = Id(state["Clip"]),
                Speed = Number(state["Speed"], 1),
                Loop = state["Loop"] is not JsonValue loop || !loop.TryGetValue(out bool loops) || loops,
            };
            if (state["Blend"] is JsonObject blend)
            {
                read.BlendParameter = blend["Parameters"] is JsonArray by && by.Count > 0 ? Text(by[0]) : "";
                foreach (JsonObject clip in Objects(blend["Clips"]))
                {
                    read.BlendClips.Add(new BlendClip
                    {
                        Clip = Id(clip["Clip"]),
                        At = clip["At"] is JsonArray at && at.Count > 0 ? Number(at[0], 0) : 0,
                    });
                }
            }
            machine.States.Add(read);
        }
        machine.Start = Text(root["Start"]);
        foreach (JsonObject transition in Objects(root["Transitions"]))
        {
            bool any = transition["Any"] is JsonValue anyValue && anyValue.TryGetValue(out bool isAny) && isAny;
            Transition read = new()
            {
                From = any ? null : Text(transition["From"]),
                To = Text(transition["To"]),
                Blend = Number(transition["Blend"], 0),
                ExitTime = transition["ExitTime"] is JsonValue exit && exit.TryGetValue(out double share) ? (float)share : null,
            };
            foreach (JsonObject condition in Objects(transition["Conditions"]))
            {
                JsonNode? value = condition["Value"];
                read.Conditions.Add(new Condition
                {
                    Parameter = Text(condition["Parameter"]),
                    Op = Text(condition["Op"]),
                    Value = value is JsonValue flag && flag.TryGetValue(out bool set) ? set ? 1 : 0 : Number(value, 0),
                });
            }
            machine.Transitions.Add(read);
        }
        return machine;
    }

    /// <summary>The file's JSON, as the importer reads it: defaults left out, its parameters' kinds deciding how values are written.</summary>
    public string ToJson()
    {
        using MemoryStream stream = new();
        // Relaxed escaping: conditions' ">" and "<" stay as they are, for reading by hand (it's never HTML).
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions
               {
                   Indented = true,
                   NewLine = "\n",
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
               }))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("Parameters");
            foreach (Parameter parameter in Parameters)
            {
                writer.WriteStartObject();
                writer.WriteString("Name", parameter.Name);
                writer.WriteString("Type", parameter.Type.ToString());
                if (parameter.Type == ParameterType.Float)
                {
                    writer.WriteNumber("Default", parameter.Default);
                }
                else if (parameter.Type == ParameterType.Bool)
                {
                    writer.WriteBoolean("Default", parameter.Default != 0);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("States");
            foreach (State state in States)
            {
                writer.WriteStartObject();
                writer.WriteString("Name", state.Name);
                if (state.BlendParameter is { } by)
                {
                    writer.WriteStartObject("Blend");
                    writer.WriteStartArray("Parameters");
                    writer.WriteStringValue(by);
                    writer.WriteEndArray();
                    writer.WriteStartArray("Clips");
                    foreach (BlendClip clip in state.BlendClips)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("Clip", clip.Clip.IsNone ? "" : clip.Clip.ToString());
                        writer.WriteStartArray("At");
                        writer.WriteNumberValue(clip.At);
                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                else
                {
                    writer.WriteString("Clip", state.Clip.IsNone ? "" : state.Clip.ToString());
                }
                if (state.Speed != 1)
                {
                    writer.WriteNumber("Speed", state.Speed);
                }
                if (!state.Loop)
                {
                    writer.WriteBoolean("Loop", false);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (Start.Length > 0)
            {
                writer.WriteString("Start", Start);
            }
            writer.WriteStartArray("Transitions");
            foreach (Transition transition in Transitions)
            {
                writer.WriteStartObject();
                if (transition.From is { } from)
                {
                    writer.WriteString("From", from);
                }
                else
                {
                    writer.WriteBoolean("Any", true);
                }
                writer.WriteString("To", transition.To);
                if (transition.Blend > 0)
                {
                    writer.WriteNumber("Blend", transition.Blend);
                }
                if (transition.ExitTime is { } exit)
                {
                    writer.WriteNumber("ExitTime", exit);
                }
                if (transition.Conditions.Count > 0)
                {
                    writer.WriteStartArray("Conditions");
                    foreach (Condition condition in transition.Conditions)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("Parameter", condition.Parameter);
                        switch (FindParameter(condition.Parameter)?.Type)
                        {
                        case ParameterType.Trigger:
                            break;
                        case ParameterType.Bool:
                            writer.WriteString("Op", condition.Op);
                            writer.WriteBoolean("Value", condition.Value != 0);
                            break;
                        default:
                            writer.WriteString("Op", condition.Op);
                            writer.WriteNumber("Value", condition.Value);
                            break;
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>What the import would say is wrong with it; null if it would import.</summary>
    public string? Problem()
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(ToJson());
            foreach (var _ in AnimationStateMachineImporter.Build(document.RootElement))
            {
            }
            return null;
        }
        catch (InvalidDataException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>Renames a state, and its uses: the start, and transitions from and to it. False if the name is taken or empty.</summary>
    public bool RenameState(string from, string to)
    {
        if (to.Length == 0 || FindState(from) is not { } state || (from != to && FindState(to) is not null))
        {
            return false;
        }
        state.Name = to;
        Start = Start == from ? to : Start;
        foreach (Transition transition in Transitions)
        {
            transition.From = transition.From == from ? to : transition.From;
            transition.To = transition.To == from ? to : transition.To;
        }
        return true;
    }

    /// <summary>Renames a parameter, and its uses: blend spaces and conditions. False if the name is taken or empty.</summary>
    public bool RenameParameter(string from, string to)
    {
        if (to.Length == 0 || FindParameter(from) is not { } parameter || (from != to && FindParameter(to) is not null))
        {
            return false;
        }
        parameter.Name = to;
        foreach (State state in States.Where(state => state.BlendParameter == from))
        {
            state.BlendParameter = to;
        }
        foreach (Condition condition in Transitions.SelectMany(transition => transition.Conditions).Where(condition => condition.Parameter == from))
        {
            condition.Parameter = to;
        }
        return true;
    }

    /// <summary>Removes a state and the transitions from and to it; the start moves to the first state if it was this one.</summary>
    public void RemoveState(string name)
    {
        States.RemoveAll(state => state.Name == name);
        Transitions.RemoveAll(transition => transition.From == name || transition.To == name);
        Start = Start == name ? "" : Start;
    }

    /// <summary>A name not taken yet: <paramref name="wanted"/>, else it with a number after.</summary>
    public static string Unused(string wanted, Func<string, bool> taken)
    {
        if (!taken(wanted))
        {
            return wanted;
        }
        for (int number = 2; ; ++number)
        {
            string name = $"{wanted} {number.ToString(CultureInfo.InvariantCulture)}";
            if (!taken(name))
            {
                return name;
            }
        }
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node is JsonArray array ? array.OfType<JsonObject>() : [];

    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : "";

    private static float Number(JsonNode? node, float fallback) =>
        node is JsonValue value && value.TryGetValue(out double number) ? (float)number : fallback;

    private static bool Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;

    private static AssetId Id(JsonNode? node) => AssetId.TryParse(Text(node), out AssetId id) ? id : AssetId.None;
}
