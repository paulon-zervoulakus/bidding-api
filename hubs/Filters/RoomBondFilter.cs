using System.Reflection;
using System.Security.Claims;
using biddingServer.Attributes;
using biddingServer.dto.Hubs;
using Microsoft.AspNetCore.SignalR;

using biddingServer.services.wallet;
using System.Collections.Concurrent;

public sealed class RoomBondFilter : IHubFilter
{
    private readonly IWalletService _walletService;
    private readonly ConcurrentDictionary<string, RoomUsersDTO> _connections;
    public RoomBondFilter(IWalletService walletService, ConcurrentDictionary<string, RoomUsersDTO> connections)
    {
        _walletService = walletService;
        _connections = connections;
    }
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext ctx,
        Func<HubInvocationContext,
        ValueTask<object?>> next
    )
    {
        // Only run for methods marked with the attribute
        if (ctx.HubMethod.GetCustomAttributes<ValidateRoomBondAttribute>() is null)
            return await next(ctx);

        var dto = ctx.HubMethodArguments.OfType<AuctionRoomProductBid>().FirstOrDefault()
            ?? throw new HubException("Invalid bid payload.");

        var userId = int.Parse(ctx.Context.User!.FindFirstValue(ClaimTypes.NameIdentifier)!);

        if (_connections.TryGetValue(ctx.Context.ConnectionId, out var connectedUser))
        {
            // Your bond check here (RoomId / GroupName come from the payload)
            var ok = await _walletService.HasValidBondAsync(userId, connectedUser.RoomId ?? 0, dto.RoomProductId);
            if (!ok) throw new HubException("A bond is required to bid in this room.");

            return await next(ctx);

        }
        else
        {
            throw new HubException("User not connected.");
        }
    }



}