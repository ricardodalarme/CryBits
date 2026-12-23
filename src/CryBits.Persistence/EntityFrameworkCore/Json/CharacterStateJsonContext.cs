using System.Text.Json.Serialization;

namespace CryBits.Persistence.EntityFrameworkCore.Json;

/// <summary>
/// The source-generated serializer for the durable character document.
/// </summary>
/// <remarks>
/// Generation keeps the runtime free of reflection-based serialization and makes a trimmed or AOT host
/// safe. Extend this context with a new document version rather than editing a shipped one.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    WriteIndented = false)]
[JsonSerializable(typeof(CharacterStateDocumentV1))]
[JsonSerializable(typeof(CharacterStateDocumentV2))]
[JsonSerializable(typeof(CharacterStateDocumentV3))]
[JsonSerializable(typeof(CharacterStateDocumentV4))]
[JsonSerializable(typeof(CharacterStateDocumentV5))]
internal sealed partial class CharacterStateJsonContext : JsonSerializerContext;
