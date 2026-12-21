# 前台线路监控

Windows 前台应用线路监控浮层，目标平台为 .NET 8、Windows 10/11 x64。项目按 Core（线路观察契约/实现）、Latency（延迟测量）、App（协调器）、Overlay（WPF 界面）拆分。

## 构建、测试与运行

安装 .NET 8 SDK，并在 Windows 10/11 x64 的 PowerShell 中执行：

```powershell
dotnet restore ForegroundRouteMonitor.sln
dotnet build ForegroundRouteMonitor.sln
dotnet test ForegroundRouteMonitor.sln
dotnet run --project src/Overlay/RouteMonitor.Overlay.csproj
```

Overlay 提供浮层和显式“Enable mock data”托盘开关。真实线路观察器默认由 Core 启动接线创建；mock 仅在用户显式开启后用于演示。短时进程 smoke 已完成，真实线路/分流准确性验收尚未完成。

## 配置来源与示例

Core 从应用连接、Windows 路由/接口观察及可选规则文件推断线路。规则文件顶层是以规则名为 key、值为 `RouteRule` 的 JSON object；字段为 `InterfaceName`、`Gateway`、`ExitIp`、`DisplayName`、`ProxyProcess`、`ListenPort`、`NodeAddress`、`Direct`。样例只描述线路映射，不应写入 UUID、密码、订阅链接或其他凭据。内嵌示例与 [route-rules.example.json](route-rules.example.json) 一致。构建后可用 PowerShell 将样例复制为程序实际读取的文件名：

```powershell
Copy-Item .\route-rules.example.json .\src\Overlay\bin\Debug\net8.0-windows\route-rules.json
```

程序从可执行文件所在目录读取 `route-rules.json`，所以复制命令应在仓库根目录、构建完成后执行。随后按本机非敏感路由信息填写：

```json
{
  "sample-v2rayn": {
    "interfaceName": "Example VPN Adapter",
    "gateway": "192.0.2.1",
    "exitIp": "198.51.100.10",
    "displayName": "VPN·美国",
    "proxyProcess": "xray.exe",
    "listenPort": 10808,
    "nodeAddress": "203.0.113.20",
    "direct": false
  }
}
```

节点地址 `203.0.113.20` 是文档保留地址，不能代表真实可用节点。`ListenPort` 的 10808 也只是样例值，必须填写本机实际 HTTP/SOCKS 监听端口；Chrome 常见监听端口为 10809，但不能据此硬编码。实际填入 v2rayN 映射仍需用户提供不含凭据的节点/监听信息。

## 已知限制与验收状态

- 不要求管理员权限，不安装驱动；依赖 Windows 可见的进程连接和路由信息。
- 主线路是根据当前可观察连接、协议/端口、活动度和接口信息选出的估算，无法证明覆盖所有并发流量。
- v2rayN 内核可混合外连及多路复用时，系统代理本地连接未必能关联到单个远端请求。此时只能在有内核外连证据时显示“代理·v2rayN（分流）”，不能逐请求归因到节点。
- PING 测量运行在监控软件进程中，其出口策略可能与被监控应用不同，PING 不能保证同线路；无法证实线路时显示“--”。
- 完成了 Windows 短时进程启动/存活/退出 smoke，但没有验证真实线路准确性。
- Overlay 样式代码设置透明背景、置顶、`ShowActivated=False`、`Focusable=False`，并在 HWND 扩展样式设置 `WS_EX_TRANSPARENT` 穿透。未做人工观察和交互验证，不能把样式代码检查当作窗口行为验收。
- Chrome/YouTube、国内分流和代理混合流量三个真实场景尚未实测；多路复用无法保证逐请求归因。
