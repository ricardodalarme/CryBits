using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// Character list loading, creation, confirmed deletion, and entering the world.
/// </summary>
public sealed class CharacterSelectViewModelTests
{
    [Fact]
    public async Task Load_PopulatesTheListAndSelectsNothing()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok(
            [
                new CharacterSummary("c1", "Aria", 12, "Warrior"),
                new CharacterSummary("c2", "Bram", 11, "Ranger"),
            ]),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator());

        await viewModel.LoadAsync();

        Assert.Equal(2, viewModel.Characters.Count);
        Assert.Equal("Aria", viewModel.Characters[0].Name);
        Assert.Equal("Level 12 · Warrior", viewModel.Characters[0].Description);
        Assert.Null(viewModel.SelectedCharacter);
        Assert.True(viewModel.HasLoaded);
        Assert.False(viewModel.IsEmpty);
    }

    [Fact]
    public async Task Load_EmptyList_ShowsTheEmptyState()
    {
        var viewModel = new CharacterSelectViewModel(
            new RecordingSessionCommands { ListResult = CharacterListResult.Ok([]) },
            new RecordingNavigator());

        await viewModel.LoadAsync();

        Assert.True(viewModel.IsEmpty);
        Assert.False(viewModel.HasError);
    }

    [Fact]
    public async Task Load_Failure_ShowsTheServerMessageAndKeepsTheBusyFlagClear()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Fail("Character service unavailable."),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator());

        await viewModel.LoadAsync();

        Assert.True(viewModel.HasError);
        Assert.Equal("Character service unavailable.", viewModel.ErrorMessage);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task Create_InvalidName_IsRejectedWithoutARoundTrip()
    {
        var commands = new RecordingSessionCommands();
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator())
        {
            NewCharacterName = "1bad",
        };

        await viewModel.CreateCommand.ExecuteAsync();

        Assert.Equal(UiStrings.CharacterNameMustStartWithLetter, viewModel.ErrorMessage);
        Assert.Null(commands.LastCharacter);
    }

    [Fact]
    public async Task Create_TrimsTheName_AndRefreshesTheList()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok([new CharacterSummary("c1", "Aria", 1, "")]),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator())
        {
            NewCharacterName = "  Aria  ",
        };

        await viewModel.CreateCommand.ExecuteAsync();

        Assert.Equal("Aria", commands.LastCharacter);
        Assert.Equal(string.Empty, viewModel.NewCharacterName);
        Assert.Single(viewModel.Characters);
        Assert.Equal(1, commands.ListCount);
    }

    [Fact]
    public async Task Create_ServerRejection_IsShownAndTheDraftIsKept()
    {
        var commands = new RecordingSessionCommands
        {
            CreateResult = ClientCommandResult.Fail("That name is taken."),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator())
        {
            NewCharacterName = "Aria",
        };

        await viewModel.CreateCommand.ExecuteAsync();

        Assert.Equal("That name is taken.", viewModel.ErrorMessage);
        Assert.Equal("Aria", viewModel.NewCharacterName);
        Assert.Equal(0, commands.ListCount);
    }

    [Fact]
    public async Task Delete_RequiresConfirmation()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok([new CharacterSummary("c1", "Aria", 12, "Warrior")]),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator());
        await viewModel.LoadAsync();
        viewModel.SelectedCharacter = viewModel.Characters[0];

        viewModel.DeleteCommand.Execute(null);

        Assert.True(viewModel.HasPendingDeletion);
        Assert.Equal("Aria", viewModel.PendingDeletionName);
        Assert.Null(commands.LastCharacter);

        viewModel.CancelDeleteCommand.Execute(null);

        Assert.False(viewModel.HasPendingDeletion);
        Assert.Null(commands.LastCharacter);
    }

    [Fact]
    public async Task ConfirmDelete_CallsTheSessionAndReloads()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok([new CharacterSummary("c1", "Aria", 12, "Warrior")]),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator());
        await viewModel.LoadAsync();
        viewModel.SelectedCharacter = viewModel.Characters[0];
        viewModel.DeleteCommand.Execute(null);

        commands.ListResult = CharacterListResult.Ok([]);
        await viewModel.ConfirmDeleteCommand.ExecuteAsync();

        Assert.Equal("c1", commands.LastCharacter);
        Assert.False(viewModel.HasPendingDeletion);
        Assert.Empty(viewModel.Characters);
        Assert.True(viewModel.IsEmpty);
    }

    [Fact]
    public async Task ConfirmDelete_ServerFailure_KeepsTheConfirmationOpen()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok([new CharacterSummary("c1", "Aria", 12, "Warrior")]),
            DeleteResult = ClientCommandResult.Fail("You cannot delete your last character."),
        };
        var viewModel = new CharacterSelectViewModel(commands, new RecordingNavigator());
        await viewModel.LoadAsync();
        viewModel.SelectedCharacter = viewModel.Characters[0];
        viewModel.DeleteCommand.Execute(null);

        await viewModel.ConfirmDeleteCommand.ExecuteAsync();

        Assert.True(viewModel.HasPendingDeletion);
        Assert.Equal("You cannot delete your last character.", viewModel.ErrorMessage);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task EnterWorld_RequiresASelection()
    {
        var navigator = new RecordingNavigator();
        var viewModel = new CharacterSelectViewModel(new RecordingSessionCommands(), navigator);

        await viewModel.EnterWorldCommand.ExecuteAsync();

        Assert.Equal(UiStrings.CharacterRequired, viewModel.ErrorMessage);
        Assert.Equal(0, navigator.GameCount);
    }

    [Fact]
    public async Task EnterWorld_ServerFailure_DoesNotNavigate()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok([new CharacterSummary("c1", "Aria", 12, "Warrior")]),
            SelectResult = ClientCommandResult.Fail("Character is already in a zone."),
        };
        var navigator = new RecordingNavigator();
        var viewModel = new CharacterSelectViewModel(commands, navigator);
        await viewModel.LoadAsync();
        viewModel.SelectedCharacter = viewModel.Characters[0];

        await viewModel.EnterWorldCommand.ExecuteAsync();

        Assert.Equal("c1", commands.LastCharacter);
        Assert.Equal("Character is already in a zone.", viewModel.ErrorMessage);
        Assert.Equal(0, navigator.GameCount);
    }

    [Fact]
    public async Task EnterWorld_Success_NavigatesToTheGame()
    {
        var commands = new RecordingSessionCommands
        {
            ListResult = CharacterListResult.Ok([new CharacterSummary("c1", "Aria", 12, "Warrior")]),
        };
        var navigator = new RecordingNavigator();
        var viewModel = new CharacterSelectViewModel(commands, navigator);
        await viewModel.LoadAsync();
        viewModel.SelectedCharacter = viewModel.Characters[0];

        await viewModel.EnterWorldCommand.ExecuteAsync();

        Assert.Equal(1, navigator.GameCount);
    }

    [Fact]
    public async Task Back_DisconnectsAndReturnsToLogin()
    {
        var commands = new RecordingSessionCommands();
        var navigator = new RecordingNavigator();
        var viewModel = new CharacterSelectViewModel(commands, navigator);

        await viewModel.BackCommand.ExecuteAsync();

        Assert.Equal(1, commands.DisconnectCount);
        Assert.Equal(1, navigator.LoginCount);
    }
}
