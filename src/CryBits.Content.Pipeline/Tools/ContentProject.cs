using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Pipeline.Assets;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>
/// One open game project edited through typed workspace operations.
/// </summary>
/// <remarks>
/// <para>
/// The project holds the same immutable base snapshot, <see cref="ProjectSession"/> edit overlay,
/// validation, and folder save the editor uses. Each tool operation is a group of workspace edits;
/// groups are replayed from the base snapshot so undo removes a whole group (for example a map and its
/// localized name) as one step.
/// </para>
/// <para>
/// A draft with blocking validation errors stays in memory and is not written to the project folder.
/// Fixing the error and applying the next edit saves the whole valid draft, while undo can still
/// return to the last valid saved state. This mirrors the editor's validation-before-save rule.
/// </para>
/// </remarks>
public sealed class ContentProject : IDisposable
{
    private readonly ProjectFolderStore _store;
    private readonly ProjectSession _session;
    private readonly ContentProjectDefinitions _definitions;
    private readonly ContentProjectMaps _maps;
    private readonly ContentProjectRules _rules;

    private ContentProject(ProjectFolder folder, ContentVocabulary effects)
    {
        Folder = folder;
        _store = new ProjectFolderStore(folder);
        _session = new ProjectSession(folder.Snapshot, _store, effects);
        _definitions = new ContentProjectDefinitions(this, effects);
        _maps = new ContentProjectMaps(this, effects);
        _rules = new ContentProjectRules(this);
    }

    /// <summary>The project folder this session writes to.</summary>
    public ProjectFolder Folder { get; }

    /// <summary>The absolute path of the project folder.</summary>
    public string Root => Folder.Path;

    /// <summary>The current draft snapshot, including staged edits.</summary>
    /// <exception cref="InvalidOperationException">
    /// The draft holds changes without a revision to materialize them under.
    /// </exception>
    public ContentSnapshot Snapshot => _session.BuildDraftSnapshot();

    /// <summary>The documents that differ from the opened snapshot, in stable path order.</summary>
    public IReadOnlyList<DocumentPath> DirtyDocuments => _session.DirtyDocuments;

    /// <summary>Whether the session has edits that can be undone.</summary>
    public bool CanUndo => _session.CanUndo;

    /// <summary>The number of undo groups in the session.</summary>
    public int UndoDepth => _session.UndoDepth;

    /// <summary>The content types of the project: the engine's and its modules'.</summary>
    public IEnumerable<ContentType> Types => _definitions.Types;

    /// <inheritdoc />
    public void Dispose() => _session.Dispose();

    /// <summary>Opens an existing project folder with the content its modules add.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="modules">
    /// The effect kinds and definition types the game's modules register, or <see langword="null"/> for none.
    /// </param>
    /// <returns>A session over the opened project.</returns>
    /// <exception cref="ProjectFolderException">The folder cannot be opened as a valid project.</exception>
    public static ContentProject Open(string path, ContentModules? modules = null)
    {
        var content = modules ?? ContentModules.BuiltIn;
        return new ContentProject(ProjectFolder.Open(path, content), content.Effects);
    }

    /// <summary>Creates a new project folder from a template and opens it.</summary>
    /// <param name="path">The new or empty folder path.</param>
    /// <param name="template">Whether to write the starter game or a minimal empty project.</param>
    /// <param name="modules">
    /// The effect kinds and definition types the game's modules register, or <see langword="null"/> for none.
    /// </param>
    /// <returns>A session over the new project.</returns>
    /// <exception cref="ProjectFolderException">The folder is not empty or cannot be compiled.</exception>
    public static ContentProject Create(string path, ContentProjectTemplate template, ContentModules? modules = null)
    {
        var content = modules ?? ContentModules.BuiltIn;
        var folder = template switch
        {
            ContentProjectTemplate.Empty => ProjectFolder.CreateEmpty(path, content),
            ContentProjectTemplate.Starter => ProjectFolder.Create(path, content),
            _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Unknown project template."),
        };
        return new ContentProject(folder, content.Effects);
    }

