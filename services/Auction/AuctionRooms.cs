using DTO.Response.AuctionRoom;
using Microsoft.EntityFrameworkCore;
using DTO.Response.Product;
using biddingServer.Models;
using Microsoft.AspNetCore.Mvc;
using DTO.Request.AuctionRoom;
using DTO.Response.Account;
using Microsoft.AspNetCore.SignalR;
using biddingServer.services.wallet;
using DTO.Response.Wallet;
public interface IAuctionRoomService
{
    Task<List<AuctionRoomResponseDTO>> ManageAuctionRoomsAsync(int userId);
    Task<List<AuctionRoomResponseDTO>> PublicAuctionRoomsAsync(int userId);
    Task<List<AuctionRoomResponseDTO>> GetAuctionRoomsAsync(int userId);
    Task<AuctionRoomModel?> ExistingAuctionRoom(int RoomId, bool track = false);
    Task<ActionResult<AuctionRoomResponseDTO>> LeaveRoomAsync(int roomId, int userId);
    Task<ActionResult<AuctionRoomResponseDTO>> JoinRoomAsync(int roomId, int userId);
    Task<ActionResult<AuctionRoomResponseDTO>> SaveAuctionRoom(CreateAuctionRoomRequestDTO dto, int userId);
    Task<IActionResult> CloseAuctionRoom(int roomId, int userId);
    Task<bool> IsUserAuthorized(int roomId, int userId);
    Task<(AuctionRoomResponseDTO?, string?)> ProductBidPush(int productId, int roomId, int userId, decimal amount);
    Task<AuctionRoomResponseDTO> GetAuctionRoomByIdAsync(int roomId);

