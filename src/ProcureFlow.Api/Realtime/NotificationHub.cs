using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.JsonWebTokens;
using ProcureFlow.Application.Common;

namespace ProcureFlow.Api.Realtime;

/// <summary>Push only. Clients cannot call methods or choose a group, so each user hears only their own notifications.</summary>
public sealed class NotificationHub : Hub;

public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
}

public sealed class SignalRPusher(IHubContext<NotificationHub> hub) : INotificationPusher
{
    public Task PushAsync(Guid userId, NotificationPayload payload, CancellationToken ct) =>
        hub.Clients.User(userId.ToString()).SendAsync("notification", payload, ct);
}
