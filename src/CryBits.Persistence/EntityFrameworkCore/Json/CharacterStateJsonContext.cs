using System.Text.Json.Serialization;

namespace CryBits.Persistence.EntityFrameworkCore.Json;

/// <summary>
/// The source-generated serializer for the durable character document.
/// </summary>
/// <remarks>
/// Generation keeps the runtime free of reflection-based serialization and makes a trimmed or AOT host
/// safe. /// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    WriteIndented = false)]
[JsonSerializable(typeof(CharacterStateDocument))]
internal sealed partial class CharacterStateJsonContext : JsonSerializerContext;
