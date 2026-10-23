namespace CryBits.Protocol.Schema.Model;

/// <summary>
/// The stable diagnostic codes emitted by the schema lexer, parser, and validator.
/// Codes are part of the public contract: do not rename or reuse them.
/// </summary>
public static class SchemaDiagnosticCodes
{
    /// <summary>A character that cannot start any token was found.</summary>
    public const string LexUnexpectedCharacter = "schema.lex.unexpected_character";

    /// <summary>A <c>/*</c> block comment was not terminated before end of file.</summary>
    public const string LexUnterminatedComment = "schema.lex.unterminated_block_comment";

    /// <summary>A numeric literal does not fit in a signed 64-bit integer.</summary>
    public const string LexNumberTooLarge = "schema.lex.number_too_large";

    /// <summary>A token was found where the grammar does not allow it.</summary>
    public const string ParseUnexpectedToken = "schema.parse.unexpected_token";

    /// <summary>A specific token was required and a different token was found.</summary>
    public const string ParseExpectedToken = "schema.parse.expected_token";

    /// <summary>An identifier was required and a different token was found.</summary>
    public const string ParseExpectedIdentifier = "schema.parse.expected_identifier";

    /// <summary>A numeric literal was required and a different token was found.</summary>
    public const string ParseExpectedNumber = "schema.parse.expected_number";

    /// <summary>A type reference was required and a different token was found.</summary>
    public const string ParseExpectedType = "schema.parse.expected_type";

    /// <summary>An unknown declaration keyword was found.</summary>
    public const string ParseUnknownDeclaration = "schema.parse.unknown_declaration";

    /// <summary>A <c>package</c> clause appeared after the first declaration.</summary>
    public const string ParseMisplacedPackage = "schema.parse.misplaced_package";

    /// <summary>A numeric literal does not fit in a signed 32-bit integer.</summary>
    public const string ParseNumberOutOfRange = "schema.parse.number_out_of_range";

    /// <summary>A declaration header contains an unknown key.</summary>
    public const string ParseUnknownHeaderKey = "schema.parse.unknown_header_key";

    /// <summary>A declaration header repeats a key.</summary>
    public const string ParseDuplicateHeaderKey = "schema.parse.duplicate_header_key";

    /// <summary>A field default is neither a number nor a boolean literal.</summary>
    public const string ParseInvalidDefaultValue = "schema.parse.invalid_default_value";

    /// <summary>A generic argument list was applied to a non-generic type name.</summary>
    public const string ParseUnknownGenericType = "schema.parse.unknown_generic_type";

    /// <summary>An <c>asset_id</c> type was given generic arguments.</summary>
    public const string ParseUnexpectedGenericArguments = "schema.parse.unexpected_generic_arguments";

    /// <summary>
    /// A declaration name uses a grammar keyword, a primitive type name, or another
    /// reserved word.
    /// </summary>
    public const string ParseReservedName = "schema.parse.reserved_name";

    /// <summary>A message channel name is not one of the four channel kinds.</summary>
    public const string ChannelInvalid = "schema.channel.invalid";

    /// <summary>A component flag name is not one of the three flag kinds.</summary>
    public const string FlagInvalid = "schema.flag.invalid";

    /// <summary>A component flag was listed more than once.</summary>
    public const string FlagDuplicate = "schema.flag.duplicate";

    /// <summary>
    /// A component combines <c>server_only</c> with <c>replicated</c>.
    /// <c>server_only</c> implies the component is not replicated.
    /// </summary>
    public const string FlagConflict = "schema.flag.conflict";

    /// <summary>Two declarations share a name.</summary>
    public const string DuplicateDeclarationName = "schema.duplicate.declaration_name";

    /// <summary>Two messages, commands, or events share a wire id.</summary>
    public const string DuplicateWireId = "schema.duplicate.wire_id";

    /// <summary>Two components share a component id.</summary>
    public const string DuplicateComponentId = "schema.duplicate.component_id";

    /// <summary>Two fields of one declaration share an id.</summary>
    public const string DuplicateFieldId = "schema.duplicate.field_id";

    /// <summary>Two fields of one declaration share a name.</summary>
    public const string DuplicateFieldName = "schema.duplicate.field_name";

    /// <summary>Two members of one enum share a name.</summary>
    public const string DuplicateEnumMemberName = "schema.duplicate.enum_member_name";

    /// <summary>
    /// An enum member uses <c>value__</c>, the name the C# compiler reserves for the
    /// synthesized backing field of an enum (CS0076).
    /// </summary>
    public const string EnumMemberNameReserved = "schema.enum.member_name_reserved";

    /// <summary>An id is zero.</summary>
    public const string IdZero = "schema.id.zero";

    /// <summary>A message, command, or event declaration has no id.</summary>
    public const string IdMissing = "schema.id.missing";

    /// <summary>A wire id is outside <c>1..65535</c>.</summary>
    public const string IdWireOutOfRange = "schema.id.wire_out_of_range";

    /// <summary>A component id is outside <c>1..65535</c>.</summary>
    public const string IdComponentOutOfRange = "schema.id.component_out_of_range";

    /// <summary>A field id is outside <c>1..536870911</c>.</summary>
    public const string IdFieldOutOfRange = "schema.id.field_out_of_range";

    /// <summary>A named type does not resolve to a declared enum or struct.</summary>
    public const string TypeUnknownNamedType = "schema.type.unknown_named_type";

    /// <summary>
    /// Structs reference each other by value in a cycle, so no finite wire layout
    /// exists.
    /// </summary>
    public const string TypeRecursiveStruct = "schema.type.recursive_struct";

    /// <summary>An array length is outside <c>1..65535</c>.</summary>
    public const string TypeArrayLengthOutOfRange = "schema.type.array_length_out_of_range";

    /// <summary>A fixed string length is outside <c>1..4096</c>.</summary>
    public const string TypeFixedStringLengthOutOfRange = "schema.type.fixed_string_length_out_of_range";

    /// <summary>An <c>optional</c> directly wraps another <c>optional</c>.</summary>
    public const string TypeOptionalOfOptional = "schema.type.optional_of_optional";

    /// <summary>An <c>array</c> directly wraps another <c>array</c>.</summary>
    public const string TypeArrayOfArray = "schema.type.array_of_array";

    /// <summary>
    /// An <c>array</c> is reachable inside another array through <c>optional</c>. An
    /// optional array element has no fixed wire size, so nesting an array under an
    /// array only through <c>optional</c> is rejected (for example
    /// <c>array&lt;optional&lt;array&lt;u8, 2&gt;&gt;, 3&gt;</c>).
    /// </summary>
    public const string TypeArrayThroughOptional = "schema.type.array_through_optional";

    /// <summary>A type reference is nested deeper than <see cref="SchemaLimits.TypeNestingMax"/>.</summary>
    public const string TypeNestingTooDeep = "schema.type.nesting_too_deep";

    /// <summary>A field default value is not representable by the field type.</summary>
    public const string FieldInvalidDefault = "schema.field.invalid_default";

    /// <summary>A reserved range starts after it ends.</summary>
    public const string ReservedInvalidRange = "schema.reserved.invalid_range";

    /// <summary>A reserved range falls outside the field id space.</summary>
    public const string ReservedOutOfBounds = "schema.reserved.out_of_bounds";

    /// <summary>Two reserved ranges overlap.</summary>
    public const string ReservedOverlap = "schema.reserved.overlap";

    /// <summary>A reserved range covers an id declared by a field.</summary>
    public const string ReservedFieldOverlap = "schema.reserved.field_overlap";
}