    /// <summary>Checks the draft, the interface project included.</summary>
    public WorkspaceValidationResult Validate() => _session.Validate();

    /// <summary>Checks the draft, the interface project included.</summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    public WorkspaceValidationResult Validate(CancellationToken cancellationToken) =>
        _session.Validate(cancellationToken);

    /// <summary>Reads the manifest entries as the tools list them.</summary>
    /// <returns>The entries in file order.</returns>
    /// <exception cref="ContentToolException">The manifest cannot be read or has invalid fields.</exception>
    public IReadOnlyList<AssetManifestEntry> ReadAssetManifest() =>
        AssetManifestLoader.ReadEntries(ContentPaths.ResolveInsideProject(Root, AssetManifestLoader.ManifestFileName));

    /// <summary>Applies edits as one undo step and saves when the draft has no errors.</summary>
    /// <param name="edits">The edits.</param>
    public ContentEditResult ApplyEdits(IReadOnlyList<WorkspaceEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits.Count == 0)
        {
            throw new ContentToolException("content.edit.empty", "No workspace edits were supplied.");
        }

        var depth = _session.UndoDepth;
        try
        {
            _session.ApplyAll(edits);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw new ContentToolException("content.edit.rejected", exception.Message, exception);
        }

        if (_session.UndoDepth == depth)
        {
            return new ContentEditResult(false, [], _session.Validate());
        }

