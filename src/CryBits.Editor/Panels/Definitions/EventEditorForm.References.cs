using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    /// <summary>Whether the selected line plays a sound.</summary>
    public bool HasSound => Line is { IsHeader: false, Command: SoundCommand };

    /// <summary>The sound played.</summary>
    public int SoundIndex
    {
        get => Line?.Command is SoundCommand played ? _sounds.IndexOf(played.Sound) : -1;
        set
        {
            if (!_loading && HasSound && (uint)value < (uint)_sounds.Length && value != SoundIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new SoundCommand(_sounds[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line calls a shared event.</summary>
    public bool HasCall => Line is { IsHeader: false, Command: CallCommand };

    /// <summary>The event called.</summary>
    public int CallIndex
    {
        get => Line?.Command is CallCommand call ? _shared.IndexOf(call.Event) : -1;
        set
        {
            if (!_loading && HasCall && (uint)value < (uint)_shared.Length && value != CallIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new CallCommand(_shared[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line opens a shop.</summary>
    public bool HasShop => Line is { IsHeader: false, Command: ShopCommand };

    /// <summary>The shop opened.</summary>
    public int ShopIndex
    {
        get => Line?.Command is ShopCommand shop ? _shops.IndexOf(shop.Shop) : -1;
        set
        {
            if (!_loading && HasShop && (uint)value < (uint)_shops.Length && value != ShopIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new ShopCommand(_shops[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line opens a bank.</summary>
    public bool HasBank => Line is { IsHeader: false, Command: BankCommand };

    /// <summary>The bank opened.</summary>
    public int BankIndex
    {
        get => Line?.Command is BankCommand bank ? _banks.IndexOf(bank.Bank) : -1;
        set
        {
            if (!_loading && HasBank && (uint)value < (uint)_banks.Length && value != BankIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new BankCommand(_banks[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line opens a crafting place.</summary>
    public bool HasStation => Line is { IsHeader: false, Command: CraftingCommand };

    /// <summary>The crafting place opened.</summary>
    public int StationIndex
    {
        get => Line?.Command is CraftingCommand craft ? _stations.IndexOf(craft.Station) : -1;
        set
        {
            if (
                !_loading
                && HasStation
                && (uint)value < (uint)_stations.Length
                && value != StationIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new CraftingCommand(_stations[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line plays a cutscene.</summary>
    public bool HasScene => Line is { IsHeader: false, Command: CutsceneCommand };

    /// <summary>The cutscene played.</summary>
    public int SceneIndex
    {
        get => Line?.Command is CutsceneCommand scene ? _scenes.IndexOf(scene.Cutscene) : -1;
        set
        {
            if (
                !_loading
                && HasScene
                && (uint)value < (uint)_scenes.Length
                && value != SceneIndex
                && Line is { Command: CutsceneCommand played } line
            )
            {
                Replace(line.Block, line.Index, played with { Cutscene = _scenes[value] }, []);
            }
        }
    }

    /// <summary>Whether a character who has seen the cutscene sees it again.</summary>
    public bool SceneEveryTime
    {
        get => Line?.Command is CutsceneCommand { EveryTime: true };
        set
        {
            if (!_loading && Line is { Command: CutsceneCommand played } line && value != played.EveryTime)
            {
                Replace(line.Block, line.Index, played with { EveryTime = value }, []);
            }
        }
    }

    /// <summary>Whether the selected line changes the music.</summary>
    public bool HasMusic => Line is { IsHeader: false, Command: MusicCommand };

    /// <summary>The music chosen.</summary>
    public int MusicIndex
    {
        get => Line?.Command is MusicCommand music ? (music.Music.IsEmpty ? 0 : _tracks.IndexOf(music.Music) + 1) : -1;
        set
        {
            if (
                !_loading
                && HasMusic
                && value >= 0
                && value <= _tracks.Length
                && value != MusicIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new MusicCommand(value == 0 ? AssetId.Empty : _tracks[value - 1]), []);
            }
        }
    }
}
