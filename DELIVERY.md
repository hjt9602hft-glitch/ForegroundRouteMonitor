# 交付记录

## 本轮结果

- Core：从 `route-core/src/Core` 与 `route-core/tests/Core.Tests` 复制最终实现和测试，排除 `bin`、`obj`、`.git`；未修改来源工作树。
- Latency、Overlay：保留此前从各自模块树复制的实现与测试。
- App：协调器即时发布空 PING 路线；只对可确认的非 loopback、非 Unknown、非分流歧义远端启动后台测量；切换取消旧测量并以版本号阻止过期结果覆盖新路线。
- 启动：WPF Overlay 默认创建 Core `ForegroundRouteMonitor`，`RulesPath` 指向程序目录 `route-rules.json`；样例见 `route-rules.example.json`，顶层是以规则名为 key 的 `Dictionary<string, RouteRule>`。
- 配置样例使用最终字段 `InterfaceName`、`Gateway`、`ExitIp`、`DisplayName`、`ProxyProcess`、`ListenPort`、`NodeAddress`、`Direct`。`DisplayName` 与 `NodeAddress` 留空，国家由 GeoIP 查询，`ListenPort` 为占位值 `10808`；未包含 UUID、密码、订阅或真实凭据。

## 验证记录

- `dotnet build ForegroundRouteMonitor.sln`：成功，0 warnings、0 errors。
- `dotnet test ForegroundRouteMonitor.sln`：通过 32 项，Core 13、Latency 9、App 4、Overlay 6，均为 0 failed。
- 短时 Overlay 进程 smoke：启动整合树 `src/Overlay/bin/Debug/net8.0-windows/RouteMonitor.Overlay.exe`，PID 47340，3 秒后仍存活，随后停止本次启动的 PID。未改变 VPN、代理或浏览器配置。
- 窗口样式源码具备透明背景、Topmost、ShowActivated=False、Focusable=False、WS_EX_TRANSPARENT；未进行人工窗口行为检查，因此没有把静态实现检查当作视觉/交互验收。

## 源码文件清单

### Core（从 route-core 复制）
- `src/Core/Contracts.cs`
- `src/Core/ForegroundRouteMonitor.cs`
- `src/Core/RouteMonitor.Core.csproj`
- `src/Core/WindowsRouteResolver.cs`
- `tests/Core.Tests/ContractTests.cs`
- `tests/Core.Tests/RouteAlgorithmsTests.cs`
- `tests/Core.Tests/RouteMonitor.Core.Tests.csproj`

### Latency（从 route-latency 复制）
- `src/Latency/LatencyMeasurer.cs`
- `src/Latency/RouteMonitor.Latency.csproj`
- `tests/Latency.Tests/RouteMonitor.Latency.Tests.csproj`
- `tests/Latency.Tests/UnitTest1.cs`

### App（整合树新增）
- `src/App/RouteCoordinator.cs`
- `src/App/RouteMonitor.App.csproj`
- `tests/App.Tests/RouteCoordinatorTests.cs`
- `tests/App.Tests/RouteMonitor.App.Tests.csproj`

### Overlay（从 route-overlay 复制并修改启动接线）
- `src/Overlay/App.xaml`
- `src/Overlay/App.xaml.cs`
- `src/Overlay/AssemblyInfo.cs`
- `src/Overlay/MainWindow.xaml`
- `src/Overlay/MainWindow.xaml.cs`
- `src/Overlay/RouteMonitor.Overlay.csproj`
- `tests/Overlay.Tests/RouteMonitor.Overlay.Tests.csproj`
- `tests/Overlay.Tests/UnitTest1.cs`

### 交付与根文件
- `ForegroundRouteMonitor.sln`
- `CONTRACTS.md`
- `README.md`
- `route-rules.example.json`
- `DELIVERY.md`

## 已知限制与风险

- 主线路是基于系统可见连接、路由和活动度的估算，不保证代表应用全部并发流量。
- 系统代理到 v2rayN 内核、混合出站或多路复用时，无法保证逐请求关联到实际节点；PING 由监控进程发出，其策略可能与目标应用不同。
- 样例节点 IP 是文档保留地址，必须由用户按真实且不含凭据的规则信息替换；未经用户填写的示例不表示实际可用配置。
- Chrome/YouTube、国内分流、代理混合外连三个真实场景尚未实测；不得宣称真实分流验收通过。
- 当前未做人眼/交互确认透明置顶、焦点和鼠标穿透行为。

## 后续建议

先分别稳定 Core 和 Latency，再由 Overlay/App 统一接线；最后在隔离环境按 Chrome/YouTube、国内分流、混合外连顺序整合验收。所有阶段使用独立可审阅工作树，最后由协调者整合；本工作未 commit 或 merge。
