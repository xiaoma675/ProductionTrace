using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using TraceSystem.Api.Channels;
using TraceSystem.Api.Data;
using TraceSystem.Api.Endpoints;
using TraceSystem.Api.Hubs;
using TraceSystem.Api.Services;
// 【新增这一行：给自定义的 ChannelOptions 设置别名，解决与内置类的冲突】
using CustomChannelOptions = TraceSystem.Api.Services.ChannelOptions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=trace.db"));

builder.Services.AddSignalR();
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

// ==========================================
// 【修改点：将 ChannelOptions 改为 CustomChannelOptions】
// ==========================================
builder.Services.Configure<CustomChannelOptions>(builder.Configuration.GetSection("Channels"));
var channelOpts = builder.Configuration.GetSection("Channels").Get<CustomChannelOptions>() ?? new CustomChannelOptions();

// JWT
var jwtKey = builder.Configuration["Jwt:Key"] ?? "TraceSystem_Secret_Key_2024_Change_Me_0123456789";
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ClockSkew = TimeSpan.FromSeconds(5)
        };
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    ctx.Token = token;
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(o => o.AddPolicy("AdminOnly", p => p.RequireRole("Admin")));

// 统一数据管道
builder.Services.AddSingleton<JwtService>();
builder.Services.AddSingleton(Channel.CreateBounded<RawStationMessage>(new BoundedChannelOptions(20000)
{
    FullMode = BoundedChannelFullMode.DropOldest,
    SingleReader = false,
    SingleWriter = false
}));
builder.Services.AddSingleton<DeviceMessageBus>();

// 真实采集通道（无设备时不会产生任何数据）
if (channelOpts.Tcp.Enabled) builder.Services.AddHostedService<TcpDeviceServer>();
if (channelOpts.Serial.Enabled) builder.Services.AddHostedService<SerialDeviceCollector>();
if (channelOpts.Modbus.Enabled) builder.Services.AddHostedService<ModbusTcpPoller>();

// 业务消费 + 看板推送
builder.Services.AddHostedService<StationIngestService>();
builder.Services.AddSingleton<DashboardBroadcaster>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DashboardBroadcaster>());

var app = builder.Build();

// 数据库初始化（只建主数据，无业务数据）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    await DbSeeder.SeedAsync(db);
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
}

// ==========================================
// 【修改点：将静态文件目录指向 root 文件夹】
// ==========================================
var rootPath = Path.Combine(Directory.GetCurrentDirectory(), "root");
if (!Directory.Exists(rootPath))
{
    Directory.CreateDirectory(rootPath); // 自动创建 root 文件夹防止启动报错
}

app.UseDefaultFiles(new DefaultFilesOptions
{
    FileProvider = new PhysicalFileProvider(rootPath)
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(rootPath)
});
// ==========================================

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<DashboardHub>("/hubs/dashboard");
app.MapApiEndpoints();

app.Run();