    Task<BidBondResponseDTO> DepositBondAsync(int roomId, int userId, decimal amount, PointType pointType);
    Task<BidBondResponseDTO> WithdrawBondAsync(int roomId, int userId);
    Task<BondStatusResponseDTO> GetBondStatusAsync(int roomId, int userId);

}
public class AuctionRoomService : IAuctionRoomService
{
    private readonly ApplicationDbContext _context;
    private readonly IAuctionEngineScheduler _scheduler;
    private readonly IWalletService _walletService;
    private readonly int _antiSnipeWindowSeconds;
    private readonly int _antiSnipeExtensionSeconds;
    public AuctionRoomService(ApplicationDbContext context, IAuctionEngineScheduler scheduler, IWalletService walletService, IConfiguration configuration)
    {
        _context = context;
        _scheduler = scheduler;
        _walletService = walletService;
        _antiSnipeWindowSeconds = configuration.GetValue("Auction:AntiSnipeWindowSeconds", 15);
        _antiSnipeExtensionSeconds = configuration.GetValue("Auction:AntiSnipeExtensionSeconds", 20);
    }
    public async Task<AuctionRoomResponseDTO> GetAuctionRoomByIdAsync(int roomId)
    {
        try
        {
            var room = await _context.AuctionRooms
            .Include(r => r.Host)
            .Include(r => r.Members)
            .Include(r => r.AuctionRoomProducts)
            .Where(r => r.Id == roomId)
            .Select(r => new AuctionRoomResponseDTO
            {
                Id = r.Id,
                GroupName = r.GroupName,
                Title = r.Title,
                Description = r.Description,
                HostId = r.HostId,
                HostUserName = r.Host!.UserName,
                Status = r.Status,
                Visibility = r.Visibility,
                CreatedAt = r.CreatedAt,
                MemberCount = r.Members != null ? r.Members.Count : 0,
                BondAmount = r.BondAmount,
                BondPointType = r.BondPointType,
                Members = r.Members != null ? r.Members.Select(m => new AuctionRoomMemberResponseDTO
                {
                    UserId = m.Id,
                    UserName = m.User != null ? m.User.UserName : "",
                    Email = m.User != null ? m.User.Email : "",
                    JoinedAt = m.JoinedAt
                }).ToList() : null,
                RoomProducts = r.AuctionRoomProducts == null ? null : r.AuctionRoomProducts.Select(rp => new AuctionRoomProductResponseDTO
                {
                    Id = rp.Id,
                    ProductId = rp.ProductId,
                    LastBidPrice = rp.LastBidPrice,
                    StartingBidPrice = rp.StartingBidPrice,
                    MinimumBidIncrement = rp.MinimumBidIncrement,
                    StartingBidTime = rp.StartingBidTime,
                    EndBidTime = rp.EndBidTime,
                    NumberOfBids = rp.NumberOfBids,
                    CurrentHighBidder = rp.CurrentHighBidder,
                    ProductDetails = rp.Product == null ? null : new ProductResponseDTO
                    {
                        Id = rp.Product.Id,
                        Title = rp.Product.Title,
                        Description = rp.Product.Description,
                        Price = rp.Product.Price,
                        Quantity = rp.Product.Quantity,
                        SKU = rp.Product.SKU,
                        IsSerializable = rp.Product.IsSerializable,
                        ProductCondition = rp.Product.ProductCondition,
                        CreatedAt = rp.Product.CreatedAt,
                        UpdatedAt = rp.Product.UpdatedAt
                    },
                    BidHistory = _context.Set<AuctionRoomProductTransactionModel>()
                        .Where(t => t.AuctionRoomProductId == rp.Id)
                        .OrderByDescending(t => t.BidTimestamp)
                        .Select(t => new AuctionRoomProductTransactionResponseDTO
                        {
                            Id = t.Id,
                            Bid = t.Bid,
                            BidTimestamp = t.BidTimestamp,
                            AuctionRoomProductId = t.AuctionRoomProductId,
                            CurrentBidder = t.CurrentBidder == null ? null : new BasicInfoDTO
                            {
                                Id = t.CurrentBidder.Id,
                                UserName = t.CurrentBidder.UserName,
                                Email = t.CurrentBidder.Email,
                                FullName = t.CurrentBidder.FullName,
                            }
                        })
                        .ToList()
                }).ToList()
            }).FirstOrDefaultAsync();

            return room ?? new AuctionRoomResponseDTO();
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            return new AuctionRoomResponseDTO();
        }
    }
    public async Task<List<AuctionRoomResponseDTO>> ManageAuctionRoomsAsync(int userId)
    {
        var rooms = await _context.AuctionRooms
        .Include(r => r.Host)
        .Include(r => r.Members)
        .Include(r => r.AuctionRoomProducts)
        .Where(r => r.HostId == userId)
        .Select(r => new AuctionRoomResponseDTO
        {
            Id = r.Id,
            GroupName = r.GroupName,
            Title = r.Title,
            Description = r.Description,
            HostId = r.HostId,
            HostUserName = r.Host!.UserName,
            Status = r.Status,
            Visibility = r.Visibility,
            CreatedAt = r.CreatedAt,
            MemberCount = r.Members != null ? r.Members.Count : 0,
            BondPointType = r.BondPointType,
            BondAmount = r.BondAmount,
            Members = r.Members != null ? r.Members.Select(m => new AuctionRoomMemberResponseDTO
            {
                UserId = m.Id,
                UserName = m.User != null ? m.User.UserName : "",
                Email = m.User != null ? m.User.Email : "",
                JoinedAt = m.JoinedAt
            }).ToList() : null,
            RoomProducts = r.AuctionRoomProducts == null ? null : r.AuctionRoomProducts.Select(rp => new AuctionRoomProductResponseDTO
            {
                ProductId = rp.ProductId,
                LastBidPrice = rp.LastBidPrice,
                StartingBidPrice = rp.StartingBidPrice,
                MinimumBidIncrement = rp.MinimumBidIncrement,
                StartingBidTime = rp.StartingBidTime,
                EndBidTime = rp.EndBidTime,
                NumberOfBids = rp.NumberOfBids,
                CurrentHighBidder = rp.CurrentHighBidder,
                ProductDetails = rp.Product == null ? null : new ProductResponseDTO
                {
                    Id = rp.Product.Id,
                    Title = rp.Product.Title,
                    Description = rp.Product.Description,
                    Price = rp.Product.Price,
                    Quantity = rp.Product.Quantity,
                    SKU = rp.Product.SKU,
                    IsSerializable = rp.Product.IsSerializable,
                    ProductCondition = rp.Product.ProductCondition,
                    CreatedAt = rp.Product.CreatedAt,
                    UpdatedAt = rp.Product.UpdatedAt
                }
            }).ToList()
        })
        .ToListAsync();
        return rooms;
    }
    public async Task<List<AuctionRoomResponseDTO>> PublicAuctionRoomsAsync(int userId)
    {
        var rooms = await _context.AuctionRooms
        .Include(r => r.Host)
        .Include(r => r.Members)
        .Include(r => r.AuctionRoomProducts)
        .Where(r => r.Status == RoomStatusEnum.Active && r.Visibility == RoomVisibilityEnum.Public)
        .Select(r => new AuctionRoomResponseDTO
        {
            Id = r.Id,
            GroupName = r.GroupName,
            Title = r.Title,
            Description = r.Description,
            HostId = r.HostId,
            HostUserName = r.Host!.UserName,
            Status = r.Status,
            Visibility = r.Visibility,
            CreatedAt = r.CreatedAt,
            BondPointType = r.BondPointType,
            BondAmount = r.BondAmount,
            MemberCount = r.Members != null ? r.Members.Count : 0,
            Members = r.Members == null ? null : r.Members.Select(rm => new AuctionRoomMemberResponseDTO
            {
                UserId = rm.UserId,
                UserName = rm.User == null ? "" : rm.User.UserName,
                Email = rm.User == null ? "" : rm.User.Email,
                JoinedAt = rm.JoinedAt
            }).ToList(),
            RoomProducts = r.AuctionRoomProducts == null ? null : r.AuctionRoomProducts.Select(rp => new AuctionRoomProductResponseDTO
            {
                ProductId = rp.ProductId,
                LastBidPrice = rp.LastBidPrice,
                StartingBidPrice = rp.StartingBidPrice,
                MinimumBidIncrement = rp.MinimumBidIncrement,
                StartingBidTime = rp.StartingBidTime,
                EndBidTime = rp.EndBidTime,
                NumberOfBids = rp.NumberOfBids,
                CurrentHighBidder = rp.CurrentHighBidder,
                ProductDetails = rp.Product == null ? null : new ProductResponseDTO
                {
                    Id = rp.Product.Id,
                    Title = rp.Product.Title,
                    Description = rp.Product.Description,
                    Price = rp.Product.Price,
                    Quantity = rp.Product.Quantity,
                    SKU = rp.Product.SKU,
                    IsSerializable = rp.Product.IsSerializable,
                    ProductCondition = rp.Product.ProductCondition,
                    CreatedAt = rp.Product.CreatedAt,
                    UpdatedAt = rp.Product.UpdatedAt
                }
            }).ToList()
        })
        .ToListAsync();
        return rooms;
    }
    public async Task<List<AuctionRoomResponseDTO>> GetAuctionRoomsAsync(int userId)
    {
        List<AuctionRoomResponseDTO> manageRoom = await ManageAuctionRoomsAsync(userId);
        List<AuctionRoomResponseDTO> publicRoom = await PublicAuctionRoomsAsync(userId);
        var response = manageRoom
            .Concat(publicRoom)
            .DistinctBy(r => r.Id)
            .ToList();
        return response;
    }
    public async Task<AuctionRoomModel?> ExistingAuctionRoom(int RoomId, bool asNoTrack = true)
    {
        IQueryable<AuctionRoomModel> query = _context.AuctionRooms
            .Include(r => r.Host)
            .Include(r => r.Members)
            .Include(r => r.AuctionRoomProducts!)
                .ThenInclude(rp => rp.Product);

        if (asNoTrack)
            query = query.AsNoTracking();

        return await query.FirstOrDefaultAsync(r => r.Id == RoomId);
    }
    public async Task<ActionResult<AuctionRoomResponseDTO>> LeaveRoomAsync(int roomId, int userId)
    {
        var room = await ExistingAuctionRoom(roomId);
        if (room is null) return new NotFoundObjectResult("Room not found!");

        var membership = room.Members?.FirstOrDefault(m => m.UserId == userId);
        if (membership is null) return new NotFoundObjectResult("Your not subscriber here.");

        _context.Remove(membership);
        await _context.SaveChangesAsync();
        return new AuctionRoomResponseDTO
        {
            Id = room.Id,
            GroupName = room.GroupName,
            Title = room.Title,
            Description = room.Description,
            HostId = room.HostId,
            HostUserName = room.Host!.UserName,
            Status = room.Status,
            Visibility = room.Visibility,
            CreatedAt = room.CreatedAt,
            BondPointType = room.BondPointType,
            BondAmount = room.BondAmount,
            MemberCount = room.Members != null ? room.Members.Count : 0,
            Members = room.Members == null ? null : room.Members.Select(rm => new AuctionRoomMemberResponseDTO
            {
                UserId = rm.UserId,
                UserName = rm.User == null ? "" : rm.User.UserName,
                Email = rm.User == null ? "" : rm.User.Email,
                JoinedAt = rm.JoinedAt
            }).ToList(),
            RoomProducts = room.AuctionRoomProducts == null ? null : room.AuctionRoomProducts.Select(rp => new AuctionRoomProductResponseDTO
            {
                ProductId = rp.ProductId,
                LastBidPrice = rp.LastBidPrice,
                StartingBidPrice = rp.StartingBidPrice,
                MinimumBidIncrement = rp.MinimumBidIncrement,
                StartingBidTime = rp.StartingBidTime,
                EndBidTime = rp.EndBidTime,
                NumberOfBids = rp.NumberOfBids,
                CurrentHighBidder = rp.CurrentHighBidder,
                ProductDetails = rp.Product == null ? null : new ProductResponseDTO
                {
                    Id = rp.Product.Id,
                    Title = rp.Product.Title,
                    Description = rp.Product.Description,
                    Price = rp.Product.Price,
                    Quantity = rp.Product.Quantity,
                    SKU = rp.Product.SKU,
                    IsSerializable = rp.Product.IsSerializable,
                    ProductCondition = rp.Product.ProductCondition,
                    CreatedAt = rp.Product.CreatedAt,
                    UpdatedAt = rp.Product.UpdatedAt
                }
            }).ToList()
        };
    }
    public async Task<ActionResult<AuctionRoomResponseDTO>> JoinRoomAsync(int roomId, int userId)
    {
        var existingRoom = await ExistingAuctionRoom(roomId, false);

        if (existingRoom is null)
            return new NotFoundObjectResult("Room not found.");

        if (existingRoom.Status != RoomStatusEnum.Active)
            return new BadRequestObjectResult("This room is not open for subscriptions.");

        if (existingRoom.Members?.Any(m => m.UserId == userId) ?? false)
            return new ConflictObjectResult("You are already a member of this room.");

        existingRoom.Members?.Add(new AuctionRoomMemberModel
        {
            UserId = userId,
            AuctionRoomId = roomId,
            JoinedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        return await _context.AuctionRooms
            .Include(r => r.Host)
            .Include(r => r.Members)
            .Include(r => r.AuctionRoomProducts)
            .AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new AuctionRoomResponseDTO
            {
                Id = r.Id,
                GroupName = r.GroupName,
                Title = r.Title,
                Description = r.Description,
                HostId = r.HostId,
                HostUserName = r.Host!.UserName,
                Status = r.Status,
                Visibility = r.Visibility,
                CreatedAt = r.CreatedAt,
                BondPointType = r.BondPointType,
                BondAmount = r.BondAmount,
                MemberCount = r.Members != null ? r.Members.Count : 0,
                Members = r.Members == null ? null : r.Members.Select(rm => new AuctionRoomMemberResponseDTO
                {
                    UserId = rm.UserId,
                    UserName = rm.User == null ? "" : rm.User.UserName,
                    Email = rm.User == null ? "" : rm.User.Email,
                    JoinedAt = rm.JoinedAt
                }).ToList(),
                RoomProducts = r.AuctionRoomProducts == null ? null : r.AuctionRoomProducts.Select(rp => new AuctionRoomProductResponseDTO
                {
                    ProductId = rp.ProductId,
                    LastBidPrice = rp.LastBidPrice,
                    StartingBidPrice = rp.StartingBidPrice,
                    MinimumBidIncrement = rp.MinimumBidIncrement,
                    StartingBidTime = rp.StartingBidTime,
                    EndBidTime = rp.EndBidTime,
                    NumberOfBids = rp.NumberOfBids,
                    CurrentHighBidder = rp.CurrentHighBidder,
                    ProductDetails = rp.Product == null ? null : new ProductResponseDTO
                    {
                        Id = rp.Product.Id,
                        Title = rp.Product.Title,
                        Description = rp.Product.Description,
                        Price = rp.Product.Price,
                        Quantity = rp.Product.Quantity,
                        SKU = rp.Product.SKU,
                        IsSerializable = rp.Product.IsSerializable,
                        ProductCondition = rp.Product.ProductCondition,
                        CreatedAt = rp.Product.CreatedAt,
                        UpdatedAt = rp.Product.UpdatedAt
                    }
                }).ToList()
            }).FirstAsync();

    }
    public async Task<ActionResult<AuctionRoomResponseDTO>> SaveAuctionRoom(CreateAuctionRoomRequestDTO dto, int userId)
    {
        var roomId = dto.Id ?? 0;
        if (roomId > 0)
        {
            // EDIT existing room
            var existingRoom = await _context.AuctionRooms
                .Include(r => r.AuctionRoomProducts!)
                    .ThenInclude(rp => rp.Product)
                .Include(m => m.Members)
                .FirstOrDefaultAsync(r => r.Id == dto.Id);

            if (existingRoom is null)
                return new NotFoundObjectResult("Room not found.");

            if (existingRoom.HostId != userId) return new ObjectResult("Only the host or an administrator can edit this room.")
            {
                StatusCode = StatusCodes.Status403Forbidden
            };

            if (dto.RoomProducts.Select(p => p.ProductId).Distinct().Count() != dto.RoomProducts.Count)
                return new BadRequestObjectResult("Duplicate product");

            var links = existingRoom.AuctionRoomProducts;

            // delete links for deselected products
            var toRemove = links?
                .Where(l => !dto.RoomProducts.Any(p => p.ProductId == l.ProductId))
                .ToList();
            if (toRemove is not null) _context.RemoveRange(toRemove);

            foreach (var item in dto.RoomProducts)
            {
                var link = links?.FirstOrDefault(l => l.ProductId == item.ProductId);

                if (link is null)
                {
                    // newly selected product
                    links?.Add(new AuctionRoomProductModel
                    {
                        ProductId = item.ProductId,
                        StartingBidPrice = item.StartingBidPrice,
                        MinimumBidIncrement = item.MinimumBidIncrement,
                        StartingBidTime = item.StartingBidTime,
                        EndBidTime = item.EndBidTime,
                        LastBidPrice = item.StartingBidPrice   // server-set; see note below
                    });
                }
                else
                {
                    // product already in the room: update the editable fields only
                    link.StartingBidPrice = item.StartingBidPrice;
                    link.MinimumBidIncrement = item.MinimumBidIncrement;
                    link.StartingBidTime = item.StartingBidTime;
                    link.EndBidTime = item.EndBidTime;
                    // LastBidPrice is deliberately not copied from the client
                    link.NotifiedAt = null;     // reset Notification
                }
            }

            existingRoom.GroupName = dto.GroupName;
            existingRoom.Title = dto.Title;
            existingRoom.Description = dto.Description;
            existingRoom.HostId = userId;
            existingRoom.Status = RoomStatusEnum.Active;
            existingRoom.Visibility = (RoomVisibilityEnum)dto.Visibility;
            if (dto.BondPointType is not null && dto.BondAmount is not null)
            {
                existingRoom.BondPointType = dto.BondPointType;
                existingRoom.BondAmount = dto.BondAmount;
            }
            else
            {
                existingRoom.BondPointType = null;
                existingRoom.BondAmount = null;
            }

        }
        else
        {
            if (await _context.AuctionRooms.AnyAsync(r => r.GroupName == dto.GroupName))
                return new BadRequestObjectResult("A room with this group name already exists.");

            var room = new AuctionRoomModel
            {
                GroupName = dto.GroupName,
                Title = dto.Title,
                Description = dto.Description,
                HostId = userId,
                Status = RoomStatusEnum.Active,
                Visibility = RoomVisibilityEnum.Private,
                CreatedAt = DateTime.UtcNow,
                BondPointType = (dto.BondPointType is not null && dto.BondAmount is not null) ? dto.BondPointType : null,
                BondAmount = (dto.BondPointType is not null && dto.BondAmount is not null) ? dto.BondAmount : null,
                AuctionRoomProducts = dto.RoomProducts
                    .DistinctBy(p => p.ProductId)
                    .Select(p => new AuctionRoomProductModel
                    {
                        ProductId = p.ProductId,
                        StartingBidPrice = p.StartingBidPrice,
                        MinimumBidIncrement = p.MinimumBidIncrement,
                        StartingBidTime = p.StartingBidTime,
                        EndBidTime = p.EndBidTime,
                        LastBidPrice = p.StartingBidPrice
                    })
                    .ToList()
            };
            _context.AuctionRooms.Add(room);
            roomId = room.Id;
        }
        await _context.SaveChangesAsync();

        var _room = await ExistingAuctionRoom(roomId);

        if (_room == null) return new ConflictObjectResult("Something went wrong on saving");

        return new AuctionRoomResponseDTO
        {
            Id = _room.Id,
            GroupName = _room.GroupName,
            Title = _room.Title,
            Description = _room.Description,
            HostId = _room.HostId,
            Status = _room.Status,
            Visibility = _room.Visibility,
            CreatedAt = _room.CreatedAt,
            BondPointType = _room.BondPointType,
            BondAmount = _room.BondAmount,
            MemberCount = _room.Members != null ? _room.Members.Count : 0,
            Members = _room.Members == null ? null : _room.Members.Select(rm => new AuctionRoomMemberResponseDTO
            {
                UserId = rm.UserId,
                UserName = rm.User == null ? "" : rm.User.UserName,
                Email = rm.User == null ? "" : rm.User.Email,
                JoinedAt = rm.JoinedAt
            }).ToList(),
            RoomProducts = _room.AuctionRoomProducts != null ? _room.AuctionRoomProducts
                .Select(p => new AuctionRoomProductResponseDTO
                {
                    // Map your properties here
                    Id = p.Id,
                    ProductId = p.ProductId,
                    StartingBidPrice = p.StartingBidPrice,
                    MinimumBidIncrement = p.MinimumBidIncrement,
                    StartingBidTime = p.StartingBidTime,
                    EndBidTime = p.EndBidTime,
                    LastBidPrice = p.LastBidPrice,
                    NotifiedAt = p.NotifiedAt,
                    ProductDetails = p.Product != null
                        ? new ProductResponseDTO
                        {
                            // Map your Product properties here
                            Id = p.Product.Id,
                            Title = p.Product.Title,
                            Description = p.Product.Description,
                            Price = p.Product.Price
                            // Add other properties
                        }
                        : null
                }).ToList() : []

        };
    }
    public async Task<IActionResult> CloseAuctionRoom(int roomId, int userId)
    {

        var room = await _context.AuctionRooms.FirstOrDefaultAsync(r => r.Id == roomId);
        if (room == null) return new NotFoundObjectResult("Room not found.");

        if (room.HostId != userId) return new ObjectResult("Only the host can close this room.")
        {
            StatusCode = StatusCodes.Status403Forbidden
        };

        room.Status = RoomStatusEnum.Closed;
        room.ClosedAt = DateTime.UtcNow;

        // Auto-refund all held bonds when the room closes
        var heldBonds = await _context.BidBonds
            .Where(b => b.AuctionId == roomId && b.Status == BondHoldStatus.Held)
            .ToListAsync();
        foreach (var bond in heldBonds)
            await _walletService.ReleaseReservationAsync(bond.Id);

        await _context.SaveChangesAsync();
        return new NoContentResult();
    }
    public async Task<bool> IsUserAuthorized(int roomId, int userId)
    {
        return await _context.AuctionRooms
            .AsNoTracking()
            .AnyAsync(r =>
                r.Id == roomId &&
                (
                    r.HostId == (int)userId ||
                    (r.Members != null && r.Members.Any(m => m.UserId == userId))
                )
            );
    }
    public async Task<(AuctionRoomResponseDTO?, string?)> ProductBidPush(int productId, int roomId, int userId, decimal amount)
    {
        amount = Math.Round(amount, 2);                      // the column is decimal(10, 2)
        if (amount <= 0) throw new HubException("Invalid: Bid must be greater than zero.");

        // Any early "return false" below disposes the transaction without a commit,
        // which rolls back and releases the lock.
        await using var tx = await _context.Database.BeginTransactionAsync();

        // 1. Lock this product's row: other bidders wait here until we commit or roll back
        var roomProduct = await _context.AuctionRoomProducts
            .FromSqlInterpolated($@"
                SELECT * FROM AuctionRoomProducts WITH (UPDLOCK, ROWLOCK)
                WHERE ProductId = {productId} AND AuctionRoomId = {roomId}")
            .FirstOrDefaultAsync();

        if (roomProduct is null) throw new HubException("Not Found: This product is not in the room.");               // product isn't in this room

        // The room itself must be open
        var roomIsActive = await _context.AuctionRooms
            .AnyAsync(r => r.Id == roomId && r.Status == RoomStatusEnum.Active);
        if (!roomIsActive) throw new HubException("Unauthorized: This room is not open for bidding.");

        // 2. The bidding window must cover the current time
        var now = DateTime.UtcNow;
        if (now < roomProduct.StartingBidTime || now >= roomProduct.EndBidTime)
            throw new HubException("Unauthorized: Bidding has not started yet.");

        // 3. Minimum bid, read from the locked row so it can't change under us
        var minimum = roomProduct.LastBidPrice + roomProduct.MinimumBidIncrement;
        if (amount < minimum) throw new HubException("Unauthorized: Bidding has ended.");

        // 4. Check last bidder: if the same user is trying to bid again, reject it
        if (roomProduct.CurrentHighBidderID == userId)
            throw new HubException("Invalid: You're already the highest bidder.");

        // 5. Update the product and record the bid in the history table
        roomProduct.LastBidPrice = amount;
        roomProduct.CurrentHighBidderID = userId;
        roomProduct.NumberOfBids = (roomProduct.NumberOfBids ?? 0) + 1;

        _context.Add(new AuctionRoomProductTransactionModel
        {
            AuctionRoomProduct = roomProduct,
            Bid = amount,
            CurrentBidderID = userId,
            BidTimestamp = now
        });

        // Anti-sniping: a bid inside the final window pushes the end time out,
        // so a last-second bid can't win without giving others time to respond.
        bool extended = false;
        if (_antiSnipeWindowSeconds > 0 && roomProduct.EndBidTime - now <= TimeSpan.FromSeconds(_antiSnipeWindowSeconds))
        {
            var newEnd = now.AddSeconds(_antiSnipeExtensionSeconds);
            if (newEnd > roomProduct.EndBidTime)
            {
                roomProduct.EndBidTime = newEnd;
                roomProduct.NotifiedAt = null;          // let the scheduler fire again at the new time
                extended = true;
            }
        }

        // 6. Save and release the lock
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        // Re-arm the end-of-auction timer for the (possibly) extended end time
        if (extended) _scheduler.Schedule(roomProduct.Id, roomProduct.EndBidTime);

        var room = await _context.AuctionRooms
            .Include(r => r.Host)
            .Include(r => r.Members)
            .Include(r => r.AuctionRoomProducts)
            .AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new AuctionRoomResponseDTO
            {
                Id = r.Id,
                GroupName = r.GroupName,
                Title = r.Title,
                Description = r.Description,
                HostId = r.HostId,
                HostUserName = r.Host!.UserName,
                Status = r.Status,
                Visibility = r.Visibility,
                CreatedAt = r.CreatedAt,
                BondPointType = r.BondPointType,
                BondAmount = r.BondAmount,
                MemberCount = r.Members != null ? r.Members.Count : 0,
                Members = r.Members == null ? null : r.Members.Select(rm => new AuctionRoomMemberResponseDTO
                {
                    UserId = rm.UserId,
                    UserName = rm.User == null ? "" : rm.User.UserName,
                    Email = rm.User == null ? "" : rm.User.Email,
                    JoinedAt = rm.JoinedAt
                }).ToList(),
                RoomProducts = r.AuctionRoomProducts == null ? null : r.AuctionRoomProducts.Select(rp => new AuctionRoomProductResponseDTO
                {
                    ProductId = rp.ProductId,
                    LastBidPrice = rp.LastBidPrice,
                    StartingBidPrice = rp.StartingBidPrice,
                    MinimumBidIncrement = rp.MinimumBidIncrement,
                    StartingBidTime = rp.StartingBidTime,
                    EndBidTime = rp.EndBidTime,
                    NumberOfBids = rp.NumberOfBids,
                    CurrentHighBidder = rp.CurrentHighBidder,
                    ProductDetails = rp.Product == null ? null : new ProductResponseDTO
                    {
                        Id = rp.Product.Id,
                        Title = rp.Product.Title,
                        Description = rp.Product.Description,
                        Price = rp.Product.Price,
                        Quantity = rp.Product.Quantity,
                        SKU = rp.Product.SKU,
                        IsSerializable = rp.Product.IsSerializable,
                        ProductCondition = rp.Product.ProductCondition,
                        CreatedAt = rp.Product.CreatedAt,
                        UpdatedAt = rp.Product.UpdatedAt
                    }
                }).ToList()
            }).FirstAsync();

        if (extended && room?.RoomProducts is not null)
        {
            var extendedProduct = room.RoomProducts.FirstOrDefault(p => p.ProductId == productId);
            if (extendedProduct is not null) extendedProduct.EndBidTimeExtended = true;
        }

        return (room != null) ? (room, null) : (null, "Someting went wrong");

    }
    public async Task<BidBondResponseDTO> DepositBondAsync(int roomId, int userId, decimal amount, PointType pointType)
    {
        var room = await _context.AuctionRooms
            .Include(r => r.AuctionRoomProducts)
            .FirstOrDefaultAsync(r => r.Id == roomId);
        if (room == null) throw new InvalidOperationException("Room not found.");
        if (room.Status != RoomStatusEnum.Active) throw new InvalidOperationException("Room is not open for bonding.");

        var isMember = await _context.AuctionRoomMembers
            .AsNoTracking()
            .AnyAsync(m => m.AuctionRoomId == roomId && m.UserId == userId);
        if (!isMember) throw new InvalidOperationException("You are not a member of this room.");

        var requiredAmount = room.AuctionRoomProducts != null
            ? room.AuctionRoomProducts.Max(p => p.LastBidPrice)
            : 0m;
        if (amount < requiredAmount) throw new InvalidOperationException($"Bond must be at least ₱{requiredAmount:N2}.");

        var wallet = await _walletService.GetOrCreateAsync(userId);

        var existing = await _context.BidBonds
            .Where(b => b.AuctionId == roomId && b.Status == BondHoldStatus.Held && b.WalletId == wallet.Id)
            .FirstOrDefaultAsync();
        if (existing != null) throw new InvalidOperationException("You already have an active bond in this room.");

        var feeCashPoints = pointType == PointType.Cash ? amount : WalletRatio.MeritToCash(amount);
        if (feeCashPoints <= 0) throw new InvalidOperationException("Invalid bond amount.");

        var hold = await _walletService.HoldReservationAsync(wallet.Id, roomId, feeCashPoints);
        hold.PointType = pointType;
        await _context.SaveChangesAsync();

        return new BidBondResponseDTO
        {
            Id = hold.Id,
            Amount = hold.Amount,
            PointType = hold.PointType,
            Status = hold.Status.ToString(),
            CreatedAt = hold.CreatedAt
        };
    }
    public async Task<BidBondResponseDTO> WithdrawBondAsync(int roomId, int userId)
    {
        var room = await _context.AuctionRooms
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == roomId);
        if (room == null) throw new InvalidOperationException("Room not found.");
        if (room.Status != RoomStatusEnum.Active) throw new InvalidOperationException("Room is not open for bonding.");

        var wallet = await _walletService.GetOrCreateAsync(userId);

        var hold = await _context.BidBonds
            .Where(b => b.AuctionId == roomId && b.Status == BondHoldStatus.Held && b.WalletId == wallet.Id)
            .FirstOrDefaultAsync();
        if (hold == null) throw new InvalidOperationException("No active bond found to withdraw.");

        await _walletService.ReleaseReservationAsync(hold.Id);

        return new BidBondResponseDTO
        {
            Id = hold.Id,
            Amount = hold.Amount,
            PointType = hold.PointType,
            Status = hold.Status.ToString(),
            CreatedAt = hold.CreatedAt
        };
    }
    /**
     * Returns the bond status for a user in a specific auction room.
     * @param roomId The ID of the auction room.
     * @param userId The ID of the user.
     * @returns A BondStatusResponseDTO containing bond status information.
     */
    public async Task<BondStatusResponseDTO> GetBondStatusAsync(int roomId, int userId)
    {
        try
        {
            var wallet = await _walletService.GetOrCreateAsync(userId);
            var myWallet = new WalletResponseDTO
            {
                Id = wallet.Id,
                UserId = wallet.UserId,
                CashPoints = wallet.CashPoints,
                MeritPoints = wallet.MeritPoints,
                MeritRatio = WalletRatio.MeritPerCashPoint,
                IsLocked = wallet.IsLocked,
                Currency = wallet.Currency,
                CreatedAt = wallet.CreatedAt,
                UpdatedAt = wallet.UpdatedAt,

            };
            var room = await _context.AuctionRooms
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == roomId);
            if (room == null) return new BondStatusResponseDTO { HasBond = false, RequiredAmount = 0, Wallet = myWallet };

            var requiredAmount = room.BondAmount ?? 0; // Default to 0 if BondAmount is null


            var bond = await _context.BidBonds
                .Where(b => b.AuctionId == roomId && b.Status == BondHoldStatus.Held && b.WalletId == wallet.Id)
                .Select(b => new BidBondResponseDTO
                {
                    Id = b.Id,
                    Amount = b.Amount,
                    PointType = b.PointType,
                    Status = b.Status.ToString(),
                    CreatedAt = b.CreatedAt
                })
                .FirstOrDefaultAsync();

            if (bond == null)
            {
                return new BondStatusResponseDTO
                {
                    HasBond = false,
                    RequiredAmount = requiredAmount,
                    RequiredType = room.BondPointType,
                    Wallet = myWallet
                };
            }

            return new BondStatusResponseDTO
            {
                HasBond = true,
                BondId = bond.Id,
                Amount = bond.Amount,
                PointType = bond.PointType,
                Status = bond.Status,
                RequiredAmount = requiredAmount,
                RequiredType = room.BondPointType,
                Wallet = myWallet
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
            return new BondStatusResponseDTO { HasBond = false, RequiredAmount = 0 };
        }
    }
}
