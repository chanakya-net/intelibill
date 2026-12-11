using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Auth.Commands.ResetPassword;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Auth.Commands.ResetPassword;

public class ResetPasswordCommandHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IPasswordResetTokenRepository _passwordResetTokenRepository = Substitute.For<IPasswordResetTokenRepository>();
    private readonly IAuthSessionRepository _sessions = Substitute.For<IAuthSessionRepository>();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly IEmailOwnershipRepository _ownership = Substitute.For<IEmailOwnershipRepository>();
    private readonly IIdentityMailOutbox _mail = Substitute.For<IIdentityMailOutbox>();
    private readonly ResetPasswordCommandHandler _handler;

    public ResetPasswordCommandHandlerTests()
    {
        _ownership.BeginAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IAsyncDisposable>());
        _ownership.CommitAsync(Arg.Any<CancellationToken>()).Returns(true);
        _ownership.LockCurrentCredentialAsync(
            Arg.Any<Guid>(),
            Arg.Any<long>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>()).Returns(true);
        _mail.Enabled.Returns(true);
        _handler = new ResetPasswordCommandHandler(
            _userRepository,
            _passwordResetTokenRepository,
            _sessions,
            _passwordHasher,
            _ownership,
            _mail,
            TimeProvider.System);
    }

    [Fact]
    public async Task HandleAsync_UserNotFound_ReturnsError()
    {
        var command = new ResetPasswordCommand("test@test.com", "token123", "NewPass123!");
        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns((User?)null);

        var result = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Contains(result.Errors, e => e.Code == Errors.Auth.InvalidPasswordResetToken.Code);
    }

    [Fact]
    public async Task HandleAsync_NoValidResetToken_ReturnsError()
    {
        var command = new ResetPasswordCommand("test@test.com", "token123", "NewPass123!");
        var user = VerifiedUsers.CreateWithEmail(command.Email, "hash", "first", "last");

        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns(user);
        _passwordResetTokenRepository.GetValidByUserIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns((PasswordResetToken?)null);

        var result = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Contains(result.Errors, e => e.Code == Errors.Auth.InvalidPasswordResetToken.Code);
    }

    [Fact]
    public async Task HandleAsync_ExpiredToken_ReturnsGenericError()
    {
        var command = new ResetPasswordCommand("test@test.com", "token123", "NewPass123!");
        var user = VerifiedUsers.CreateWithEmail(command.Email, "hash", "first", "last");

        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns(user);
        _passwordResetTokenRepository.GetValidByUserIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns((PasswordResetToken?)null);

        var result = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Contains(result.Errors, e => e.Code == Errors.Auth.InvalidPasswordResetToken.Code);
    }

    [Fact]
    public async Task HandleAsync_UsedToken_ReturnsGenericError()
    {
        var command = new ResetPasswordCommand("test@test.com", "token123", "NewPass123!");
        var user = VerifiedUsers.CreateWithEmail(command.Email, "hash", "first", "last");

        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns(user);
        _passwordResetTokenRepository.GetValidByUserIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns((PasswordResetToken?)null);

        var result = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Contains(result.Errors, e => e.Code == Errors.Auth.InvalidPasswordResetToken.Code);
    }

    [Fact]
    public async Task HandleAsync_WrongTokenHash_ReturnsGenericError()
    {
        var command = new ResetPasswordCommand("test@test.com", "wrongtoken", "NewPass123!");
        var user = VerifiedUsers.CreateWithEmail(command.Email, "hash", "first", "last");
        var correctRawToken = "correcttoken";
        var hash = Convert.ToBase64String(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(correctRawToken)));
        var token = PasswordResetToken.Create(user.Id, hash, securityVersion: user.SecurityVersion, destination: user.Email!);

        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns(user);
        _passwordResetTokenRepository.GetValidByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(token);

        var result = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Contains(result.Errors, e => e.Code == Errors.Auth.InvalidPasswordResetToken.Code);
    }

    [Fact]
    public async Task HandleAsync_ValidToken_ResetsPasswordAndRevokesRefreshTokens()
    {
        // The handler hashes the raw token with SHA256; supply a matching hash
        var rawToken = "token123";
        var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));
        var command = new ResetPasswordCommand("test@test.com", rawToken, "NewPass123!");
        var user = VerifiedUsers.CreateWithEmail(command.Email, "oldHash", "first", "last");
        var token = PasswordResetToken.Create(user.Id, hash, securityVersion: user.SecurityVersion, destination: user.Email!);

        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns(user);
        _passwordResetTokenRepository.GetValidByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(token);
        _passwordHasher.Hash(command.NewPassword).Returns("newHashedPassword");

        var result = await _handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("newHashedPassword", user.PasswordHash);
        Assert.True(token.IsUsed);

        // Every device, with its refresh family, inside the transaction that writes the new
        // password: whoever is recovering the account cannot know which devices are signed in.
        await _sessions.Received(1).RevokeAllAsync(
            user.Id,
            null,
            "password-reset",
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
        await _ownership.Received(1).CommitAsync(Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _mail.QueuePasswordChangedNotice(user.Email!);
            _ownership.CommitAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_WrongToken_QueuesNoNotice()
    {
        var command = new ResetPasswordCommand("test@test.com", "wrongtoken", "NewPass123!");
        var user = VerifiedUsers.CreateWithEmail(command.Email, "hash", "first", "last");
        var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("correcttoken")));
        _userRepository.GetByEmailAsync(command.Email, Arg.Any<CancellationToken>()).Returns(user);
        _passwordResetTokenRepository.GetValidByUserIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(PasswordResetToken.Create(user.Id, hash, securityVersion: user.SecurityVersion, destination: user.Email!));

        _ = await _handler.HandleAsync(command, CancellationToken.None);

        _mail.DidNotReceiveWithAnyArgs().QueuePasswordChangedNotice(default!);
    }
}
