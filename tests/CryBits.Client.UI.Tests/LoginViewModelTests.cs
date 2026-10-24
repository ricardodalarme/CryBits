using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// Login validation, busy state, failure paths, and password hygiene.
/// </summary>
public sealed class LoginViewModelTests
{
    [Fact]
    public void EmptyFields_AreRejectedBeforeTheSessionIsTouched()
    {
        var commands = new RecordingSessionCommands();
        var navigator = new RecordingNavigator();
        var viewModel = new LoginViewModel(commands, navigator);

        viewModel.SubmitCommand.Execute(null);

        Assert.Equal(UiStrings.UsernameRequired, viewModel.ErrorMessage);
        Assert.Null(commands.LastUsername);
        Assert.Equal(0, navigator.CharacterSelectCount);
    }

    [Fact]
    public void InvalidUsername_IsRejectedWithoutARoundTrip()
    {
        var commands = new RecordingSessionCommands();
        var viewModel = new LoginViewModel(commands, new RecordingNavigator())
        {
            Username = "ab",
            Password = "secret12",
        };

        viewModel.SubmitCommand.Execute(null);

        Assert.Equal(UiStrings.UsernameTooShort, viewModel.ErrorMessage);
        Assert.Equal(string.Empty, viewModel.Password);
        Assert.Null(commands.LastUsername);
    }

    [Theory]
    [InlineData("", UiStrings.PasswordRequired)]
    [InlineData("12345", UiStrings.PasswordTooShort)]
    public void ShortPassword_IsRejected(string password, string expected)
    {
        var viewModel = new LoginViewModel(new RecordingSessionCommands(), new RecordingNavigator())
        {
            Username = "valid_name",
            Password = password,
        };

        viewModel.SubmitCommand.Execute(null);

        Assert.Equal(expected, viewModel.ErrorMessage);
        Assert.Equal(string.Empty, viewModel.Password);
    }

    [Fact]
    public void UsernameWithIllegalCharacters_IsRejected()
    {
        var viewModel = new LoginViewModel(new RecordingSessionCommands(), new RecordingNavigator())
        {
            Username = "bad name",
            Password = "secret12",
        };

        viewModel.SubmitCommand.Execute(null);

        Assert.Equal(UiStrings.UsernameInvalid, viewModel.ErrorMessage);
    }

    [Fact]
    public async Task SuccessfulLogin_NavigatesAndClearsThePassword()
    {
        var commands = new RecordingSessionCommands();
        var navigator = new RecordingNavigator();
        var viewModel = new LoginViewModel(commands, navigator)
        {
            Username = "  valid_name  ",
            Password = "secret12",
        };

        await viewModel.SubmitCommand.ExecuteAsync();

        Assert.Equal("valid_name", commands.LastUsername);
        Assert.Equal("secret12", commands.LastPassword);
        Assert.Equal(string.Empty, viewModel.Password);
        Assert.Equal(1, navigator.CharacterSelectCount);
        Assert.False(viewModel.HasError);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task FailedLogin_ShowsTheServerMessageAndClearsThePassword()
    {
        var commands = new RecordingSessionCommands
        {
            LoginResult = ClientCommandResult.Fail("Wrong account or password."),
        };
        var navigator = new RecordingNavigator();
        var viewModel = new LoginViewModel(commands, navigator)
        {
            Username = "valid_name",
            Password = "secret12",
        };

        await viewModel.SubmitCommand.ExecuteAsync();

        Assert.Equal("Wrong account or password.", viewModel.ErrorMessage);
        Assert.Equal(string.Empty, viewModel.Password);
        Assert.Equal(0, navigator.CharacterSelectCount);
        Assert.False(viewModel.IsBusy);
        Assert.DoesNotContain("secret12", viewModel.ErrorMessage!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnexpectedFault_IsReportedAsTheGenericMessage()
    {
        var commands = new ThrowingSessionCommands();
        var viewModel = new LoginViewModel(commands, new RecordingNavigator())
        {
            Username = "valid_name",
            Password = "secret12",
        };

        await viewModel.SubmitCommand.ExecuteAsync();

        Assert.Equal(UiStrings.UnexpectedFailure, viewModel.ErrorMessage);
        Assert.Equal(string.Empty, viewModel.Password);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task FailureMessages_NeverContainThePassword()
    {
        var commands = new RecordingSessionCommands
        {
            LoginResult = ClientCommandResult.Fail("Account locked."),
        };
        var viewModel = new LoginViewModel(commands, new RecordingNavigator())
        {
            Username = "valid_name",
            Password = "Sup3rSecretMarker",
        };

        await viewModel.SubmitCommand.ExecuteAsync();

        Assert.Equal("Account locked.", viewModel.ErrorMessage);
        Assert.DoesNotContain("Sup3rSecretMarker", viewModel.ErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(string.Empty, viewModel.Password);
    }

    [Fact]
    public void ValidationFailureMessages_NeverContainThePassword()
    {
        var viewModel = new LoginViewModel(new RecordingSessionCommands(), new RecordingNavigator())
        {
            Username = "ab",
            Password = "Sup3rSecretMarker",
        };

        viewModel.SubmitCommand.Execute(null);

        Assert.Equal(UiStrings.UsernameTooShort, viewModel.ErrorMessage);
        Assert.DoesNotContain("Sup3rSecretMarker", viewModel.ErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(string.Empty, viewModel.Password);
    }

    [Fact]
    public void CanSubmit_TracksTheFieldsAndTheBusyState()
    {
        var viewModel = new LoginViewModel(new RecordingSessionCommands(), new RecordingNavigator());

        Assert.False(viewModel.CanSubmit);
        Assert.False(viewModel.SubmitCommand.CanExecute(null));

        viewModel.Username = "valid_name";
        Assert.False(viewModel.CanSubmit);

        viewModel.Password = "secret12";
        Assert.True(viewModel.CanSubmit);
        Assert.True(viewModel.SubmitCommand.CanExecute(null));

        viewModel.ClearPassword();
        Assert.False(viewModel.CanSubmit);
    }

    /// <summary>A session port whose login throws an unexpected exception.</summary>
    private sealed class ThrowingSessionCommands : IClientSessionCommands
    {
        public Task<ClientCommandResult> LoginAsync(
            string username,
            string password,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("transport exploded");

        public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ClientCommandResult> CreateCharacterAsync(
            string name,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ClientCommandResult> DeleteCharacterAsync(
            string characterId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ClientCommandResult> SelectCharacterAsync(
            string characterId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ClientCommandResult> SendChatAsync(
            string message,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
