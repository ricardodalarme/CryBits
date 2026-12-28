using System.Text.Json;
using System.Text.Json.Nodes;

namespace CryBits.Gameplay.Shared.Components;

// Reading for the saved forms: anything missing or of the wrong kind is unreadable, never a default.
internal static class SavedJson
{
    public static JsonObject Object(string data) =>
        JsonNode.Parse(data) as JsonObject ?? throw new JsonException("The saved section is not an object.");

    public static JsonObject Child(JsonObject parent, string name) =>
        parent[name] as JsonObject ?? throw new JsonException($"The saved section has no object '{name}'.");

    public static IEnumerable<JsonObject> Objects(JsonObject parent, string name) =>
        (parent[name] as JsonArray ?? throw new JsonException($"The saved section has no list '{name}'.")).Select(
            static item => item as JsonObject ?? throw new JsonException("A saved entry is not an object.")
        );

    public static T Number<T>(JsonObject parent, string name) => Value<T>(parent, name);

    public static string Text(JsonObject parent, string name) => Value<string>(parent, name);

    public static bool Flag(JsonObject parent, string name) => Value<bool>(parent, name);

    private static T Value<T>(JsonObject parent, string name) =>
        parent[name] is JsonValue value && value.TryGetValue<T>(out var read)
            ? read
            : throw new JsonException($"The saved section has no '{name}'.");
}
