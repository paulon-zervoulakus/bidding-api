using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using biddingServer.Models;
using biddingServer.services.product;
using biddingServer.services.wallet;
using biddingServer.services.xendit;
using System.Collections.Concurrent;
using biddingServer.dto.Hubs;
using biddingServer.services.account;
using DotNetEnv;
using SignalR.Hubs.Lobby;
using SignalR.Hubs.Room;
using Microsoft.AspNetCore.SignalR;
using SignalR.Hubs.Account;

Env.Load();

using var loggerFactory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Information).AddConsole());

var builder = WebApplication.CreateBuilder(args);

string dbHost = builder.Configuration["DB_HOST"] ?? "localhost";
string dbName = builder.Configuration["DB_NAME"] ?? "bidding";
string dbPort = builder.Configuration["DB_PORT"] ?? "1433";
string dbUserId = builder.Configuration["DB_USERID"] ?? "SA";
string dbPassword = builder.Configuration["DB_PASSWORD"] ?? "";
string uiPort = builder.Configuration["UI_PORT"] ?? "3000";
string uiHost = builder.Configuration["UI_HOST"] ?? "localhost";

builder.Services.AddSignalR();

builder.Configuration.Sources.Clear();
builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory()) // Ensure it's looking in the correct directory
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true) // Load the base configuration of Editor Service
    .AddEnvironmentVariables()
    .AddCommandLine(args); // Load command-line args

builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    string connString = $"Server={dbHost},{dbPort};Database={dbName};User Id={dbUserId};Password={dbPassword};TrustServerCertificate=True;";

    options.UseSqlServer(connString);
});

// Add services to the container.
builder.Services.AddControllers(); // Register the controllers
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.CustomSchemaIds(type => type.FullName); // Use full name to avoid conflicts
});

builder.Services.AddCors(options =>
{
    // Configure CORS
    options.AddPolicy("AllowReactApp", policy =>
    {
        string protocol = uiPort == "443" ? "https" : "http";
        string uiString = uiPort == "80" || uiPort == "443" ?
            $"{protocol}://{uiHost}" :
            $"{protocol}://{uiHost}:{uiPort}";

        Console.WriteLine($"CORS configured for: {uiString}");

        policy.WithOrigins(uiString) // need to resolve the domain for the cors here
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials(); // If you're using cookies or other credentials
    });
});

builder.Services.AddAuthentication(options =>
{
    // Configure Authentication and Authorization
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
}).AddJwtBearer(options =>
    {
        options.SaveToken = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Jwt Issuer not configured"),
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? throw new InvalidOperationException("Jwt Audience not configured"),
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt key not configured"))),
            ClockSkew = new TimeSpan(0, 0, 5),
            ValidateIssuerSigningKey = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                // Extract the token from the cookie
                var token = ctx.Request.Cookies["access_token"];
                if (!string.IsNullOrEmpty(token))
                {
                    ctx.Token = token;
                }
                return Task.CompletedTask;
            },
            OnChallenge = ctx => { return Task.CompletedTask; },
            OnTokenValidated = ctx => { return Task.CompletedTask; }
        };
    });

// Add Authorization
builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();

// Register Services
builder.Services.AddScoped<IPasswordHasher<AccountModel>, PasswordHasher<AccountModel>>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IProductCategoryService, ProductCategoryService>();
builder.Services.AddScoped<IProductImagesService, ProductImagesService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IAuctionRoomService, AuctionRoomService>();
builder.Services.AddScoped<IWalletService, WalletService>();
builder.Services.AddScoped<IXenditService, XenditService>();
builder.Services.AddHttpClient<IXenditService, XenditService>();
builder.Services.AddDataProtection();

builder.Services.AddSingleton<AuctionEngineScheduler>();
builder.Services.AddSingleton<IAuctionEngineScheduler>(sp => sp.GetRequiredService<AuctionEngineScheduler>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<AuctionEngineScheduler>());

builder.Services.AddSingleton<ConcurrentDictionary<string, RoomUsersDTO>>();
builder.Services.AddSingleton<ConcurrentDictionary<string, ConnectedUsersDTO>>();
// builder.Services.AddSingleton(new ConcurrentDictionary<string, ConnectedUsersDTO>());
builder.Services.AddSingleton<ConcurrentDictionary<string, HashSet<string>>>();
builder.Services.AddSingleton<IHelperService, HelperService>();

