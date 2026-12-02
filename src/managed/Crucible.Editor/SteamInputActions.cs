using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Crucible.Editor;

/// <summary>
/// Steam Input's in-game actions file (ADR 0145), <c>game_actions_&lt;AppId&gt;.vdf</c>,
/// written from a game's input asset (.crinput): each set an action set,
/// each action by its name, so Steam Input drives the same actions. A
/// Digital action is a button, an Axis an analog trigger (0 to 1), a Vector
/// a stick moving like a joystick, or like a mouse when the asset binds it
/// to the mouse's motion (a camera's Look). Titles are the names, in English.
/// </summary>
public static class SteamInputActions
{
    /// <summary>The file's text (Valve's KeyValues), for the game named <paramref name="title"/>; throws <see cref="InvalidDataException"/> for an asset it can't read.</summary>
    public static string Write(ReadOnlySpan<byte> inputAsset, string title)
    {
        JsonObject asset = JsonNode.Parse(inputAsset.ToArray(), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })
            as JsonObject ?? throw new InvalidDataException("it isn't an input asset (a JSON object)");
        StringBuilder text = new();
        SortedDictionary<string, string> english = new(StringComparer.Ordinal) { ["title"] = title, ["description"] = $"{title}'s actions" };
        text.Append("\"In Game Actions\"\n{\n\t\"actions\"\n\t{\n");
        foreach (JsonObject set in (asset["Sets"] as JsonArray ?? []).OfType<JsonObject>())
        {
            string setName = Name(set, "a set");
            english[$"Set_{setName}"] = setName;
            List<(string Name, string Group, bool Mouse)> actions = [];
            foreach (JsonObject action in (set["Actions"] as JsonArray ?? []).OfType<JsonObject>())
            {
                string name = Name(action, $"an action in {setName}");
                string kind = action["Kind"]?.GetValue<string>() ?? "Digital";
                bool mouse = (action["Bindings"] as JsonArray ?? []).OfType<JsonObject>().Any(binding => binding.ContainsKey("Mouse"));
                actions.Add((name, kind switch
                {
                    "Vector" => "StickPadGyro",
                    "Axis" => "AnalogTrigger",
                    "Digital" => "Button",
                    _ => throw new InvalidDataException($"{name}'s kind, {kind}, isn't Digital, Axis, or Vector"),
                }, mouse));
                english[$"Action_{name}"] = name;
            }
            text.Append($"\t\t\"{setName}\"\n\t\t{{\n\t\t\t\"title\"\t\t\"#Set_{setName}\"\n");
            foreach (string group in (string[])["StickPadGyro", "AnalogTrigger", "Button"])
            {
                (string Name, string Group, bool Mouse)[] inGroup = [.. actions.Where(action => action.Group == group)];
                if (inGroup.Length == 0)
                {
                    continue;
                }
                text.Append($"\t\t\t\"{group}\"\n\t\t\t{{\n");
                foreach ((string name, _, bool mouse) in inGroup)
                {
                    if (group == "StickPadGyro")
                    {
                        text.Append($"\t\t\t\t\"{name}\"\n\t\t\t\t{{\n\t\t\t\t\t\"title\"\t\t\"#Action_{name}\"\n" +
                                    $"\t\t\t\t\t\"input_mode\"\t\t\"{(mouse ? "absolute_mouse" : "joystick_move")}\"\n\t\t\t\t}}\n");
                    }
                    else
                    {
                        text.Append($"\t\t\t\t\"{name}\"\t\t\"#Action_{name}\"\n");
                    }
                }
                text.Append("\t\t\t}\n");
            }
            text.Append("\t\t}\n");
        }
        text.Append("\t}\n\t\"localization\"\n\t{\n\t\t\"english\"\n\t\t{\n");
        foreach ((string key, string value) in english)
        {
            text.Append($"\t\t\t\"{key}\"\t\t\"{value}\"\n");
        }
        text.Append("\t\t}\n\t}\n}\n");
        return text.ToString();
    }

    // A name as Steam keys it: letters, digits, and _, as the asset's names are.
    private static string Name(JsonObject node, string what)
    {
        string name = node["Name"]?.GetValue<string>() ?? "";
        return name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? name
            : throw new InvalidDataException($"{what} is named \"{name}\": Steam Input takes letters, digits, and _");
    }
}
