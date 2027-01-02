using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tools;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Contracts.Modules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp.Content;

/// <summary>
/// Content tools for a game project folder. Their names are a public interface (ADR-084).
/// </summary>
/// <remarks>
/// Every mutation goes through the same content workspace edits the editor uses, validates before
/// saving, and writes the game folder format the compiler reads. Tools never touch a running server's
/// catalog. Project paths are resolved per root and guarded by a per-project lock so agents can work
/// on different projects at the same time.
/// </remarks>
[McpServerToolType]
public sealed class ContentTools(ContentSession projects)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Creates a new project folder from a template and opens it.</summary>
    /// <param name="path">The new or empty project folder path.</param>
    /// <param name="template">The template name: starter or empty.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A summary of the created project.</returns>
    [
        McpServerTool(Name = "create_project"),
        Description(
            "Create a CryBits project folder and open it. template is 'starter' for a small sample game or 'empty' for a minimal valid project with rules and one locale. The path may be absolute or relative to the working directory."
        )
    ]
    public Task<string> CreateProject(
        [Description("Project folder path")] string path,
        [Description("Project template: starter (default) or empty")] string template = "starter",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var kind = template.Trim().ToLowerInvariant() switch
            {
                "starter" => ContentProjectTemplate.Starter,
                "empty" => ContentProjectTemplate.Empty,
                _ => throw new ContentToolException(
                    "content.project.template",
                    $"Unknown project template '{template}'. Use starter or empty."
                ),
            };
            return await projects
                .CreateProjectAsync(
                    path,
                    kind,
                    project =>
                        $"created project at {project.Root} ({template.Trim().ToLowerInvariant()})\n{ProjectSummary(project)}",
                    cancellationToken
                )
                .ConfigureAwait(false);
        });

    /// <summary>Opens an existing project folder and describes it.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A summary of the opened project.</returns>
    [
        McpServerTool(Name = "open_project"),
        Description(
            "Open a CryBits project folder. Later content tools also open a project by path when this is omitted."
        )
    ]
    public Task<string> OpenProject(string path, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    path,
                    project => $"opened project at {project.Root}\n{ProjectSummary(project)}",
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Summarizes the project content and staged session state.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>Definition counts, maps, localization and undo state.</returns>
    [
        McpServerTool(Name = "project_summary"),
        Description(
            "Counts definitions, maps and localization entries in the project draft and shows whether there are staged changes."
        )
    ]
    public Task<string> ProjectSummaryTool(string project, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects.WithProjectAsync(project, ProjectSummary, cancellationToken).ConfigureAwait(false)
        );

    /// <summary>Lists definitions, optionally of one kind.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="kind">Optional definition kind filter.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A JSON array of definition summaries.</returns>
    [
        McpServerTool(Name = "list_definitions"),
        Description(
            "List definitions in the project draft. Optionally filter by kind: class, item, npc, shop, tileset, dialogue or quest. Returns JSON with ids, localization keys and fallback-locale text."
        )
    ]
    public Task<string> ListDefinitions(
        string project,
        [Description("Optional kind filter: class, item, npc, shop, tileset, dialogue or quest")] string kind = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var filter = string.IsNullOrWhiteSpace(kind) ? null : content.ResolveType(kind);
                        var rows = content.ListDefinitions(filter);
                        var array = new JsonArray();
                        foreach (var row in rows)
                        {
                            array.Add(
                                new JsonObject
                                {
                                    ["kind"] = row.Type.Name,
                                    ["id"] = row.Id.ToString("D"),
                                    ["nameKey"] = row.NameKey,
                                    ["nameText"] = row.NameText,
                                    ["descriptionKey"] = row.DescriptionKey,
                                    ["descriptionText"] = row.DescriptionText,
                                }
                            );
                        }

                        return Pretty(array);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Reads one definition in authoring JSON.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition UUID.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The definition JSON.</returns>
    [
        McpServerTool(Name = "read_definition"),
        Description(
            "Read one definition by kind and UUID as authoring JSON. Use describe_fields first to see the valid fields."
        )
    ]
    public Task<string> ReadDefinition(
        string project,
        [Description("Definition kind: class, item, npc, shop, tileset, dialogue or quest")] string kind,
        [Description("Definition UUID")] string id,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content => Pretty(content.ReadDefinition(content.ResolveType(kind), ParseId(id, "definition"))),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Creates one definition from authoring JSON fields.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="kind">The definition kind.</param>
    /// <param name="definition">A JSON object of definition fields.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The created identity and save result.</returns>
    [
        McpServerTool(Name = "create_definition"),
        Description(
            "Create a definition from a JSON object of authoring fields. If 'id' is omitted a stable id is derived from the project, kind and name; an explicit UUID wins. Name and description are localization keys; set them with set_localization. Returns the new id and check result; invalid drafts are staged but not saved."
        )
    ]
    public Task<string> CreateDefinition(
        string project,
        [Description("Definition kind, such as class, item, npc, shop, tileset, dialogue, quest or cutscene")]
            string kind,
        [Description(
            "JSON object of definition fields, for example {\"name\":\"item.sword.name\",\"icon\":\"...\",...}"
        )]
            string definition,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var parsedKind = content.ResolveType(kind);
                        var change = content.AddDefinition(parsedKind, ParseObject(definition, "definition"));
                        return $"created {parsedKind.Name}/{change.Id:D}\n{Mutation("definition", change.Result)}";
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Changes fields of one definition from a partial JSON object.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition UUID.</param>
    /// <param name="changes">A JSON object of fields to change.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "change_definition"),
        Description(
            "Change fields of a definition with a partial JSON object; nested objects merge and array values replace. A null property removes an optional field. Returns the changed JSON and check result; invalid drafts are staged but not saved."
        )
    ]
    public Task<string> ChangeDefinition(
        string project,
        [Description("Definition kind: class, item, npc, shop, tileset, dialogue or quest")] string kind,
        [Description("Definition UUID")] string id,
        [Description(
            "Partial JSON object of fields to change, for example {\"price\":40} or {\"stats\":{\"strength\":5}}"
        )]
            string changes,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var parsedKind = content.ResolveType(kind);
                        var definitionId = ParseId(id, "definition");
                        var result = content.ChangeDefinition(
                            parsedKind,
                            definitionId,
                            ParseObject(changes, "changes")
                        );
                        return $"{Mutation($"{parsedKind.Name}/{definitionId:D}", result)}\n{Pretty(content.ReadDefinition(parsedKind, definitionId))}";
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Deletes one definition.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition UUID.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "delete_definition"),
        Description("Delete one definition by kind and UUID. The change is undone as one step with undo.")
    ]
    public Task<string> DeleteDefinition(
        string project,
        [Description("Definition kind: class, item, npc, shop, tileset, dialogue or quest")] string kind,
        [Description("Definition UUID")] string id,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var parsedKind = content.ResolveType(kind);
                        var definitionId = ParseId(id, "definition");
                        var result = content.DeleteDefinition(parsedKind, definitionId);
                        return $"deleted {parsedKind.Name}/{definitionId:D}\n{Mutation("delete", result)}";
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Reads the rules document.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The rules JSON.</returns>
    [
        McpServerTool(Name = "read_rules"),
        Description(
            "Read the game rules as authoring JSON, including tileSize, movement, combat, vitals, progression, loot, shops and fallbackLocale."
        )
    ]
    public Task<string> ReadRules(string project, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects
                .WithProjectAsync(project, content => Pretty(content.ReadRules()), cancellationToken)
                .ConfigureAwait(false)
        );

    /// <summary>Changes rule tunables.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="changes">A partial JSON object of rule changes.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "change_rules"),
        Description(
            "Change rule tunables with a partial JSON object; nested groups merge. Returns the check result; invalid rules are staged but not saved."
        )
    ]
    public Task<string> ChangeRules(
        string project,
        [Description("Partial JSON object of rule changes, for example {\"combat\":{\"baseDamage\":12}}")]
            string changes,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.ChangeRules(ParseObject(changes, "changes"));
                        return $"{Mutation("rules", result)}\n{Pretty(content.ReadRules())}";
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Lists localization entries.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="locale">Optional locale filter.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A JSON array of locale/key/text entries.</returns>
    [
        McpServerTool(Name = "list_localization"),
        Description("List localization entries as JSON. Optionally filter by locale code such as en or pt-BR.")
    ]
    public Task<string> ListLocalization(
        string project,
        [Description("Optional locale code filter")] string locale = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var rows = content.ListLocalization(string.IsNullOrWhiteSpace(locale) ? null : locale);
                        var array = new JsonArray();
                        foreach (var row in rows)
                        {
                            array.Add(
                                new JsonObject
                                {
                                    ["locale"] = row.Locale,
                                    ["key"] = row.Key,
                                    ["text"] = row.Text,
                                }
                            );
                        }

                        return Pretty(array);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Reads one localization entry.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The localized text.</returns>
    [McpServerTool(Name = "read_localization"), Description("Read one localized string by locale and key.")]
    public Task<string> ReadLocalization(
        string project,
        string locale,
        string key,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(project, content => content.ReadLocalization(locale, key), cancellationToken)
                .ConfigureAwait(false)
        );

    /// <summary>Creates or changes one localization entry.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="text">The localized text.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "set_localization"),
        Description(
            "Create or change one localization entry. Locale codes use letters/digits with '-' or '_' separators, such as en or pt-BR. Keys referenced by definitions and maps must exist in the fallback locale."
        )
    ]
    public Task<string> SetLocalization(
        string project,
        [Description("Locale code, for example en or pt-BR")] string locale,
        [Description("Localization key, for example item.sword.name")] string key,
        [Description("Localized text")] string text,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.SetLocalization(locale, key, text);
                        return Mutation(FormattableString.Invariant($"localization/{locale}/{key}"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Deletes one localization entry.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [McpServerTool(Name = "delete_localization"), Description("Delete one localization entry by locale and key.")]
    public Task<string> DeleteLocalization(
        string project,
        string locale,
        string key,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.DeleteLocalization(locale, key);
                        return Mutation(FormattableString.Invariant($"localization/{locale}/{key}"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Finds places that reference a content item.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="kind">The reference kind.</param>
    /// <param name="target">The target UUID or localization key.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A JSON array of references.</returns>
    [
        McpServerTool(Name = "find_uses"),
        Description(
            "Find every reference to a definition (kind class/item/npc/shop/tileset/dialogue/quest with its UUID), a map UUID (kind map), an asset UUID (kind asset) or a localization key (kind localization). Returns JSON source paths. Module-defined definition roots are not part of the folder draft yet, so the search covers built-in definitions, maps, assets and localization."
        )
    ]
    public Task<string> FindUses(
        string project,
        [Description("Reference kind: definition kind, map, asset or localization")] string kind,
        [Description("Target UUID, or the localization key when kind is localization")] string target,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var uses = content.FindUses(kind, target);
                        var array = new JsonArray();
                        foreach (var usage in uses)
                        {
                            array.Add(
                                new JsonObject
                                {
                                    ["source"] = usage.Source,
                                    ["kind"] = usage.Kind,
                                    ["id"] = usage.Id,
                                }
                            );
                        }

                        return Pretty(array);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Validates the project draft and reports readable diagnostics.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The validation result as text.</returns>
    [
        McpServerTool(Name = "check"),
        Description(
            "Validate the current project draft and return readable errors and warnings with stable codes and sources. Starts with 'ok' when there are no blocking errors."
        )
    ]
    public Task<string> Check(string project, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content => FormatValidation(content.Validate(cancellationToken)),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Undoes recent tool edits.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="steps">How many edit groups to undo.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The undo result.</returns>
    [
        McpServerTool(Name = "undo"),
        Description(
            "Undo the most recent tool edit group on this project and save the reverted draft. Use steps to undo several groups. Reopening a project after saving starts a new session history."
        )
    ]
    public Task<string> Undo(
        string project,
        [Description("How many edit groups to undo, default 1")] int steps = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.Undo(steps);
                        return Mutation(FormattableString.Invariant($"undo {steps} step(s)"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Discards every edit in this session.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The revert result.</returns>
    [
        McpServerTool(Name = "revert_all"),
        Description(
            "Discard every tool edit made in this session and save the project back to the snapshot it was opened with."
        )
    ]
    public Task<string> RevertAll(string project, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects
                .WithProjectAsync(project, content => Mutation("revert all", content.RevertAll()), cancellationToken)
                .ConfigureAwait(false)
        );

    /// <summary>Describes the authoring fields of a content kind or module definition.</summary>
    /// <param name="kind">The kind or definition type name.</param>
    /// <param name="project">Optional project folder whose modules assemblies are inspected.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The field description.</returns>
    [
        McpServerTool(Name = "describe_fields"),
        Description(
            "Describe the JSON fields of a content type: class, item, npc, shop, tileset, dialogue, quest, cutscene, map, rules, localization, or a reflected module definition name such as mygame.ore. Shows required markers, nested fields and enum values."
        )
    ]
    public Task<string> DescribeFields(
        [Description("Content kind or module definition name")] string kind,
        [Description("Optional already-open project folder path to inspect modules/*.dll for module definitions")]
            string project = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return ContentSchema.Describe(kind);
            }

            return await projects
                .WithOpenProjectAsync(
                    project,
                    content =>
                    {
                        var notes = new List<string>();
                        var modules = LoadProjectModules(content.Root, notes);
                        return ContentSchema.Describe(kind, modules, notes);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        });

    /// <summary>Lists project assets from the manifest and compiled metadata.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A JSON array of assets.</returns>
    [
        McpServerTool(Name = "list_assets"),
        Description(
            "List the game assets from assets.json with their ids, paths, kinds and pixel sizes. Use these ids for icons, sprites, tileset textures and map palettes."
        )
    ]
    public Task<string> ListAssets(string project, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects.WithProjectAsync(project, ListAssetsCore, cancellationToken).ConfigureAwait(false)
        );

    /// <summary>Creates an empty map and its display-name localization entry.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="name">The display name.</param>
    /// <param name="width">The width in tiles.</param>
    /// <param name="height">The height in tiles.</param>
    /// <param name="id">Optional map UUID.</param>
    /// <param name="zone">Optional zone UUID.</param>
    /// <param name="tileset">Optional tileset definition UUID to seed the palette.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The created map identity and save result.</returns>
    [
        McpServerTool(Name = "create_map"),
        Description(
            "Create an empty map with a generated localization key and display-name text. Width and height are tiles (1 to 1024). The map starts with a ground layer named Ground and a fringe layer named Fringe. Optionally pass a tileset definition id to seed the map palette, or an explicit map id/zone id. Returns the map id and check result."
        )
    ]
    public Task<string> CreateMap(
        string project,
        [Description("Display name of the map")] string name,
        [Description("Width in tiles")] int width = 40,
        [Description("Height in tiles")] int height = 30,
        [Description("Optional map UUID")] string id = "",
        [Description("Optional zone UUID")] string zone = "",
        [Description("Optional tileset definition UUID")] string tileset = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var change = content.CreateMap(
                            name,
                            width,
                            height,
                            OptionalId(id, "map"),
                            OptionalId(zone, "zone"),
                            OptionalId(tileset, "tileset")
                        );
                        return $"created map/{change.Id.Value:D}\n{Mutation("map", change.Result)}";
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Lists maps.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>A JSON array of maps.</returns>
    [
        McpServerTool(Name = "list_maps"),
        Description("List maps in the project draft as JSON with ids, names, sizes, and NPC/spawn/warp counts.")
    ]
    public Task<string> ListMaps(string project, CancellationToken cancellationToken = default) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var array = new JsonArray();
                        foreach (var map in content.ListMaps())
                        {
                            array.Add(
                                new JsonObject
                                {
                                    ["id"] = map.Id.Value.ToString("D"),
                                    ["nameKey"] = map.NameKey,
                                    ["nameText"] = map.NameText,
                                    ["width"] = map.Width,
                                    ["height"] = map.Height,
                                    ["npcs"] = map.Npcs,
                                    ["spawns"] = map.Spawns,
                                    ["warps"] = map.Warps,
                                }
                            );
                        }

                        return Pretty(array);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Reads one map in authoring JSON.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The map JSON.</returns>
    [
        McpServerTool(Name = "read_map"),
        Description(
            "Read one map as its authoring JSON document, including bounds, palette, spawns, NPC placements, warps and chunks."
        )
    ]
    public Task<string> ReadMap(
        string project,
        [Description("Map UUID")] string map,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(project, content => content.ReadMapJson(ParseMapId(map)), cancellationToken)
                .ConfigureAwait(false)
        );

    /// <summary>Deletes one map.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [McpServerTool(Name = "delete_map"), Description("Delete a map and all its chunks.")]
    public Task<string> DeleteMap(
        string project,
        [Description("Map UUID")] string map,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var mapId = ParseMapId(map);
                        var result = content.DeleteMap(mapId);
                        return $"deleted map/{mapId.Value:D}\n{Mutation("delete map", result)}";
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Adds a tile layer to a map.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="name">The layer name.</param>
    /// <param name="kind">ground or fringe.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "add_map_layer"),
        Description(
            "Add a tile layer to a map, on top of the layers of its kind. Ground layers are drawn below characters, fringe layers above them. A map has 1 to 8 of each kind."
        )
    ]
    public Task<string> AddMapLayer(
        string project,
        [Description("Map UUID")] string map,
        [Description("Layer name, unique within the map")] string name,
        [Description("ground or fringe")] string kind = "ground",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            $"add layer {name}",
                            content.AddLayer(ParseMapId(map), name, ParseEnum<MapLayerKind>(kind, "layer kind"))
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Renames a layer, switches its kind or moves it.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="layer">The current name of the layer.</param>
    /// <param name="name">The new name, or empty.</param>
    /// <param name="kind">ground, fringe or empty.</param>
    /// <param name="move">up, down or empty.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "change_map_layer"),
        Description(
            "Rename a map tile layer, switch it between ground and fringe, or move it one step up or down among the layers of its kind. The tiles painted on it stay."
        )
    ]
    public Task<string> ChangeMapLayer(
        string project,
        [Description("Map UUID")] string map,
        [Description("Current layer name")] string layer,
        [Description("New name, or empty to keep it")] string name = "",
        [Description("ground or fringe, or empty to keep it")] string kind = "",
        [Description("up or down, or empty to stay")] string move = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            $"change layer {layer}",
                            content.ChangeLayer(
                                ParseMapId(map),
                                layer,
                                string.IsNullOrWhiteSpace(name) ? null : name,
                                string.IsNullOrWhiteSpace(kind) ? null : ParseEnum<MapLayerKind>(kind, "layer kind"),
                                move.Trim().ToLowerInvariant() switch
                                {
                                    "" => null,
                                    "up" => true,
                                    "down" => false,
                                    _ => throw new ContentToolException(
                                        "content.layer.invalid",
                                        "'move' is up or down."
                                    ),
                                }
                            )
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Deletes a layer and its tiles.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="layer">The layer name.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "remove_map_layer"),
        Description(
            "Delete a map tile layer and everything painted on it. The last ground layer and the last fringe layer cannot be deleted."
        )
    ]
    public Task<string> RemoveMapLayer(
        string project,
        [Description("Map UUID")] string map,
        [Description("Layer name")] string layer,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content => Mutation($"remove layer {layer}", content.RemoveLayer(ParseMapId(map), layer)),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Paints a rectangle with a tileset tile or autotile rule.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="x">The left tile X coordinate.</param>
    /// <param name="y">The top tile Y coordinate.</param>
    /// <param name="width">The rectangle width in tiles.</param>
    /// <param name="height">The rectangle height in tiles.</param>
    /// <param name="layer">The layer name; the first ground layer when empty.</param>
    /// <param name="tileset">The tileset definition UUID.</param>
    /// <param name="tile">The tileset tile index to paint.</param>
    /// <param name="autotile">The autotile rule name to paint.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "paint_area"),
        Description(
            "Paint a rectangular tile area on a map layer. Give either tile (a tileset tile index) or autotile (an autotile rule name from the tileset). The tileset texture is added to the map palette when needed, and autotile edges plus overwritten neighbours are resolved with the same rules as the editor."
        )
    ]
    public Task<string> PaintArea(
        string project,
        [Description("Map UUID")] string map,
        [Description("Left tile X")] int x,
        [Description("Top tile Y")] int y,
        [Description("Rectangle width in tiles")] int width,
        [Description("Rectangle height in tiles")] int height,
        [Description("Tileset definition UUID")] string tileset,
        [Description("Layer name, such as Ground or Fringe; empty paints the first ground layer")] string layer = "",
        [Description("Tileset tile index to paint")] int? tile = null,
        [Description("Autotile rule name to paint")] string autotile = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.PaintArea(
                            ParseMapId(map),
                            x,
                            y,
                            width,
                            height,
                            layer,
                            ParseId(tileset, "tileset"),
                            tile,
                            string.IsNullOrWhiteSpace(autotile) ? null : autotile
                        );
                        return Mutation(FormattableString.Invariant($"paint area {width}x{height} at {x},{y}"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Marks a rectangle of tiles as bridge or stairs.</summary>
    [
        McpServerTool(Name = "paint_floor"),
        Description(
            "Mark a rectangle of map tiles as a bridge (walked over and under), as stairs (the way up from the ground to every touching bridge tile), or as neither ('ground'). The tile's blocked mark stays the ground's. Paint the bridge picture on a fringe layer with paint_area."
        )
    ]
    public Task<string> PaintFloor(
        string project,
        [Description("Map UUID")] string map,
        [Description("Left tile X")] int x,
        [Description("Top tile Y")] int y,
        [Description("Rectangle width in tiles")] int width,
        [Description("Rectangle height in tiles")] int height,
        [Description("bridge, stairs or ground")] string kind,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var mark = kind.Trim().ToLowerInvariant();
                        if (mark is not ("bridge" or "stairs" or "ground"))
                        {
                            throw new ContentToolException(
                                "content.map.paint-choice",
                                "'kind' is bridge, stairs or ground."
                            );
                        }

                        var result = content.PaintFloor(
                            ParseMapId(map),
                            x,
                            y,
                            width,
                            height,
                            bridge: mark == "bridge",
                            stairs: mark == "stairs"
                        );
                        return Mutation(
                            FormattableString.Invariant($"paint {mark} {width}x{height} at {x},{y}"),
                            result
                        );
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Places an NPC placement on a map tile.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="npc">The NPC definition UUID.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="respawnSeconds">Optional respawn override in seconds.</param>
    /// <param name="worldX">Optional exact world X position inside the tile.</param>
    /// <param name="worldY">Optional exact world Y position inside the tile.</param>
    /// <param name="radius">Tiles around the tile the NPCs appear in.</param>
    /// <param name="count">How many are kept alive by day.</param>
    /// <param name="nightCount">How many are kept alive by night.</param>
    /// <param name="also">Other kinds that appear there too.</param>
    /// <param name="nightX">The tile X the NPC walks to at night.</param>
    /// <param name="nightY">The tile Y the NPC walks to at night.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "place_npc"),
        Description(
            "Place an NPC definition on a free map tile and write its tile mirror. Optional respawnSeconds overrides the definition delay; omit to inherit. Optional worldX and worldY place it at an exact point between tile centers. radius, count, nightCount and also make it a spawn area that keeps several NPCs of one or more kinds alive. nightX and nightY are where a calm NPC walks when night falls."
        )
    ]
    public Task<string> PlaceNpc(
        string project,
        [Description("Map UUID")] string map,
        [Description("NPC definition UUID")] string npc,
        [Description("Tile X")] int x,
        [Description("Tile Y")] int y,
        [Description("Optional respawn delay override in seconds")] int? respawnSeconds = null,
        [Description("Optional exact world X position")] int? worldX = null,
        [Description("Optional exact world Y position")] int? worldY = null,
        [Description("Tiles around the tile the NPCs appear in")] int radius = 0,
        [Description("How many are kept alive by day")] int count = 1,
        [Description("How many are kept alive by night; omit for the same")] int? nightCount = null,
        [Description("Other NPC UUIDs that appear there too, each with an optional :weight")] string[]? also = null,
        [Description("Tile X walked to at night")] int? nightX = null,
        [Description("Tile Y walked to at night")] int? nightY = null,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.PlaceNpc(
                            ParseMapId(map),
                            ParseId(npc, "npc"),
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
                        return Mutation(FormattableString.Invariant($"place npc at {x},{y}"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Puts a copy of a map event on a map.</summary>
    [
        McpServerTool(Name = "place_event"),
        Description(
            "Put a copy of an event definition (kind 'event') on a map. width and height make it cover an area, such as a gate or a trap floor."
        )
    ]
    public Task<string> PlaceEvent(
        string project,
        [Description("Map UUID")] string map,
        [Description("Event definition UUID")] string eventId,
        [Description("Left tile")] int x,
        [Description("Top tile")] int y,
        [Description("Tiles across")] int width = 1,
        [Description("Tiles down")] int height = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            FormattableString.Invariant($"place event at {x},{y}"),
                            content.PlaceEvent(ParseMapId(map), ParseId(eventId, "event"), x, y, width, height)
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Removes the events that cover a tile.</summary>
    [McpServerTool(Name = "remove_event"), Description("Remove the map events that cover a tile.")]
    public Task<string> RemoveEvent(
        string project,
        [Description("Map UUID")] string map,
        [Description("Tile X")] int x,
        [Description("Tile Y")] int y,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            FormattableString.Invariant($"remove event at {x},{y}"),
                            content.RemoveEvent(ParseMapId(map), x, y)
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Places a player or event spawn on a map tile.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="kind">The spawn kind: player or event.</param>
    /// <param name="facing">The facing: none, up, right, down or left.</param>
    /// <param name="id">Optional map-local spawn id.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "place_spawn"),
        Description(
            "Place a player or event spawn on a free map tile and write its tile mirror. Use place_npc for NPCs. The next free spawn id is assigned unless id is given."
        )
    ]
    public Task<string> PlaceSpawn(
        string project,
        [Description("Map UUID")] string map,
        [Description("Tile X")] int x,
        [Description("Tile Y")] int y,
        [Description("Spawn kind: player or event")] string kind = "player",
        [Description("Facing: none, up, right, down or left")] string facing = "down",
        [Description("Optional spawn id")] int? id = null,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.PlaceSpawn(
                            ParseMapId(map),
                            x,
                            y,
                            ParseEnum<SpawnKind>(kind, "spawn kind"),
                            ParseEnum<Direction>(facing, "facing"),
                            id
                        );
                        return Mutation(FormattableString.Invariant($"place spawn at {x},{y}"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Places a warp on a map tile.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The source map UUID.</param>
    /// <param name="x">The source tile X coordinate.</param>
    /// <param name="y">The source tile Y coordinate.</param>
    /// <param name="targetMap">The destination map UUID.</param>
    /// <param name="targetX">The destination tile X coordinate.</param>
    /// <param name="targetY">The destination tile Y coordinate.</param>
    /// <param name="facing">The facing after the warp.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "place_warp"),
        Description(
            "Place a directed warp from a source map tile to a tile on another map and write its tile mirror. A tile can trigger one warp."
        )
    ]
    public Task<string> PlaceWarp(
        string project,
        [Description("Source map UUID")] string map,
        [Description("Source tile X")] int x,
        [Description("Source tile Y")] int y,
        [Description("Destination map UUID")] string targetMap,
        [Description("Destination tile X")] int targetX,
        [Description("Destination tile Y")] int targetY,
        [Description("Facing after the warp: none, up, right, down or left")] string facing = "down",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                    {
                        var result = content.PlaceWarp(
                            ParseMapId(map),
                            x,
                            y,
                            ParseMapId(targetMap),
                            targetX,
                            targetY,
                            ParseEnum<Direction>(facing, "facing")
                        );
                        return Mutation(FormattableString.Invariant($"place warp at {x},{y}"), result);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Chooses whether each party or player gets their own copy of a map.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="copies">shared, party or player.</param>
    /// <param name="resetSeconds">The wait before an empty copy closes.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "set_map_copies"),
        Description(
            "Make a map private: with copies 'party' every party gets its own copy of it (a lone player gets one alone), with 'player' every player does, 'shared' turns that off. Warps into the map then lead each to their own copy, and leaving the party sends the leaver outside. An empty copy closes after resetSeconds (default 60) and starts fresh next time. Limit who may enter with conditions on the warp."
        )
    ]
    public Task<string> SetMapCopies(
        string project,
        [Description("Map UUID")] string map,
        [Description("shared, party or player")] string copies,
        [Description("Seconds before an empty copy closes, 0 to 86400; omit for 60")] int? resetSeconds = null,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            "set map copies",
                            content.SetMapCopies(ParseMapId(map), ParseEnum<MapCopies>(copies, "copies"), resetSeconds)
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Sets whether a map shows the corner minimap and an optional custom picture.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="enabled">Whether the minimap is shown while players are on this map.</param>
    /// <param name="picture">Optional texture asset UUID drawn instead of the map's tiles; empty clears it.</param>
    /// <param name="fog">Whether places a character has not been to are covered.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "set_map_minimap"),
        Description(
            "Turn the corner minimap on or off for a map, or give a texture asset UUID to draw instead of the map's tiles. Pass picture=\"\" to draw the map's own tiles."
        )
    ]
    public Task<string> SetMapMinimap(
        string project,
        [Description("Map UUID")] string map,
        [Description("Whether the minimap is shown on this map")] bool enabled = true,
        [Description("Optional texture asset UUID drawn instead of the map's tiles")] string picture = "",
        [Description("Whether places a character has not been to are covered")] bool fog = true,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            "set map minimap",
                            content.SetMapMinimap(
                                ParseMapId(map),
                                enabled,
                                OptionalId(picture, "picture asset") is { } id ? new AssetId(id) : null,
                                fog
                            )
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Removes an NPC placement on a tile.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "remove_npc"),
        Description("Remove the NPC placement on a map tile and clear its tile mirror.")
    ]
    public Task<string> RemoveNpc(
        string project,
        string map,
        int x,
        int y,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            FormattableString.Invariant($"remove npc at {x},{y}"),
                            content.RemoveNpc(ParseMapId(map), x, y)
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Removes a spawn point.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="spawnId">The map-local spawn identifier.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "remove_spawn"),
        Description("Remove a named spawn point by its map-local id and clear its tile mirror.")
    ]
    public Task<string> RemoveSpawn(
        string project,
        string map,
        int spawnId,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            FormattableString.Invariant($"remove spawn {spawnId}"),
                            content.RemoveSpawn(ParseMapId(map), spawnId)
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Removes a warp starting on a tile.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="x">The source tile X coordinate.</param>
    /// <param name="y">The source tile Y coordinate.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The save result.</returns>
    [
        McpServerTool(Name = "remove_warp"),
        Description("Remove the warp that starts on a map tile and clear its tile mirror.")
    ]
    public Task<string> RemoveWarp(
        string project,
        string map,
        int x,
        int y,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content =>
                        Mutation(
                            FormattableString.Invariant($"remove warp at {x},{y}"),
                            content.RemoveWarp(ParseMapId(map), x, y)
                        ),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    /// <summary>Shows a small text picture of a map area.</summary>
    /// <param name="project">The project folder path.</param>
    /// <param name="map">The map UUID.</param>
    /// <param name="x">Optional left tile X.</param>
    /// <param name="y">Optional top tile Y.</param>
    /// <param name="width">Optional width in tiles.</param>
    /// <param name="height">Optional height in tiles.</param>
    /// <param name="cancellationToken">Cancels waiting for the project lock or the tool call.</param>
    /// <returns>The text map and list of placed things.</returns>
    [
        McpServerTool(Name = "show_map"),
        Description(
            "Show a small text view of a map: '#' blocked, '.' walkable, 'N' NPC placement, 'W' warp, 'P' player spawn, 'E' event spawn, 'S' other spawn, '=' bridge, '^' stairs. Optional x/y/width/height selects an area; by default up to 78x30 tiles are shown. Lists NPC placements, spawns and warps below the grid."
        )
    ]
    public Task<string> ShowMap(
        string project,
        [Description("Map UUID")] string map,
        [Description("Optional left tile X")] int? x = null,
        [Description("Optional top tile Y")] int? y = null,
        [Description("Optional width in tiles (default up to 78)")] int? width = null,
        [Description("Optional height in tiles (default up to 30)")] int? height = null,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
            await projects
                .WithProjectAsync(
                    project,
                    content => ShowMapText(content, ParseMapId(map), x, y, width, height),
                    cancellationToken
                )
                .ConfigureAwait(false)
        );

    private static string ProjectSummary(ContentProject project)
    {
        var snapshot = project.Snapshot;
        var root = new JsonObject
        {
            ["root"] = project.Root,
            ["revision"] = snapshot.Revision.Value.ToString("D"),
            ["maps"] = snapshot.Maps.Count,
            ["assets"] = snapshot.Assets.Count,
            ["fallbackLocale"] = snapshot.Localization.FallbackLocale,
            ["locales"] = snapshot.Localization.SortedLocales.Length,
            ["localizationEntries"] = snapshot.Localization.Locales.Values.Sum(static catalog => catalog.Count),
            ["hasChanges"] = project.CanUndo,
            ["undoSteps"] = project.UndoDepth,
        };
        foreach (var type in project.Types)
        {
            root[type.ListName] = type.Items(snapshot.Definitions).Count;
        }

        return Pretty(root);
    }

    private static IReadOnlyList<Assembly> LoadProjectModules(string root, List<string> notes)
    {
        var modulesPath = ContentPaths.ResolveInsideProject(root, ModuleFolder.Name);
        if (File.Exists(modulesPath))
        {
            throw new ContentToolException(
                "content.modules.invalid",
                "The project's modules path is a file, not a folder."
            );
        }

        if (!Directory.Exists(modulesPath))
        {
            return [];
        }

        foreach (var file in Directory.EnumerateFiles(modulesPath, "*.dll").Order(StringComparer.Ordinal))
        {
            var relative = FormattableString.Invariant($"{ModuleFolder.Name}/{Path.GetFileName(file)}");
            ContentPaths.ResolveInsideProject(root, relative);
        }

        var skipped = new List<string>();
        try
        {
            var modules = ModuleFolder.Load(
                root,
                skipped.Add,
                "CryBits.Simulation",
                "CryBits.Gameplay.Server",
                "CryBits.Server",
                "CryBits.Persistence"
            );
            foreach (var file in skipped)
            {
                notes.Add(
                    FormattableString.Invariant($"Skipped module assembly '{file}': it belongs to another side.")
                );
            }

            return modules;
        }
        catch (ModuleException exception)
        {
            notes.Add(exception.Message);
            return [];
        }
    }

    private static string ListAssetsCore(ContentProject content)
    {
        var snapshot = content.Snapshot;
        var entries = new Dictionary<Guid, (string? Path, string? Kind)>();
        foreach (var entry in content.ReadAssetManifest())
        {
            entries[entry.Id.Value] = (entry.Path, entry.Kind);
        }

        var array = new JsonArray();
        foreach (var asset in snapshot.Assets.Items)
        {
            entries.TryGetValue(asset.Id.Value, out var manifestEntry);
            array.Add(
                new JsonObject
                {
                    ["id"] = asset.Id.Value.ToString("D"),
                    ["path"] = manifestEntry.Path,
                    ["kind"] = asset.Kind.ToString().ToLowerInvariant(),
                    ["manifestKind"] = manifestEntry.Kind,
                    ["width"] = asset.Width,
                    ["height"] = asset.Height,
                }
            );
        }

        return Pretty(array);
    }

    private static string ShowMapText(ContentProject content, MapId mapId, int? x, int? y, int? width, int? height)
    {
        var snapshot = content.Snapshot;
        if (!snapshot.Maps.TryGet(mapId, out var map))
        {
            throw new ContentToolException(
                "content.map.not-found",
                FormattableString.Invariant($"No map with id '{mapId.Value:D}' exists. Use list_maps to see the ids.")
            );
        }

        var definition = map.Definition;
        var bounds = definition.Bounds;
        var startX = x ?? bounds.X;
        var startY = y ?? bounds.Y;
        var columns = width ?? Math.Min(bounds.Width, 78);
        var rows = height ?? Math.Min(bounds.Height, 30);
        if (columns <= 0 || rows <= 0)
        {
            throw new ContentToolException(
                "content.map.region-invalid",
                "The map view width and height must be positive."
            );
        }

        if (
            startX < bounds.X
            || startY < bounds.Y
            || (long)startX + columns > bounds.Right
            || (long)startY + rows > bounds.Bottom
        )
        {
            throw new ContentToolException(
                "content.map.region-invalid",
                FormattableString.Invariant(
                    $"The view {columns}x{rows} at {startX},{startY} leaves the map bounds {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y}."
                )
            );
        }

        if (columns > 200 || rows > 100)
        {
            throw new ContentToolException(
                "content.map.region-too-large",
                "Show at most 200 columns and 100 rows; pass x, y, width and height to pick a small area."
            );
        }

        var npcs = new Dictionary<TilePosition, NpcPlacement>();
        foreach (var placement in definition.Npcs)
        {
            npcs[placement.Position] = placement;
        }

        var spawns = new Dictionary<TilePosition, SpawnPoint>();
        foreach (var spawn in definition.Spawns)
        {
            spawns.TryAdd(spawn.Position, spawn);
        }

        var warps = new Dictionary<TilePosition, WarpEdge>();
        foreach (var warp in definition.Warps)
        {
            warps[warp.From] = warp;
        }

        var text = new System.Text.StringBuilder();
        var name = snapshot.Localization.Get(definition.Name);
        text.AppendLine(
            FormattableString.Invariant(
                $"map/{mapId.Value:D} \"{name}\" bounds {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y} (showing {columns}x{rows} at {startX},{startY})"
            )
        );
        for (var row = 0; row < rows; row++)
        {
            var tileY = startY + row;
            var line = new char[columns];
            for (var column = 0; column < columns; column++)
            {
                var position = new TilePosition(startX + column, tileY);
                line[column] = Glyph(map, position, npcs, spawns, warps);
            }

            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{tileY, 4} |{new string(line)}|"));
        }

        text.AppendLine(
            "layers, bottom to top: "
                + string.Join(
                    ", ",
                    definition
                        .DrawOrder()
                        .Select(static layer =>
                            $"{layer.Name} ({(layer.Kind == MapLayerKind.Ground ? "ground" : "fringe")})"
                        )
                )
        );
        text.AppendLine(
            "legend: # blocked, . walkable, N NPC, W warp, P player spawn, E event spawn, = bridge, ^ stairs"
        );
        if (definition.Npcs.Length > 0)
        {
            text.AppendLine("npcs:");
            foreach (var placement in definition.Npcs)
            {
                var npcName = snapshot.Definitions.Npcs.TryGet(placement.Npc, out var npc)
                    ? snapshot.Localization.Get(npc.Name)
                    : placement.Npc.Value.ToString("D");
                text.AppendLine(
                    FormattableString.Invariant(
                        $"  ({placement.Position.X},{placement.Position.Y}) {npcName} [{placement.Npc.Value:D}]"
                    )
                );
            }
        }

        if (definition.Spawns.Length > 0)
        {
            text.AppendLine("spawns:");
            foreach (var spawn in definition.Spawns)
            {
                text.AppendLine(
                    FormattableString.Invariant(
                        $"  id {spawn.Id} at ({spawn.Position.X},{spawn.Position.Y}) {spawn.Kind.ToString().ToLowerInvariant()} facing {spawn.Facing.ToString().ToLowerInvariant()}"
                    )
                );
            }
        }

        if (definition.Warps.Length > 0)
        {
            text.AppendLine("warps:");
            foreach (var warp in definition.Warps)
            {
                text.AppendLine(
                    FormattableString.Invariant(
                        $"  ({warp.From.X},{warp.From.Y}) -> map/{warp.Target.Map.Value:D} at ({warp.Target.Position.X},{warp.Target.Position.Y}) facing {warp.Target.Facing.ToString().ToLowerInvariant()}"
                    )
                );
            }
        }

        return text.ToString().TrimEnd();
    }

    private static char Glyph(
        MapContent map,
        TilePosition position,
        Dictionary<TilePosition, NpcPlacement> npcs,
        Dictionary<TilePosition, SpawnPoint> spawns,
        Dictionary<TilePosition, WarpEdge> warps
    )
    {
        if (npcs.ContainsKey(position))
        {
            return 'N';
        }

        if (warps.ContainsKey(position))
        {
            return 'W';
        }

        if (spawns.TryGetValue(position, out var spawn))
        {
            return spawn.Kind switch
            {
                SpawnKind.Player => 'P',
                SpawnKind.Event => 'E',
                _ => 'S',
            };
        }

        var coord = TileGeometry.ChunkOf(position);
        if (
            map.TryGetChunk(coord, out var floored)
            && floored.TryGetAttribute(TileGeometry.LocalIndex(position), out var floor)
            && (floor.Bridge || floor.Stairs)
        )
        {
            return floor.Bridge ? '=' : '^';
        }

        if (
            map.TryGetChunk(coord, out var chunk)
            && chunk.Collision.IsBlocked(
                TileGeometry.LocalX(TileGeometry.LocalIndex(position)),
                TileGeometry.LocalY(TileGeometry.LocalIndex(position))
            )
        )
        {
            return '#';
        }

        return '.';
    }

    private static string Mutation(string label, ContentEditResult result)
    {
        var text = new System.Text.StringBuilder();
        if (result.Validation.HasErrors)
        {
            text.Append(
                FormattableString.Invariant($"{label}: staged, not saved because the draft has validation errors")
            );
        }
        else if (result.Saved)
        {
            text.Append(FormattableString.Invariant($"{label}: saved"));
        }
        else
        {
            text.Append(FormattableString.Invariant($"{label}: no changes"));
        }

        if (result.Files.Count > 0)
        {
            text.Append(FormattableString.Invariant($"\nfiles: {string.Join(", ", result.Files)}"));
        }

        if (result.Validation.Diagnostics.Length > 0)
        {
            text.Append('\n').Append(FormatDiagnostics(result.Validation.Diagnostics));
        }

        return text.ToString();
    }

    private static string FormatValidation(WorkspaceValidationResult validation)
    {
        if (validation.Diagnostics.Length == 0)
        {
            return "ok: no problems (0 errors, 0 warnings)";
        }

        var text = new System.Text.StringBuilder();
        if (validation.HasErrors)
        {
            text.Append(
                FormattableString.Invariant($"{validation.ErrorCount} error(s), {validation.WarningCount} warning(s)")
            );
        }
        else
        {
            text.Append(FormattableString.Invariant($"ok: {validation.WarningCount} warning(s), 0 errors"));
        }

        text.Append('\n').Append(FormatDiagnostics(validation.Diagnostics));
        return text.ToString();
    }

    private static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(
            '\n',
            diagnostics.Select(static diagnostic =>
                FormattableString.Invariant(
                    $"{diagnostic.Severity.ToString().ToLowerInvariant()} {diagnostic.Code}{(string.IsNullOrEmpty(diagnostic.Source) ? string.Empty : $" [{diagnostic.Source}]")}: {diagnostic.Message}"
                )
            )
        );

    private static JsonObject ParseObject(string json, string what)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ContentToolException("content.json.empty", $"The {what} JSON object is required.");
        }

        try
        {
            var node = JsonNode.Parse(
                json,
                nodeOptions: null,
                documentOptions: new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                }
            );
            return node as JsonObject
                ?? throw new ContentToolException("content.json.type", $"The {what} must be a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new ContentToolException(
                "content.json.invalid",
                $"The {what} is not valid JSON: {exception.Message}",
                exception
            );
        }
    }

    private static string Pretty(JsonNode node) => node.ToJsonString(Indented);

    private static Guid ParseId(string? text, string label)
    {
        if (!Guid.TryParse(text, out var id) || id == Guid.Empty)
        {
            throw new ContentToolException(
                "content.id.invalid",
                FormattableString.Invariant($"'{text}' is not a valid non-empty {label} UUID.")
            );
        }

        return id;
    }

    private static MapId ParseMapId(string? text) => new(ParseId(text, "map"));

    private static Guid? OptionalId(string? text, string label) =>
        string.IsNullOrWhiteSpace(text) ? null : ParseId(text, label);

    private static TEnum ParseEnum<TEnum>(string? text, string label)
        where TEnum : struct, Enum
    {
        if (
            !string.IsNullOrWhiteSpace(text)
            && Enum.TryParse<TEnum>(text.Trim(), ignoreCase: true, out var value)
            && Enum.IsDefined(value)
        )
        {
            return value;
        }

        throw new ContentToolException(
            "content.enum.invalid",
            FormattableString.Invariant(
                $"'{text}' is not a valid {label}. Use one of: {string.Join(", ", Enum.GetNames<TEnum>().Select(static name => char.ToLowerInvariant(name[0]) + name[1..]))}."
            )
        );
    }

    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (ContentToolException exception)
        {
            throw new McpException(FormattableString.Invariant($"{exception.Code}: {exception.Message}"));
        }
        catch (ProjectFolderException exception)
        {
            throw new McpException(exception.Message);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or JsonException
                        or FormatException
                        or InvalidOperationException
            )
        {
            throw new McpException(exception.Message);
        }
    }
}
