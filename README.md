@'
# 完整产线数据追溯系统 (TraceSystem)

这是一个基于 **.NET 8** 开发的高性能工业级设备数据中台与追溯系统。系统采用**无模拟数据**设计，启动后处于静默监听状态，所有业务数据均来源于真实硬件设备（PLC、边缘网关、工控机等）的实时上报。

系统支持多产线、多工位并发采集，内置统一数据管道、批次与产品追溯、SignalR 实时看板推送、异常报警及基于 JWT 的权限控制。

---

## ✨ 核心特性

- **🏭 真实设备接入**：内置 4 种主流工业采集通道（TCP 服务器、串口、Modbus TCP、HTTP 上报），无任何硬编码假数据。
- **🛡️ 防串线机制**：严格校验 `产线(LineCode) + 工位(StationCode)` 双键。跨产线上报序列号自动拦截并生成报警。
- **⚡ 高并发防丢包**：基于 `System.Threading.Channels` 构建内存级高吞吐缓冲队列，平滑处理设备峰值流量。
- **📊 2秒级实时看板**：基于 SignalR 的全双工通信，每秒推送所有产线的在线状态、产量、良率及实时报警。
- **🔍 完整追溯链路**：输入产品序列号（SN），一秒定位该产品在每条产线、每个工位的完整工艺参数与判定结果。
- **🔐 安全与审计**：JWT 鉴权（操作员/管理员分离）、设备 API Key 校验、全操作审计日志（登录、建批次等）。

---

## 🛠️ 技术栈

- **后端框架**: ASP.NET Core 8.0 (Minimal API)
- **数据库**: SQLite + Entity Framework Core (可无缝切换 SQL Server/PostgreSQL)
- **实时通信**: SignalR
- **认证授权**: JWT (JSON Web Tokens)
- **设备通信**: `System.Net.Sockets` (TCP), `System.IO.Ports` (串口), 原生 Modbus TCP 协议实现

---

## 📁 项目结构

```text
TraceSystem.Api/
├─ Domain/            # 领域实体模型 (产线、工位、产品、批次、报警等)
├─ Data/              # EF Core 数据库上下文与主数据初始化 (DbSeeder)
├─ Services/          # 核心业务 (队列管道、入库服务、看板广播、JWT)
├─ Channels/          # 真实设备采集通道 (TCP服务器、串口读取、Modbus轮询)
├─ Hubs/              # SignalR 实时通信 Hub
├─ Endpoints/         # Minimal API 路由 (登录、追溯、批次、上报接口)
├─ root/              # 前端静态资源 (index.html, dashboard.html)
├─ Program.cs         # 应用入口、依赖注入、中间件管道
├─ appsettings.json   # 通道配置、数据库连接串、JWT 秘钥
└─ TraceSystem.Api.csproj
