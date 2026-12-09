using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace TraceSystem.Api.Hubs;

[Authorize]
public class DashboardHub : Hub { }