        return Finish(rollback: _session.Undo);
    }

    /// <summary>Takes back the last steps and saves the result.</summary>
    /// <param name="steps">How many.</param>
    public ContentEditResult Undo(int steps = 1)
    {
        if (steps < 1)
        {
            throw new ContentToolException(
                "content.undo.invalid-steps",
                FormattableString.Invariant($"Undo steps must be at least 1, but it is {steps}.")
            );
        }

        var depth = _session.UndoDepth;
        if (steps > depth)
        {
            throw new ContentToolException(
                "content.undo.empty",
                FormattableString.Invariant(
                    $"There {(depth == 1 ? "is" : "are")} only {depth} change group(s) to undo, but {steps} were requested."
                )
            );
        }

        Repeat(_session.Undo, steps);
        if (_session.Validate().HasErrors)
        {
            Repeat(_session.Redo, steps);
            throw new ContentToolException(
                "content.undo.invalid-draft",
                "The undo would leave a draft with validation errors, so nothing was changed. Fix the draft or use revert_all."
            );
        }

        return Finish(rollback: () => Repeat(_session.Redo, steps));
    }

    /// <summary>Takes back every step since the project was opened and saves the result.</summary>
    public ContentEditResult RevertAll()
    {
        var steps = _session.UndoDepth;
        if (steps == 0)
        {
            return new ContentEditResult(false, [], _session.Validate());
        }

        Repeat(_session.Undo, steps);
        return Finish(rollback: () => Repeat(_session.Redo, steps));
    }

    /// <summary>The content type a tool's kind text means.</summary>
    /// <param name="kind">A name such as <c>item</c>, <c>items</c> or <c>mygame.ore</c>.</param>
    /// <exception cref="ContentToolException">The text is not a definition kind.</exception>
    public ContentType ResolveType(string? kind) => _definitions.ResolveType(kind);

    /// <summary>Lists the definitions of the draft, optionally filtered by type.</summary>
    /// <param name="type">The type to list, or <see langword="null"/> for every type.</param>
    /// <returns>The summaries in deterministic type and identity order.</returns>
    public IReadOnlyList<DefinitionSummary> ListDefinitions(ContentType? type = null) => _definitions.List(type);

    /// <summary>Reads one definition as authoring JSON.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The authoring JSON object.</returns>
    /// <exception cref="ContentToolException">No definition of that kind and identity exists.</exception>
    public JsonObject ReadDefinition(ContentType kind, Guid id) => _definitions.Read(kind, id);

    /// <summary>Adds one definition from authoring JSON fields.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="fields">The authoring fields; an absent <c>id</c> is derived deterministically.</param>
    /// <param name="id">An optional identity to assign or verify.</param>
    /// <returns>The new identity and save outcome.</returns>
    /// <exception cref="ContentToolException">The fields are invalid or the identity already exists.</exception>
    public ContentDefinitionChange AddDefinition(ContentType kind, JsonObject fields, Guid? id = null) =>
        _definitions.Add(kind, fields, id);

    /// <summary>Changes some fields of one definition from a partial JSON object.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <param name="changes">The fields to change; null removes an optional field.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The definition is missing or the patched fields are invalid.</exception>
    public ContentEditResult ChangeDefinition(ContentType kind, Guid id, JsonObject changes) =>
        _definitions.Change(kind, id, changes);

    /// <summary>Removes one definition from its catalog.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The definition does not exist.</exception>
    public ContentEditResult DeleteDefinition(ContentType kind, Guid id) => _definitions.Delete(kind, id);

    /// <summary>Lists the maps of the draft.</summary>
    /// <returns>The maps in identity order.</returns>
    public IReadOnlyList<MapSummary> ListMaps() => _maps.List();

    /// <summary>Reads one map in the authoring JSON shape, including its chunks.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <returns>The map JSON text.</returns>
    /// <exception cref="ContentToolException">The map does not exist.</exception>
    public string ReadMapJson(MapId mapId) => _maps.ReadJson(mapId);

    /// <summary>Creates an empty map and its display-name localization entry.</summary>
    /// <param name="displayName">The map display name.</param>
    /// <param name="width">The width in tiles, from 1 to 1024.</param>
    /// <param name="height">The height in tiles, from 1 to 1024.</param>
    /// <param name="id">An optional map identity; otherwise one is derived from the project and name.</param>
    /// <param name="zoneId">An optional zone identity; otherwise the map identity is its zone.</param>
    /// <param name="tilesetId">An optional tileset whose texture seeds the map palette.</param>
    /// <returns>The map identity and save outcome.</returns>
    /// <exception cref="ContentToolException">The arguments are invalid or the map already exists.</exception>
    public ContentMapChange CreateMap(
        string displayName,
        int width,
        int height,
        Guid? id = null,
        Guid? zoneId = null,
        Guid? tilesetId = null
    ) => _maps.Create(displayName, width, height, id, zoneId, tilesetId);

    /// <summary>Deletes one map and all its chunks.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map does not exist.</exception>
    public ContentEditResult DeleteMap(MapId mapId) => _maps.Delete(mapId);

    /// <summary>Paints a rectangle of tiles with one tileset tile or an autotile rule.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The left tile X coordinate.</param>
    /// <param name="y">The top tile Y coordinate.</param>
    /// <param name="width">The rectangle width in tiles.</param>
    /// <param name="height">The rectangle height in tiles.</param>
    /// <param name="layer">The name of the layer to paint, or <see langword="null"/> for the first ground layer.</param>
    /// <param name="tilesetId">The tileset definition identity.</param>
    /// <param name="tile">The tileset tile index to paint, or <see langword="null"/> for autotile painting.</param>
    /// <param name="autotile">The autotile rule name to paint, or <see langword="null"/> for one tile.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The area, map, tileset, tile, or autotile is invalid.</exception>
    public ContentEditResult PaintArea(
        MapId mapId,
        int x,
        int y,
        int width,
        int height,
        string? layer,
        Guid tilesetId,
        int? tile = null,
        string? autotile = null
    ) => _maps.PaintArea(mapId, x, y, width, height, layer, tilesetId, tile, autotile);

    /// <summary>Adds a tile layer on top of the layers of its kind.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="name">The layer name, unique within the map.</param>
    /// <param name="kind">Whether it is drawn below or above characters.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map is missing or would break a layer rule.</exception>
    public ContentEditResult AddLayer(MapId mapId, string name, MapLayerKind kind) => _maps.AddLayer(mapId, name, kind);

    /// <summary>Renames a layer, switches its kind or moves it among the layers of its kind.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="layer">The current name of the layer.</param>
    /// <param name="newName">The new name, or <see langword="null"/> to keep it.</param>
    /// <param name="kind">The new kind, or <see langword="null"/> to keep it.</param>
    /// <param name="moveUp">Moves one step up or down, or <see langword="null"/> to stay.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The layer is missing or the change breaks a layer rule.</exception>
    public ContentEditResult ChangeLayer(
        MapId mapId,
        string layer,
        string? newName = null,
        MapLayerKind? kind = null,
        bool? moveUp = null
    ) => _maps.ChangeLayer(mapId, layer, newName, kind, moveUp);

    /// <summary>Deletes a layer and everything painted on it.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="layer">The layer name.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The layer is missing or is the last of its kind.</exception>
    public ContentEditResult RemoveLayer(MapId mapId, string layer) => _maps.RemoveLayer(mapId, layer);

    /// <summary>Marks the tiles of a rectangle as bridge, stairs or neither.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The left tile X coordinate.</param>
    /// <param name="y">The top tile Y coordinate.</param>
    /// <param name="width">The rectangle width in tiles.</param>
    /// <param name="height">The rectangle height in tiles.</param>
    /// <param name="bridge">Whether a bridge crosses the tiles.</param>
    /// <param name="stairs">Whether the tiles are stairs.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The area or map is invalid, or both marks are asked for.</exception>
    public ContentEditResult PaintFloor(MapId mapId, int x, int y, int width, int height, bool bridge, bool stairs) =>
        _maps.PaintFloor(mapId, x, y, width, height, bridge, stairs);

    /// <summary>Puts a copy of an event on a map.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="eventId">The event definition identity.</param>
    /// <param name="x">The left tile.</param>
    /// <param name="y">The top tile.</param>
    /// <param name="width">How many tiles across.</param>
    /// <param name="height">How many tiles down.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map, event or size is invalid.</exception>
    public ContentEditResult PlaceEvent(MapId mapId, Guid eventId, int x, int y, int width = 1, int height = 1) =>
        _maps.PlaceEvent(mapId, eventId, x, y, width, height);

    /// <summary>Removes the event copies that cover a tile.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The tile X.</param>
    /// <param name="y">The tile Y.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No event covers the tile.</exception>
    public ContentEditResult RemoveEvent(MapId mapId, int x, int y) => _maps.RemoveEvent(mapId, x, y);

    /// <summary>Places an NPC definition on a free map tile and writes its tile mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="npcId">The NPC definition identity.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="respawnSeconds">A non-negative respawn override, or <see langword="null"/> to inherit.</param>
    /// <param name="worldX">The exact world X position inside the tile, or <see langword="null"/> for the tile center.</param>
    /// <param name="worldY">The exact world Y position inside the tile, or <see langword="null"/> for the tile center.</param>
    /// <param name="radius">How many tiles around the tile the NPCs appear in.</param>
    /// <param name="count">How many are kept alive by day.</param>
    /// <param name="nightCount">How many are kept alive by night, or <see langword="null"/> for as many as by day.</param>
    /// <param name="also">Other kinds that appear there too, each an NPC id with an optional <c>:weight</c>.</param>
    /// <param name="nightX">The tile X the NPC walks to at night.</param>
    /// <param name="nightY">The tile Y the NPC walks to at night.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map, NPC, or tile is invalid or already occupied.</exception>
    public ContentEditResult PlaceNpc(
        MapId mapId,
        Guid npcId,
        int x,
        int y,
        int? respawnSeconds = null,
        int? worldX = null,
        int? worldY = null,
        int radius = 0,
        int count = 1,
        int? nightCount = null,
        IReadOnlyList<string>? also = null,
        int? nightX = null,
        int? nightY = null
    ) =>
        _maps.PlaceNpc(
            mapId,
            npcId,
            x,
            y,
            respawnSeconds,
            worldX,
            worldY,
            radius,
            count,
            nightCount,
            also,
            nightX,
            nightY
        );

    /// <summary>Places a player or event spawn on a free map tile and writes its tile mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="kind">The spawn kind; use <see cref="SpawnKind.Player"/> or <see cref="SpawnKind.Event"/>.</param>
    /// <param name="facing">The starting facing direction.</param>
    /// <param name="spawnId">An optional map-local spawn id; otherwise the next free id is assigned.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map or tile is invalid, occupied, or the spawn kind is not allowed.</exception>
    public ContentEditResult PlaceSpawn(
        MapId mapId,
        int x,
        int y,
        SpawnKind kind = SpawnKind.Player,
        Direction facing = Direction.Down,
        int? spawnId = null
    ) => _maps.PlaceSpawn(mapId, x, y, kind, facing, spawnId);

    /// <summary>Chooses whether each party or player gets their own copy of a map.</summary>
    /// <param name="mapId">The map.</param>
    /// <param name="copies">Who gets a copy.</param>
    /// <param name="resetSeconds">The wait before an empty copy closes; <see langword="null"/> for one minute.</param>
    /// <returns>The edit result.</returns>
    public ContentEditResult SetMapCopies(MapId mapId, MapCopies copies, int? resetSeconds = null) =>
        _maps.SetCopies(mapId, copies, resetSeconds);

    /// <summary>Sets whether a map shows the corner minimap, and optionally an image to draw instead of its tiles.</summary>
    /// <param name="mapId">The map.</param>
    /// <param name="enabled">Whether the minimap is shown on this map.</param>
    /// <param name="picture">An optional texture asset drawn instead of the map's tiles.</param>
    /// <param name="fog">Whether places a character has not been to are covered.</param>
    /// <returns>The edit result.</returns>
    public ContentEditResult SetMapMinimap(MapId mapId, bool enabled, AssetId? picture = null, bool fog = true) =>
        _maps.SetMinimap(mapId, enabled, picture, fog);

    /// <summary>Adds a directed warp from one map tile to a tile on another map.</summary>
    /// <param name="mapId">The source map identity.</param>
    /// <param name="x">The source tile X coordinate.</param>
    /// <param name="y">The source tile Y coordinate.</param>
    /// <param name="targetMapId">The destination map identity.</param>
    /// <param name="targetX">The destination tile X coordinate.</param>
    /// <param name="targetY">The destination tile Y coordinate.</param>
    /// <param name="facing">The facing applied after the warp.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">A map, tile, or warp is invalid or already authored.</exception>
    public ContentEditResult PlaceWarp(
        MapId mapId,
        int x,
        int y,
        MapId targetMapId,
        int targetX,
        int targetY,
        Direction facing = Direction.Down
    ) => _maps.PlaceWarp(mapId, x, y, targetMapId, targetX, targetY, facing);

    /// <summary>Removes the NPC placement on one tile and clears its mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No NPC placement exists on that tile.</exception>
    public ContentEditResult RemoveNpc(MapId mapId, int x, int y) => _maps.RemoveNpc(mapId, x, y);

    /// <summary>Removes a named spawn point and clears its mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="spawnId">The map-local spawn identifier.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No spawn with that identifier exists.</exception>
    public ContentEditResult RemoveSpawn(MapId mapId, int spawnId) => _maps.RemoveSpawn(mapId, spawnId);

    /// <summary>Removes the warp starting on one tile and clears its mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The source tile X coordinate.</param>
    /// <param name="y">The source tile Y coordinate.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No warp starts on that tile.</exception>
    public ContentEditResult RemoveWarp(MapId mapId, int x, int y) => _maps.RemoveWarp(mapId, x, y);

    /// <summary>Reads the full rules document.</summary>
    /// <returns>
    /// The rules as authoring JSON, including <c>fallbackLocale</c> and every rule group.
    /// </returns>
    public JsonObject ReadRules() => _rules.ReadRules();

    /// <summary>Changes some rule tunables from a partial JSON object.</summary>
    /// <param name="changes">The fields to change; nested groups are merged per field.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The changed rules are invalid or the patch is unknown.</exception>
    public ContentEditResult ChangeRules(JsonObject changes) => _rules.ChangeRules(changes);

    /// <summary>Lists localization entries, optionally for one locale.</summary>
    /// <param name="locale">The locale to list, or <see langword="null"/> for every locale.</param>
    /// <returns>The entries in locale and key order.</returns>
    /// <exception cref="ContentToolException">The locale code is invalid.</exception>
    public IReadOnlyList<LocalizationEntry> ListLocalization(string? locale = null) => _rules.ListLocalization(locale);

    /// <summary>Reads one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <returns>The localized text.</returns>
    /// <exception cref="ContentToolException">The locale or key is invalid or the entry is absent.</exception>
    public string ReadLocalization(string locale, string key) => _rules.ReadLocalization(locale, key);

    /// <summary>Creates or changes one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="text">The localized text.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The locale or key is invalid.</exception>
    public ContentEditResult SetLocalization(string locale, string key, string text) =>
        _rules.SetLocalization(locale, key, text);

    /// <summary>Deletes one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The locale or key is invalid or the entry is absent.</exception>
    public ContentEditResult DeleteLocalization(string locale, string key) => _rules.DeleteLocalization(locale, key);

    /// <summary>Finds every built-in definition or map of a snapshot that uses a localization key.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="key">The localization key looked for.</param>
    /// <returns>One use for each root document that references the key.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfLocalizationKey(ContentSnapshot snapshot, LocalizationKey key) =>
        ContentReferences.UsesOfLocalizationKey(snapshot, key);

    /// <summary>Finds every built-in definition of a snapshot that names one definition.</summary>
    /// <param name="snapshot">The content to search.</param>
    /// <param name="id">The definition looked for.</param>
    /// <returns>One use for each definition that names it.</returns>
    public static IReadOnlyList<ReferenceUsage> UsesOfDefinition<T>(ContentSnapshot snapshot, ContentId<T> id)
        where T : Definition<T> => ContentReferences.UsesOfDefinition(snapshot, id);

    /// <summary>Finds every reference to one definition, map, asset, or localization key.</summary>
    /// <remarks>
    /// Module-defined definition roots are loaded by the runtime module loader and are not part of the
    /// folder draft yet, so this search covers built-in definitions, maps, assets and localization.
    /// </remarks>
    /// <param name="kind">
    /// A definition kind (<c>item</c>, <c>npc</c>, and so on), <c>map</c>, <c>asset</c>, or
    /// <c>localization</c>.
    /// </param>
    /// <param name="target">The target UUID, or the localization key when <paramref name="kind"/> is localization.</param>
    /// <returns>The references in deterministic order.</returns>
    /// <exception cref="ContentToolException">The kind or target is invalid.</exception>
    public IReadOnlyList<ReferenceUsage> FindUses(string kind, string target) =>
        ContentReferenceFinder.FindUses(Snapshot, _definitions.ModuleTypes, kind, target);

    private static void Repeat(Action step, int count)
    {
        for (var index = 0; index < count; index++)
        {
            step();
        }
    }

    // A draft with errors is kept unsaved; a save that fails takes the step back.
    private ContentEditResult Finish(Action rollback)
    {
        var saved = _session.Save();
        switch (saved.Outcome)
        {
            case SaveOutcome.Saved:
                return new ContentEditResult(true, _store.WrittenFiles, _session.Validate());
            case SaveOutcome.NothingToSave:
                return new ContentEditResult(true, [], _session.Validate());
            case SaveOutcome.ValidationBlocked:
                return new ContentEditResult(false, [], _session.Validate());
        }

        rollback();
        throw saved.Outcome == SaveOutcome.Conflict
            ? new ContentToolException(
                "project.changed",
                $"{saved.Message} Reopen the project before editing those files."
            )
            : new ContentToolException("project.save-failed", saved.Message);
    }
}

/// <summary>The template used to create a new project folder.</summary>
public enum ContentProjectTemplate
{
    /// <summary>A minimal valid project with rules, an empty asset manifest, and one locale.</summary>
    Empty = 0,

    /// <summary>The small starter game with a potion definition, asset, and localization.</summary>
    Starter = 1,
}
