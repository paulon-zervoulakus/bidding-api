
using System.Collections.Concurrent;
using System.Security.Claims;
using biddingServer.Attributes;
using biddingServer.dto.Hubs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace SignalR.Hubs.Account
{
    [Authorize]
    public class AuctionAccount : Hub
    {
        private static ConcurrentDictionary<string, HashSet<string>> _accountGroup = new();
        private readonly IHelperService _helperService;
        private readonly ConcurrentDictionary<string, RoomUsersDTO> _connections = new();
        public AuctionAccount(
            ConcurrentDictionary<string, HashSet<string>> accountGroup,
            IHelperService helperService,
            ConcurrentDictionary<string, RoomUsersDTO> connections)
        {
            _accountGroup = accountGroup;
            _helperService = helperService;
            _connections = connections;
        }

        public override async Task OnConnectedAsync()
        {
            if (!int.TryParse(
                Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                out int userId))
            {
                throw new HubException("Invalid user ID.");
            }

            var connectedUser = new RoomUsersDTO
            {
                Email = Context.User?.Identity?.Name,
                Fullname = Context.User?.Claims.FirstOrDefault(c => c.Type == "FullName")?.Value,
                UserName = Context.User?.Claims.FirstOrDefault(c => c.Type == "UserName")?.Value,
                AvatarSrc = "",
                UserId = userId
            };
            if (connectedUser.Email != null)
            {
                // Console.WriteLine("OnConnectedAsync: " + Context.ConnectionId);
                _connections[Context.ConnectionId] = connectedUser;
                Console.WriteLine("BiddingHub : OnConnectedAsync : " + connectedUser.UserName);

            }

            await base.OnConnectedAsync();
        }
        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            var disconnectedId = Context.ConnectionId;

            var disconnectedUser = _connections[disconnectedId];

            if (_accountGroup.TryRemove(Context.ConnectionId, out _))
            {
                Console.WriteLine("BiddingHub : OnDisconnectedAsync : " + disconnectedUser.UserName);

            }

            await base.OnDisconnectedAsync(exception);
        }
        [ValidateSignalRToken]
        public async Task RegisterAccountAuctionRoomList()
        {
            if (_connections.TryGetValue(
                Context.ConnectionId,
                out var connectedUser))
            {
                var accountGroup = _helperService.EncodeAccountProfile("account", connectedUser.UserId ?? 0, connectedUser.UserName ?? "");
                await Groups.AddToGroupAsync(Context.ConnectionId, accountGroup);
            }
            else
            {
                throw new HubException("Invalid user connection.");
            }
        }
        public async Task UnregisterAccountAuctionRoomList()
        {
            if (_connections.TryGetValue(
                Context.ConnectionId,
                out var connectedUser))
            {
                var accountGroup = _helperService.EncodeAccountProfile("account", connectedUser.UserId ?? 0, connectedUser.UserName ?? "");
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, accountGroup);

                if (_accountGroup.TryGetValue(Context.ConnectionId, out var groups))
                {
                    groups.Remove(accountGroup);
                    if (groups.Count == 0)
                        _accountGroup.TryRemove(Context.ConnectionId, out _);
                }
            }
            else
            {
                throw new HubException("Invalid user connection.");
            }
        }

    }

}