using MahjongSessionKeeper.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MahjongSessionKeeper.Api.Sessions;

/// <summary>
/// Live updates for displays. Every connection hears "SessionsChanged" when the list changes;
/// after <see cref="Watch"/> it also gets "SessionUpdated" with the session each time it changes,
/// and "SessionDeleted" when it is removed.
/// </summary>
[Authorize(Policy = AllowedUserRequirement.Policy)]
public sealed class SessionHub : Hub
{
    public const string Path = "/hubs/sessions";

    public static string Group(Guid id) => $"session:{id:N}";

    public async Task Watch(Guid id, Guid? previous)
    {
        if (previous is { } old && old != id) await Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(old));
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(id));
    }

    public Task Unwatch(Guid id) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(id));
}