builder.Services.AddSingleton<ISignalRTokenValidator, SignalRTokenValidate>();
builder.Services.AddSignalR(options => options.AddFilter<SignalRTokenFilter>());
// builder.Services.AddSignalR(options => options.AddFilter<RoomBondFilter>());

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage(); // Add this to show detailed errors in development
    app.UseSwagger();
    app.UseSwaggerUI();
}

// app.UseHttpsRedirection();

// Apply CORS policy
app.UseCors("AllowReactApp");

// Ensure routing is set up before mapping controllers
app.UseRouting();

// Use Authentication and Authorization
app.UseAuthentication();
app.UseAuthorization();

app.UseEndpoints(endpoints =>
{
    // Map controllers to routes
    _ = endpoints.MapControllers(); // Ensure this is included to map the controllers

    // Map hub routes
    _ = endpoints.MapHub<AuctionLobby>("/subastaHub/lobby");
    _ = endpoints.MapHub<AuctionRoom>("/subastaHub/room");
    _ = endpoints.MapHub<AuctionAccount>("/subastaHub/account");
});
if (app.Environment.IsDevelopment())
{
    app.MapGet("/debug/timers", (IAuctionEngineScheduler s) => new
    {
        count = s.ActiveTimerCount,
        rooms = s.ActiveRoomIds
    });
}

using (var scope = app.Services.CreateScope())
{
    string connString = $"Server={dbHost},{dbPort};Database={dbName};User Id={dbUserId};Password={dbPassword};Encrypt=True;TrustServerCertificate=True;";
    var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
    optionsBuilder.UseSqlServer(connString);
    using (var dbContext = new ApplicationDbContext(optionsBuilder.Options))
    {
        try
        {
            dbContext.Database.Migrate();

            // Seed default accounts if email is not registered yet

            var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AccountModel>>();
            var defaultAccounts = new List<AccountModel>
            {
                new AccountModel
                {
                    Email = "admin@bidding.local",
                    UserName = "admin",
                    FullName = "System Administrator",
                    Password = passwordHasher.HashPassword(null, "Admin123"),
                    Role = RoleEnumerated.Administrator,
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow,
                },
                new AccountModel
                {
                    Email = "user1@bidding.local",
                    UserName = "user_one",
                    FullName = "User One",
                    Password = passwordHasher.HashPassword(null, "User123"),
                    Role = RoleEnumerated.Member,
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow,
                },
                new AccountModel
                {
                    Email = "guest1@bidding.local",
                    UserName = "guest_one",
                    FullName = "Guest One",
                    Password = passwordHasher.HashPassword(null, "Guest123"),
                    Role = RoleEnumerated.Guest,
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow,
                },
                new AccountModel
                {
                    Email = "seller1@bidding.local",
                    UserName = "seller_one",
                    FullName = "Seller One",
                    Password = passwordHasher.HashPassword(null, "Seller123"),
                    Role = RoleEnumerated.Seller,
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow,
                }
            };
            foreach (var account in defaultAccounts)
            {
                if (!await dbContext.Accounts.AnyAsync(
                    a => a.Email == account.Email))
                {
                    dbContext.Accounts.Add(account);
                }
            }
            await dbContext.SaveChangesAsync();
        }
        catch (Exception err)
        {
            Console.WriteLine(connString);
            Console.WriteLine("Migration/seed failed error: \n" + err.Message);
        }
    }
}

app.Run();


Task LogAttempt(IHeaderDictionary headers, string eventType)
{
    var logger = loggerFactory.CreateLogger<Program>();

    var authorizationHeader = headers["Authorization"].FirstOrDefault();

    if (authorizationHeader is null)
        logger.LogInformation($"{eventType}. JWT not present");
    else
    {
        string jwtString = authorizationHeader.Substring("Bearer ".Length);

        var jwt = new JwtSecurityToken(jwtString);

        logger.LogInformation($"{eventType}. Expiration: {jwt.ValidTo.ToLongTimeString()}. System time: {DateTime.UtcNow.ToLongTimeString()}");
    }

    return Task.CompletedTask;
}

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

